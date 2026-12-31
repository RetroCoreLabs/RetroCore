//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// Where the keys of the Commodore LCD sit, how wide they are, what is printed on them and their
    /// colours.
    /// </summary>
    /// <remarks>
    /// Measured on the photograph "Commodore LCD prototype.tif" of Wikimedia Commons: cream keys, a row of
    /// flat greyish function keys above them and four small cursor keys in a cross at the lower right.
    /// </remarks>
    internal static class CommodoreLcdKeyTops
    {
        // The main block begins this far below the function keys.
        private const double Main = 0.9;

        /// <summary>
        /// Puts the keys in their real places.
        /// </summary>
        /// <param name="wiring">
        /// The layout made from the key matrix.
        /// </param>
        /// <returns>
        /// The keyboard as it looks.
        /// </returns>
        internal static KeyboardLayout Place(KeyboardLayout wiring)
        {
            KeyTops keys = new KeyTops(wiring, "#E4DAC6");
            for (int i = 0; i < 8; i++) keys.Key("F" + (char)('1' + i), 0, 1.4 + (1.55 * i), 1.25, 0.5, "#CAB9AA");
            Capitals(keys, Main + 1, 1.5, "qwertyuiop");
            Capitals(keys, Main + 2, 1.75, "asdfghjkl");
            Capitals(keys, Main + 3, 2.25, "zxcvbnm");
            const double Small = 0.85;
            return keys
                .Row(Main, 0, "ESC 1 2 3 4 5 6 7 8 9 0 + -").Key("=", Main, 13).Key("DEL", Main, 14, print: "INST\nDEL")
                .Key("TAB", Main + 1, 0, 1.5).Row(Main + 1, 11.5, "@ *").Key("CLR", Main + 1, 13.5, 1.5, print: "CLR\nHOME")
                .Key("CTRL", Main + 2, 0, 1.75).Row(Main + 2, 10.75, ": ;").Key("RETURN", Main + 2, 12.75, 2.25)
                .Key("C=", Main + 3, 0).Key("SHIFT", Main + 3, 1, 1.25).Row(Main + 3, 9.25, ", . /").Key("SHIFT", Main + 3, 12.25, 1.25)
                .Key("CAPS", Main + 4, 2.25, print: "CAPS\nLOCK").Key("SPACE", Main + 4, 3.25, 8, print: string.Empty).Key("STOP", Main + 4, 11.25)
                .Key("↑", Main + 3.1, 13.6, Small, Small).Key("←", Main + 4, 12.75, Small, Small)
                .Key("→", Main + 4, 14.45, Small, Small).Key("↓", Main + 4.9, 13.6, Small, Small)
                .Look(new KeyboardLook("#E6DCC7", KeyLettering.Plain) { CapStyle = KeyCapStyle.Flat })
                .Build();
        }

        private static void Capitals(KeyTops keys, double row, double column, string letters)
        {
            for (int i = 0; i < letters.Length; i++)
            {
                keys.Key(letters[i].ToString(), row, column + i, print: char.ToUpperInvariant(letters[i]).ToString());
            }
        }
    }
}
