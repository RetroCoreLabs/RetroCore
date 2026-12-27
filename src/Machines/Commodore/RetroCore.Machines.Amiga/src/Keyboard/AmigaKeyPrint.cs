//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Amiga.Keyboard
{
    /// <summary>
    /// What is printed on the keys in each country.
    /// </summary>
    /// <remarks>
    /// Sources:
    ///  - The charts in the Amiga 500 User's Manual, appendix C: Danish C-9, British C-16, Swedish and
    ///    Finnish C-21, Norwegian C-22.
    ///  - The key maps gb, n, dk and s on the Workbench 1.3 Extras disk: what each key gives is what the
    ///    charts show on it.
    ///  - Photographs of an American, a British and a Danish A500 (Big Book of Amiga Hardware) and of a
    ///    Norwegian A3000 keyboard (amiga.kolla.no).
    /// </remarks>
    internal static class AmigaKeyPrint
    {
        /// <summary>
        /// Gets the print on the top of a key.
        /// </summary>
        /// <param name="code">
        /// The Amiga key code.
        /// </param>
        /// <param name="country">
        /// The country.
        /// </param>
        /// <returns>
        /// One text for the middle of the key, or up to five: below left (the key alone), above left
        /// (with Shift), below right, above right, middle. An empty text is no print.
        /// </returns>
        public static string[] On(byte code, KeyboardCountry country)
        {
            string[]? own;
            switch (country)
            {
                case KeyboardCountry.American: own = English(code); break;
                case KeyboardCountry.British: own = British(code) ?? English(code); break;
                case KeyboardCountry.Norwegian: own = Norwegian(code) ?? Nordic(code); break;
                case KeyboardCountry.Danish: own = Danish(code) ?? Nordic(code); break;
                default: own = Swedish(code) ?? Nordic(code); break;
            }
            return own ?? Everywhere(code);
        }

        /// <summary>
        /// Gets the print on the front of a number pad key, for programs that use the pad as a PC does.
        /// </summary>
        /// <param name="code">
        /// The Amiga key code.
        /// </param>
        /// <returns>
        /// The text, or null.
        /// </returns>
        public static string? OnFront(byte code)
        {
            switch (code)
            {
                case 0x0F: return "Ins";
                case 0x1D: return "End";
                case 0x1E: return "\u2193";
                case 0x1F: return "Pg Dn";
                case 0x2D: return "\u2190";
                case 0x2F: return "\u2192";
                case 0x3C: return "Del";
                case 0x3D: return "Home";
                case 0x3E: return "\u2191";
                case 0x3F: return "Pg Up";
                case 0x5A: return "NumL";
                case 0x5B: return "ScrL";
                case 0x5D: return "Prt Sc";
                default: return null;
            }
        }

        // Keys with the same print in all countries.
        private static string[] Everywhere(byte code)
        {
            switch (code)
            {
                case 0x00: return new[] { "`", "~" };
                case 0x01: return new[] { "1", "!" };
                case 0x04: return new[] { "4", "$" };
                case 0x05: return new[] { "5", "%" };
                case 0x0D: return new[] { "\\", "\u00A6" };     // the bar on the key is broken in two
                case 0x0F: return new[] { "0" };
                case >= 0x10 and <= 0x19: return new[] { "QWERTYUIOP"[code - 0x10].ToString() };
                case >= 0x1D and <= 0x1F: return new[] { "123"[code - 0x1D].ToString() };
                case >= 0x20 and <= 0x28: return new[] { "ASDFGHJKL"[code - 0x20].ToString() };
                case >= 0x2D and <= 0x2F: return new[] { "456"[code - 0x2D].ToString() };
                case >= 0x31 and <= 0x37: return new[] { "ZXCVBNM"[code - 0x31].ToString() };
                case 0x3C: return new[] { "." };
                case >= 0x3D and <= 0x3F: return new[] { "789"[code - 0x3D].ToString() };
                case 0x41: return new[] { "\u2190" };
                case 0x42: return new[] { "\u21E4\n\u21E5" };
                case 0x43: return new[] { "Enter" };
                case 0x44: return new[] { "\u21B5" };
                case 0x45: return new[] { "Esc" };
                case 0x46: return new[] { "Del" };
                case 0x4A: return new[] { "-" };
                case 0x4C: return new[] { "\u2191" };
                case 0x4D: return new[] { "\u2193" };
                case 0x4E: return new[] { "\u2192" };
                case 0x4F: return new[] { "\u2190" };
                case >= 0x50 and <= 0x59: return new[] { "F" + (code - 0x4F).ToString() };
                case 0x5C: return new[] { "/" };
                case 0x5D: return new[] { "*" };
                case 0x5E: return new[] { "+" };
                case 0x5F: return new[] { "Help" };
                case 0x60:
                case 0x61: return new[] { "\u21E7" };
                case 0x62: return new[] { "Caps\nLock" };
                case 0x63: return new[] { "Ctrl" };
                case 0x64:
                case 0x65: return new[] { "Alt" };
                case 0x66: return new[] { "\U0001D468" };       // a filled, slanted A
                case 0x67: return new[] { "\U0001D538" };       // the same A as an outline
                default: return Array.Empty<string>();          // Space
            }
        }

        private static string[]? English(byte code)
        {
            switch (code)
            {
                case 0x02: return new[] { "2", "@" };
                case 0x03: return new[] { "3", "#" };
                case 0x06: return new[] { "6", "^" };
                case 0x07: return new[] { "7", "&" };
                case 0x08: return new[] { "8", "*" };
                case 0x09: return new[] { "9", "(" };
                case 0x0A: return new[] { "0", ")" };
                case 0x0B: return new[] { "-", "_" };
                case 0x0C: return new[] { "=", "+" };
                case 0x1A: return new[] { "[", "{" };
                case 0x1B: return new[] { "]", "}" };
                case 0x29: return new[] { ";", ":" };
                case 0x2A: return new[] { "'", "\"" };
                case 0x38: return new[] { ",", "<" };
                case 0x39: return new[] { ".", ">" };
                case 0x3A: return new[] { "/", "?" };
                case 0x5A: return new[] { "(" };
                case 0x5B: return new[] { ")" };
                default: return null;
            }
        }

        // The chart and the key map have an apostrophe on key $00 where the photographed keyboard has a
        // grave accent, as all others have. The photograph is followed.
        private static string[]? British(byte code)
        {
            switch (code)
            {
                case 0x02: return new[] { "2", "\"" };
                case 0x03: return new[] { "3", "\u00A3" };
                case 0x2A: return new[] { "#", "@" };
                default: return null;
            }
        }

        // What the Nordic keyboards share. The right-hand print is what the key gives with Alt: the
        // character of the American keyboard.
        private static string[]? Nordic(byte code)
        {
            switch (code)
            {
                case 0x02: return new[] { "2", "\"", "", "@" };
                case 0x03: return new[] { "3", "\u00A3", "", "#" };
                case 0x06: return new[] { "6", "&", "", "^" };
                case 0x07: return new[] { "7", "/", "", "&" };
                case 0x08: return new[] { "8", "(", "", "*" };
                case 0x09: return new[] { "9", ")", "", "(" };
                case 0x0A: return new[] { "0", "=", "", ")" };
                case 0x0B: return new[] { "+", "?", "-", "_" };
                case 0x0C: return new[] { "\u00B4", "`", "=", "+" };
                case 0x1A: return new[] { "\u00C5" };
                case 0x1B: return new[] { "\u00A8", "^" };
                case 0x2B: return new[] { "'", "*" };
                case 0x30: return new[] { "<", ">" };
                case 0x38: return new[] { ",", ";", "", "<" };
                case 0x39: return new[] { ".", ":", "", ">" };
                case 0x3A: return new[] { "-", "_", "/", "?" };
                case 0x5A: return new[] { "[", "{" };
                case 0x5B: return new[] { "]", "}" };
                default: return null;
            }
        }

        private static string[]? Norwegian(byte code)
        {
            switch (code)
            {
                case 0x29: return Letter("\u00D8", ";", ":");
                case 0x2A: return Letter("\u00C6", "'", "\"");
                case 0x30: return new[] { "<", ">", "\\", "\u00A6" };
                default: return null;
            }
        }

        private static string[]? Danish(byte code)
        {
            switch (code)
            {
                case 0x03: return new[] { "3", "#" };
                case 0x04: return new[] { "4", "\u00A4", "", "$" };
                case 0x29: return Letter("\u00C6", ";", ":");
                case 0x2A: return Letter("\u00D8", "'", "\"");
                default: return null;
            }
        }

        private static string[]? Swedish(byte code)
        {
            switch (code)
            {
                case 0x29: return Letter("\u00D6", ";", ":");
                case 0x2A: return Letter("\u00C4", "'", "\"");
                default: return null;
            }
        }

        private static string[] Letter(string letter, string belowRight, string aboveRight) => new[] { "", "", belowRight, aboveRight, letter };
    }
}
