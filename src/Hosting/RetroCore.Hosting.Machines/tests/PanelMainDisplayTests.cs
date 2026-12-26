//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Console;
using RetroCore.Chips.Terminal.Terminals;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Where the console of a machine whose operator panel is its main display goes: a terminal of
    /// its own in a host that draws the panel, the main display in a text host (retrocore-cli).
    /// </summary>
    [TestFixture]
    public sealed class PanelMainDisplayTests
    {
        /// <summary>A host that draws the panel: no main-display console, and the 3215 in a terminal naming the machine.</summary>
        [Test]
        public void Host_that_draws_the_panel_gets_the_console_as_a_terminal()
        {
            using System370Machine machine = new System370Machine();
            ConsoleAutoAttach attach = new ConsoleAutoAttach { PanelTakesMainDisplay = true };
            attach.OnMachineAttached(machine);
            try
            {
                Assert.That(attach.CurrentConsole, Is.Null, "the panel has the main display");
                ConsoleTerminals terminals = new ConsoleTerminals();
                terminals.Attach(machine, attach.CurrentConsole);
                Assert.That(terminals.Count, Is.EqualTo(machine.Consoles.Count));
                Assert.That(terminals.Port(0).Name, Is.EqualTo(machine.PrimaryConsole.Name));
                TerminalAnsi screen = terminals.Display(0).Terminal;
                Assert.That(screen.GetViewLine(0), Does.Contain("IBM System/370"), "the tab names the machine, as the main console does");
                terminals.Detach();
            }
            finally
            {
                attach.OnMachineDetached();
            }
        }

        /// <summary>A text host: the console stays its main display.</summary>
        [Test]
        public void Text_host_keeps_the_console_as_its_main_display()
        {
            using System370Machine machine = new System370Machine();
            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            attach.OnMachineAttached(machine);
            try
            {
                Assert.That(attach.CurrentConsole?.Name, Is.EqualTo(machine.PrimaryConsole.Name));
            }
            finally
            {
                attach.OnMachineDetached();
            }
        }
    }
}
