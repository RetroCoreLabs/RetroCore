//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// <c>console.attach</c> through the engine host both programs use, on the two-console test
    /// machine of <see cref="ConsoleAutoReplyCommandTests"/>.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleAttachCommandTests
    {
        /// <summary>
        /// A connection that cannot be made is an error that says why, and the console is free for
        /// another try.
        /// </summary>
        [Test]
        public void AFileThatIsNotThere_IsAnError_AndTheConsoleStaysFree()
        {
            string file = Path.Combine(Path.GetTempPath(), "retrocore-attach-" + Guid.NewGuid().ToString("N") + ".txt");
            ConsoleTextCommandTests.Sink sink = new ConsoleTextCommandTests.Sink();
            using DapDebugSession debugger = new DapDebugSession();
            using EngineHost host = new EngineHost(
                new EmulationEngine(debugger),
                new EngineHostOptions
                {
                    OutputSink = sink,
                    Prompter = new ConsoleTextCommandTests.Prompter(),
                    ExtraServices = new object[] { new ConsoleTransportRegistry(), new ProgramClipboard() },
                },
                debugger,
                new ConsoleAutoAttach(),
                null);
            CliBootstrapResult cli = host.Boot;
            cli.Session.Attach(cli.Catalogue.FindById(ConsoleAutoReplyCommandTests.AutoReplyTestMachine.MachineId)!);
            try
            {
                string line = "console.attach con1 \"file:" + file + "\"";
                Assert.That(cli.Dispatcher.InvokeText(line, cli.Context).ErrorMessage, Is.Null.Or.Empty);

                Assert.That(sink.Errors, Has.Count.EqualTo(1));
                Assert.That(sink.Errors[0], Does.StartWith("console.attach failed: ").And.Contain(file));

                File.WriteAllText(file, "hello");
                sink.Errors.Clear();
                cli.Dispatcher.InvokeText(line, cli.Context);

                Assert.That(sink.Errors, Is.Empty);
                Assert.That(sink.Lines, Has.Some.Contains("(state=Open)"));
            }
            finally
            {
                cli.Session.Detach();
                File.Delete(file);
            }
        }
    }
}
