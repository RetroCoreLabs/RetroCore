//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// Drives the ND-500 shell from the host's own console (stdin/stdout).
    /// </summary>
    /// <remarks>
    /// The simplest front end, used when the emulator is run interactively from a terminal. The
    /// telnet front end implements the same interface over a socket, so the shell itself does not
    /// know which it is talking to.
    /// </remarks>
    public class ConsoleShellTerminal : INd500ShellTerminal
    {
        /// <inheritdoc/>
        public void Write(string text)
        {
            Console.Write(text);
        }

        /// <inheritdoc/>
        public void WriteLine(string text)
        {
            Console.WriteLine(text);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Console.ReadLine returns null at end of input (a closed pipe, or Ctrl-Z / Ctrl-D), which
        /// is exactly the end-of-session signal the shell expects.
        /// </remarks>
        public string ReadLine()
        {
            return Console.ReadLine();
        }
    }
}
