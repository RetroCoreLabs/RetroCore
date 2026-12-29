//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Tells the host that somebody on a machine's own console line asked for the host's commands.
    /// </summary>
    /// <remarks>Raised on the machine's thread, inside its run.</remarks>
    public delegate void ConsoleCommandLineOpened();

    /// <summary>
    /// A machine whose console line, reached from outside (a Telnet caller), can also take the host's
    /// commands: a key on that line stops the machine, and from then on what is typed there is read as
    /// commands until the machine runs again.
    /// </summary>
    /// <remarks>
    /// Every member is called on the machine's thread or under the host's machine lock. The machine
    /// stands still while the line is open, so <see cref="TryReadCommand"/> also serves the network.
    /// </remarks>
    public interface IConsoleCommandLine
    {
        /// <summary>Raised when the line was opened; the machine has been stopped.</summary>
        event ConsoleCommandLineOpened? OnCommandLineOpened;

        /// <summary>
        /// Takes the next command typed on the line, if one is complete. Does not wait.
        /// </summary>
        /// <param name="command">The command, or null when the caller has hung up.</param>
        /// <returns>False when there is nothing yet.</returns>
        bool TryReadCommand(out string? command);

        /// <summary>
        /// Sends text to the caller.
        /// </summary>
        /// <param name="text">The text; a line ends with a line feed.</param>
        void WriteToCaller(string text);

        /// <summary>
        /// Ends the stop that opening the line made, if the machine still stands there: the user lets
        /// it run again. A stop of the debugger's stays.
        /// </summary>
        void EndStop();

        /// <summary>
        /// Gives the line back to the machine: what is typed goes to its programs again.
        /// </summary>
        void CloseCommandLine();
    }
}
