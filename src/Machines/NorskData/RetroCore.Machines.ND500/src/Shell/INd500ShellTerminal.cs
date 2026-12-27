//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The terminal the ND-500 shell talks to: one line in, text out.
    /// </summary>
    /// <remarks>
    /// Deliberately line-oriented and free of any emulator type, so the shell core can be exercised
    /// headlessly in tests. The real front ends adapt to it:
    /// <list type="bullet">
    /// <item><description>the host console (stdin/stdout),</description></item>
    /// <item><description>a telnet session, via TcpListenTransport + its IAC filter,</description></item>
    /// <item><description>a MODE script, which feeds command lines from a file.</description></item>
    /// </list>
    /// </remarks>
    public interface INd500ShellTerminal
    {
        /// <summary>Write text with no trailing newline (used for the "@" prompt).</summary>
        /// <param name="text">Text to write.</param>
        void Write(string text);

        /// <summary>Write one line of text.</summary>
        /// <param name="text">Text to write; a newline is appended.</param>
        void WriteLine(string text);

        /// <summary>
        /// Read one command line.
        /// </summary>
        /// <returns>
        /// The line without its terminator, or null at end of input - which ends the session the
        /// same way EXIT does. A telnet client disconnecting reports EOF here.
        /// </returns>
        string ReadLine();
    }
}
