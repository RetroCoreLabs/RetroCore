//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The memory limit of a test run (Ronny, 2026-12-02: a test process had grown to 17.8 GB).
//
// This file is compiled into every test project under Nuget that uses RetroCore.Common
// (see eng/build/TestRunMemoryLimit.targets), so there is one copy of the code and a new test
// project gets it without doing anything. The check is the same one the programs use
// (MemoryLimitMonitor). Nobody is there to ask in a test run, so the run stops and fails.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Common.Memory;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: global::RetroCore.Testing.TestRunMemoryLimit]

namespace RetroCore.Testing
{
    /// <summary>
    /// Stops the test run when the test process uses more memory than the limit: 4 GB, or the run
    /// setting <c>MemoryLimitMb</c>.
    /// </summary>
    /// <remarks>
    /// The test process is ended, not one test failed: a test that fills memory in a loop never
    /// returns to be failed. <c>dotnet test</c> then says the run was aborted, shows the message
    /// written here (limit, use, the test running) and exits with an error.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class TestRunMemoryLimitAttribute : Attribute, ITestAction
    {
        // ── Fields ──

        private static readonly object s_lock = new object();

        // The test each NUnit worker last started. By worker, and overwritten rather than removed:
        // under [AvaloniaTest] the end of a failing test is not reported (see OsTestReport.cs).
        private static readonly Dictionary<string, string> s_running = new Dictionary<string, string>();
        private static MemoryLimitMonitor? s_monitor;

        /// <summary>The run setting's name.</summary>
        public const string SettingName = "MemoryLimitMb";

        // ── Properties ──

        /// <summary>
        /// Gets the targets: the assembly's own suite, whose start starts the check, and every
        /// test, whose start is noted for the message.
        /// </summary>
        public ActionTargets Targets => ActionTargets.Test | ActionTargets.Suite;

        // ── Public methods ──

        /// <summary>
        /// Starts the check the first time and notes the test about to run.
        /// </summary>
        /// <param name="test">
        /// The test or suite about to run.
        /// </param>
        public void BeforeTest(ITest test)
        {
            lock (s_lock)
            {
                if (s_monitor == null)
                {
                    s_monitor = new MemoryLimitMonitor();
                    string? setting = TestContext.Parameters.Get(SettingName);
                    if (setting != null)
                    {
                        if (!MemoryLimitMonitor.TryParseLimit(setting, out int megabytes))
                        {
                            s_monitor = null;
                            throw new InvalidOperationException("The run setting " + SettingName + " is '" + setting + "', not a whole number of megabytes.");
                        }
                        s_monitor.LimitMegabytes = megabytes;
                    }
                    s_monitor.OnLimitReached += StopTheRun;
                    s_monitor.Start();
                }
                s_running[Worker()] = test.FullName;
            }
        }

        /// <summary>
        /// Nothing: the last test started stays noted, which is also right for a tear-down.
        /// </summary>
        /// <param name="test">
        /// The test or suite that has run.
        /// </param>
        public void AfterTest(ITest test)
        {
        }

        // ── Private methods ──

        private static string Worker()
        {
            return TestContext.CurrentContext.WorkerId ?? "main";
        }

        // On the check's own thread. Raw standard error, because NUnit puts its own writer in
        // Console.Error and what is written there can be lost when the process ends.
        private static void StopTheRun(long usedBytes, long limitBytes)
        {
            StringBuilder message = new StringBuilder();
            message.Append("TEST RUN STOPPED: the test process has reached its memory limit.").Append(Environment.NewLine);
            message.Append("  Limit: ").Append(MemoryLimitMonitor.Describe(limitBytes)).Append(Environment.NewLine);
            message.Append("  Used:  ").Append(MemoryLimitMonitor.Describe(usedBytes)).Append(" (private bytes)").Append(Environment.NewLine);

            // A test thread that holds the lock must not hold this up.
            bool entered = Monitor.TryEnter(s_lock, 2000);
            try
            {
                Dictionary<string, string>.Enumerator running = s_running.GetEnumerator();
                while (running.MoveNext())
                {
                    message.Append("  Running: ").Append(running.Current.Value).Append(Environment.NewLine);
                }
            }
            catch (InvalidOperationException)
            {
                // The list changed while read without the lock: the numbers still stand.
                message.Append("  Running: not known").Append(Environment.NewLine);
            }
            finally
            {
                if (entered) Monitor.Exit(s_lock);
            }
            message.Append("  Set another limit in megabytes with a run setting: dotnet test <project> -- 'TestRunParameters.Parameter(name=\"")
                .Append(SettingName).Append("\", value=\"8192\")' or a .runsettings file.").Append(Environment.NewLine);

            byte[] bytes = Encoding.UTF8.GetBytes(message.ToString());
            using (Stream error = Console.OpenStandardError())
            {
                error.Write(bytes, 0, bytes.Length);
                error.Flush();
            }
            Process.GetCurrentProcess().Kill();
        }
    }
}
