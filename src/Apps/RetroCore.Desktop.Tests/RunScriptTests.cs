//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using RetroCore.Desktop.Hosting;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Covers <see cref="RetroCoreHost.RunScript"/> — running a CLI command script file through the
    /// same dispatcher the console uses.
    /// </summary>
    [TestFixture]
    public sealed class RunScriptTests
    {
        // Every host a test makes. A host runs its machine on its own thread until Shutdown, so a
        // host left running keeps a machine going for the rest of the test run: on 2026-11-23 the
        // ten machines this kind of test left behind starved the Sun-4c start-up tests that ran
        // after them (no instructions in 10 s, the SS1+ PROM stuck at its keyboard reset).
        private readonly System.Collections.Generic.List<RetroCoreHost> _hosts = new System.Collections.Generic.List<RetroCoreHost>();

        /// <summary>Shuts down every host the test made.</summary>
        [TearDown]
        public void ShutDownTheHosts()
        {
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Shutdown();
            }
            _hosts.Clear();
        }

        // Makes a host and remembers it, so the teardown shuts it down.
        private RetroCoreHost NewTrackedHost()
        {
            RetroCoreHost host = new RetroCoreHost();
            _hosts.Add(host);
            return host;
        }

        /// <summary>
        /// A script of valid commands runs to completion and produces sink output.
        /// </summary>
        [Test]
        public void RunScript_ValidCommands_SucceedsAndEmitsOutput()
        {
            RetroCoreHost host = NewTrackedHost();
            List<string> lines = new List<string>();
            host.Output.LineEmitted += (line, isError) => lines.Add(line);

            string path = Path.Combine(Path.GetTempPath(), "retrocore-test-" + System.Guid.NewGuid().ToString("N") + ".cli");
            File.WriteAllText(path, "echo hello-from-script\nmachine.list\n");

            try
            {
                bool ok = host.RunScript(path);

                Assert.That(ok, Is.True, "valid script should run to completion");
                Assert.That(lines.Count, Is.GreaterThan(0), "script produced no output");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
