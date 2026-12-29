//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// The <c>console.terminal</c> command: shows a console port on a complete emulated terminal.
    /// </summary>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Console, Description = "The console on a complete emulated terminal, such as the TDV 2200.")]
    public sealed class ConsoleTerminalCommandModule
    {
        /// <summary>The module's name; the bootstrap registers it itself, with the terminal's holder.</summary>
        public const string ModuleName = "console.terminal";

        private readonly EmulatedConsoleTerminal _terminal;

        /// <summary>Creates the command for one program's terminal.</summary>
        /// <param name="terminal">The holder of the emulated terminal.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="terminal"/> is null.</exception>
        public ConsoleTerminalCommandModule(EmulatedConsoleTerminal terminal)
        {
            _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        }

        /// <summary>Shows, connects or takes away the emulated terminal.</summary>
        /// <param name="terminal">A terminal's machine id, <c>text</c>, or null to show how it is.</param>
        /// <param name="port">The console port, or null for the machine's first console.</param>
        /// <param name="ctx">The command context.</param>
        [Command("console.terminal", Description = "Show a console on a complete emulated terminal with its own firmware and keyboard. Usage: console.terminal <terminal|text> [port], for example console.terminal tdv2200. 'text' takes the terminal away and goes back to the plain text screen. console.show brings the text screen in front and leaves the terminal connected. Without anything it shows how it is and lists the terminals.")]
        public void Terminal(
            [Arg(Name = "terminal", Description = "The terminal's machine id (tdv2200, tdv2215), or 'text'.", Required = false)] string terminal,
            [Arg(Name = "port", Description = "The console port, from console.list. Omit for the machine's first console.", Required = false)] string port,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(terminal))
            {
                ShowState(ctx);
                return;
            }

            if (string.Equals(terminal, EmulatedConsoleTerminal.TextScreen, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteLine(_terminal.Disconnect()
                    ? "The terminal is taken away; the console is on the text screen."
                    : "The console is on the text screen already.");
                return;
            }

            if (!_terminal.TryConnect(terminal.Trim(), port, out string problem))
            {
                ctx.Output.WriteError(problem);
                return;
            }
            ctx.Output.WriteLine("Console '" + _terminal.PortName + "' is on a " + _terminal.TerminalName + ".");
        }

        private void ShowState(ICommandContext ctx)
        {
            ctx.Output.WriteLine(_terminal.Terminal == null
                ? "The console is on the text screen."
                : "Console '" + _terminal.PortName + "' is on a " + _terminal.TerminalName
                    + (_terminal.InFront ? "." : "; the text screen is in front."));

            IReadOnlyList<MachineCatalogueEntry> terminals = _terminal.FindTerminals();
            for (int i = 0; i < terminals.Count; i++)
            {
                ctx.Output.WriteLine("  " + terminals[i].Id + " - " + terminals[i].DisplayName);
            }
        }
    }
}
