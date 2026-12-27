//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Sintran.FileSystem;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The console a MODE script is read through: input comes from the script text, output still
    /// goes to the real terminal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ONE of these serves both the MODE line-reader and any program the script starts, which is
    /// the whole point: a script may run NC and then supply NC's own commands on the following
    /// lines. Both draw from the same position in the same text, so the program picks up exactly
    /// where the script reader stopped.
    /// </para>
    /// <para>
    /// Output is passed through to the console that was installed before the script started, so
    /// command echo and program output still reach the user's terminal (or telnet client). This is
    /// why a capture-to-buffer console cannot be reused here.
    /// </para>
    /// <para>Mirrors nd500x's g_mode_console (mode_read_char / mode_write_char / ...).</para>
    /// </remarks>
    public sealed class Nd500ModeConsole : IConsoleIO
    {
        private readonly string _text;
        private readonly IConsoleIO _output;
        private int _pos;

        /// <summary>Create a console over a script's text.</summary>
        /// <param name="text">The script, read as the input stream.</param>
        /// <param name="output">Console the script's output is passed through to; may be null.</param>
        public Nd500ModeConsole(string text, IConsoleIO output)
        {
            _text = text ?? "";
            _output = output;
        }

        /// <summary>True once the whole script has been consumed.</summary>
        /// <remarks>
        /// EOF ending the run is CORRECT here and is what stops a program the script started: MON
        /// 503B DVINST treats "-1 with IsShutdown" as batch end. An interactive console would
        /// instead block, which is why this must not claim to be interactive.
        /// </remarks>
        public bool IsShutdown => _pos >= _text.Length;

        /// <summary>False - a script is a batch stream with no user behind it.</summary>
        /// <remarks>
        /// DVINST yields and waits when the console is interactive. A script never gains more input
        /// by waiting, so claiming interactive would hang the run at the end of the file instead of
        /// ending it.
        /// </remarks>
        public bool IsInteractive => false;

        /// <summary>Always 0 - the script is not the device's input ring.</summary>
        /// <remarks>
        /// MON 313B IBRISZ reports what is ALREADY QUEUED in the terminal's input buffer. A MODE
        /// script models a terminal being typed at: nothing is queued until a read pulls it. The C
        /// emulator behaves the same way in script mode (mon_get_console_input_remaining reads the
        /// QUEUED console's counter, which script runs never populate - it returns 0 throughout a
        /// full LINK-HELLO run, oracle DOM md5 9ebe3f6e...). Reporting the remaining script length
        /// here made the ND LINKER take its eager "command already waiting" path after the banner
        /// (call to 0xB00476B8 from 0xB0039199, absent from the C frame log) and spin at
        /// 0xB0039Cxx instead of doing the suspend-driven read the shell feeds line-by-line.
        /// [LINKER-B01 fix part 3, 2026-08-09]
        /// </remarks>
        public int InputRemaining => 0;

        /// <summary>Always 0 - same reasoning as <see cref="InputRemaining"/>.</summary>
        /// <remarks>MON 313B IBRISZ's NoUntilBreak: nothing queued means no break queued either.</remarks>
        public int InputUntilBreak => 0;

        /// <summary>Read the next script character, or -1 at end of script.</summary>
        /// <returns>The character, with LF reported as CR; -1 at end.</returns>
        /// <remarks>SINTRAN's line break is CR, so a host LF is handed over as CR.</remarks>
        public int ReadChar()
        {
            if (_pos >= _text.Length) return -1;
            char c = _text[_pos++];
            return c == '\n' ? '\r' : c;
        }

        /// <summary>Pass a character through to the real terminal.</summary>
        /// <param name="ch">Character to write.</param>
        public void WriteChar(int ch)
        {
            _output?.WriteChar(ch);
        }

        /// <summary>True while script text remains.</summary>
        /// <returns>True when a character can be read without blocking.</returns>
        public bool IsInputAvailable()
        {
            return _pos < _text.Length;
        }

        /// <summary>
        /// Read one script line, without the line break.
        /// </summary>
        /// <returns>The line, or null at end of script.</returns>
        /// <remarks>
        /// Advances the SAME position the program-facing <see cref="ReadChar"/> uses - that shared
        /// cursor is what lets a script hand its remaining lines to a program it just started.
        /// </remarks>
        public string ReadLine()
        {
            if (_pos >= _text.Length) return null;

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (_pos < _text.Length)
            {
                char c = _text[_pos++];
                if (c == '\n' || c == '\r')
                {
                    // Swallow the partner of a CRLF pair so it does not read as a blank line.
                    if (_pos < _text.Length && (_text[_pos] == '\n' || _text[_pos] == '\r') &&
                        _text[_pos] != c)
                    {
                        _pos++;
                    }
                    return sb.ToString();
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
