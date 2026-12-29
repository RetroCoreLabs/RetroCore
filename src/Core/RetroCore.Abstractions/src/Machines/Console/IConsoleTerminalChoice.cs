//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Told when a machine's choice of console terminal changes.
    /// </summary>
    /// <param name="terminal">The new choice; see <see cref="IConsoleTerminalChoice.ConsoleTerminal"/>.</param>
    public delegate void ConsoleTerminalChanged(string terminal);

    /// <summary>
    /// A machine whose settings say what its console is shown on: the program's plain text screen, or
    /// a complete emulated terminal, such as the TDV 2200, with its cable in the console port.
    /// </summary>
    /// <remarks>
    /// The machine only keeps the choice. The program that runs it makes the terminal, because the
    /// terminal is a machine of its own.
    /// </remarks>
    public interface IConsoleTerminalChoice
    {
        /// <summary>
        /// Gets the machine id of the terminal (<c>tdv2200</c>), or an empty text for the plain text screen.
        /// </summary>
        string ConsoleTerminal { get; }

        /// <summary>Raised when <see cref="ConsoleTerminal"/> changes.</summary>
        event ConsoleTerminalChanged? OnConsoleTerminalChanged;
    }
}
