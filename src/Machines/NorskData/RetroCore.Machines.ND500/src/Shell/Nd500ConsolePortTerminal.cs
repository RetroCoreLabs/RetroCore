//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION
using System;
using System.Text;
using RetroCore.CPU.ND500.Sintran.FileSystem;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The SINTRAN command line on the machine's own console port. A program that is started from
    /// it uses the same port through the emulated SINTRAN.
    /// </summary>
    /// <remarks>
    /// The line editing is that of <see cref="Nd500TelnetTerminal.ReadLine"/>: the shell echoes what
    /// is typed, backspace takes a character away and ESC drops the line.
    /// </remarks>
    public sealed class Nd500ConsolePortTerminal : INd500ShellTerminal
    {
        private readonly BlockingConsoleIO _console;
        private volatile bool _stopped;

        /// <summary>Makes the terminal.</summary>
        /// <param name="console">The machine's console, which the typed characters come from and the text goes to.</param>
        public Nd500ConsolePortTerminal(BlockingConsoleIO console)
        {
            _console = console ?? throw new ArgumentNullException(nameof(console));
        }

        /// <summary>Ends the session: the read that waits, and every later one, gives no line.</summary>
        public void Stop() => _stopped = true;

        /// <inheritdoc/>
        public void Write(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                // A terminal needs both; the shell writes some lines with only the line feed.
                if (text[i] == '\n' && (i == 0 || text[i - 1] != '\r')) _console.WriteChar('\r');
                _console.WriteChar(text[i]);
            }
        }

        /// <inheritdoc/>
        public void WriteLine(string text)
        {
            Write(text);
            Write("\r\n");
        }

        /// <inheritdoc/>
        public string ReadLine()
        {
            StringBuilder line = new StringBuilder(80);
            while (!_stopped && !_console.IsShutdown)
            {
                int c = _console.ReadChar();   // waits a moment, -1 when nothing was typed
                switch (c)
                {
                    case < 0 or 0 or '\n':
                        break;
                    case '\r':
                        Write("\r\n");
                        return line.ToString();
                    case 27:
                        Write("\r\nABORTED\r\n");
                        return string.Empty;
                    case 8 or 127:
                        if (line.Length == 0) break;
                        line.Length--;
                        Write("\b \b");
                        break;
                    default:
                        line.Append((char)c);
                        _console.WriteChar(c);
                        break;
                }
            }

            return null;   // the end of the session, as the interface has it
        }
    }
}
#endif
