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
    /// Dumps the Avalonia host's ACTUAL command surface, plus any command module the assembly
    /// scan could not build. Diagnostic — it reports, it does not gate.
    ///
    /// <para>Exists to answer "where did the console.* commands go?" with a measurement of the
    /// real host rather than a guess about which app defines what.</para>
    /// </summary>
    [TestFixture]
    public sealed class HostCommandSurfaceDiagnostic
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

        [Test]
        public void Diag_ListEveryCommandTheAvaloniaHostRegisters()
        {
            RetroCoreHost host = NewTrackedHost();

            List<string> lines = new List<string>();
            host.Output.LineEmitted += (line, isError) => lines.Add(line);

            // Attach a machine first: several modules are capability-gated
            // (VideoCommandModule requires "chip:IDisplayChip", SoundCommandModule a sound chip),
            // so with nothing attached they are correctly inactive and would look "missing".
            // tinybasic68k holds no ROM bytes of its own: say plainly which file is missing
            // before the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.M68000.Machine68000));
            host.RunCommand("machine.start tinybasic68k");
            lines.Clear();

            host.RunCommand("commands");

            TestContext.Out.WriteLine("---- command surface (" + lines.Count + " lines) ----");
            for (int i = 0; i < lines.Count; i++) TestContext.Out.WriteLine(lines[i]);

            int consoleCommands = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] != null && lines[i].Contains("console.")) consoleCommands++;
            }
            TestContext.Out.WriteLine("---- lines mentioning 'console.' : " + consoleCommands + " ----");

            Assert.That(lines.Count, Is.GreaterThan(0), "The host registered no commands at all.");
        }
    }
}
