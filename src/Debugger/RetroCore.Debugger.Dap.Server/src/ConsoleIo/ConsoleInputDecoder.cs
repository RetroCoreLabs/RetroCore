//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Debugger.Dap.Server.ConsoleIo
{
    /// <summary>
    /// Turns the text of a <c>consoleWrite</c> request into the bytes to type at a machine's
    /// console.
    /// </summary>
    /// <remarks>
    /// <para>From the ND-100 machine's debugger file, where this was first written:</para>
    /// Send keyboard input to the ND-100 console over DAP.
    /// Without this the base class answers "Console input not supported on this machine",
    /// so a headless session could READ the console but never TYPE at it - which makes
    /// unattended driving of SINTRAN (login, set-avail, the ND-500 monitor) impossible.
    /// The C port nd100x has had console write since its cmd_console_write.
    ///
    /// The escape handling matches the MCP client's documented contract: \r Enter, \n LF,
    /// \t Tab, Escape (a backslash, the letter u and 001B) - Escape being the one that actually matters here, since it is
    /// what wakes a SINTRAN terminal to the "ENTER" prompt.
    /// <para>Here the answer to a machine without a console port is given by the session. The
    /// Escape form is written as a backslash, the letter u and 001B.</para>
    /// </remarks>
    internal static class ConsoleInputDecoder
    {
#if false
        // One line of the comment above, word for word as it stood in the ND-100 machine's
        // debugger file. It holds a real Escape character (byte 1B) where the text above says
        // "Escape (a backslash, the letter u and 001B)". Such a byte may not stand in an XML
        // comment, so the line is kept here, outside what the compiler reads.
        /// \t Tab,  Escape - Escape being the one that actually matters here, since it is
#endif

        /// <summary>Decodes the text of a console write.</summary>
        /// <param name="input">The text as the client sent it; null counts as empty.</param>
        /// <param name="hex">
        /// True when the whole text is pairs of hex digits (the request's <c>hex</c> flag). Text
        /// that starts with <c>hex:</c> is read the same way without the flag.
        /// </param>
        /// <param name="bytes">The list the bytes are added to, in typing order.</param>
        public static void Decode(string? input, bool hex, List<byte> bytes)
        {
            if (input == null) input = string.Empty;

            // "hex:1B0D" - raw bytes. This is how a client sends control characters that do not
            // survive JSON transport intact, and ESC (0x1B) is the important one: it is what
            // wakes a SINTRAN terminal to the "ENTER" prompt. DECODING IS THE SERVER'S JOB -
            // sending the literal text "hex:1B" to the terminal (which is what this did before)
            // types six harmless characters and looks exactly like a dead console.
            bool hexPrefix = input.StartsWith("hex:", StringComparison.OrdinalIgnoreCase);
            if (hex || hexPrefix)
            {
                ReadOnlySpan<char> digits = hexPrefix ? input.AsSpan(4) : input.AsSpan();
                for (int i = 0; i + 1 < digits.Length; i += 2)
                {
                    if (byte.TryParse(digits.Slice(i, 2),
                        System.Globalization.NumberStyles.HexNumber, null, out byte b))
                    {
                        bytes.Add(b);
                    }
                }
                return;
            }

            // Backslash escapes, per the client contract: \r Enter, \n LF, \t Tab,
            //  Escape, \\ a literal backslash.
            // (The Escape form is a backslash, the letter u and 001B.)
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c == '\\' && i + 1 < input.Length)
                {
                    char n = input[i + 1];
                    if (n == 'r') { bytes.Add((byte)'\r'); i++; continue; }
                    if (n == 'n') { bytes.Add((byte)'\n'); i++; continue; }
                    if (n == 't') { bytes.Add((byte)'\t'); i++; continue; }
                    if (n == '\\') { bytes.Add((byte)'\\'); i++; continue; }
                    if ((n == 'u' || n == 'U') && i + 5 < input.Length
                        && ushort.TryParse(input.AsSpan(i + 2, 4),
                            System.Globalization.NumberStyles.HexNumber, null, out ushort u))
                    {
                        // One byte per character: a console line carries bytes.
                        bytes.Add((byte)u);
                        i += 5;
                        continue;
                    }
                }
                bytes.Add((byte)c);
            }
        }
    }
}
