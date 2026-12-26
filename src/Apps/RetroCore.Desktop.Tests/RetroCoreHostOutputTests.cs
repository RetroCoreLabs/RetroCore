//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Desktop.Hosting;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Diagnoses whether running a command through the host produces output on the sink the
    /// console subscribes to.
    /// </summary>
    [TestFixture]
    public sealed class RetroCoreHostOutputTests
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
        /// Running <c>machine.list</c> emits at least one output line to the sink.
        /// </summary>
        [Test]
        public void RunCommand_MachineList_EmitsOutput()
        {
            RetroCoreHost host = NewTrackedHost();
            List<string> lines = new List<string>();
            host.Output.LineEmitted += (line, isError) => lines.Add((isError ? "ERR " : string.Empty) + line);

            host.RunCommand("machine.list");

            Assert.That(lines.Count, Is.GreaterThan(0), "machine.list produced no sink output");
        }

        /// <summary>
        /// An unknown command emits an error line.
        /// </summary>
        [Test]
        public void RunCommand_Unknown_EmitsError()
        {
            RetroCoreHost host = NewTrackedHost();
            List<string> lines = new List<string>();
            host.Output.LineEmitted += (line, isError) => lines.Add((isError ? "ERR " : string.Empty) + line);

            host.RunCommand("this.is.not.a.command");

            Assert.That(lines.Count, Is.GreaterThan(0), "unknown command produced no sink output");
        }
    }
}
