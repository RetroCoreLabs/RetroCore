//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Tiki100.Keyboard
{
    /// <summary>
    /// Where the keys of the TIKI-100 sit, how wide they are, what is printed on them and their colours.
    /// </summary>
    /// <remarks>
    /// Read from the photographs of the Deskthority wiki page "Tiki 100": the Kontiki 100 of 1984 and the
    /// machine of the Norwegian Telemuseum. The keys have round tops, and the widths are those of the
    /// Tandberg keyboards of the same years: the main block is 15.46 key widths in every row.
    /// HJELP also has a lamp on the photographs. What lights it is not known, so it is not drawn.
    /// </remarks>
    internal static class TikiKeyTops
    {
        private const string White = "#C3BEB2";
        private const string Orange = "#BD8A3A";
        private const string Red = "#CD5639";
        private const double EditingColumn = 15.96;
        private const double KeypadColumn = 19.46;

        /// <summary>
        /// The lamp in the GRAFIKK key.
        /// </summary>
        internal const string GraphicsLampId = "grafikk";

        /// <summary>
        /// The lamp in the LOCK key.
        /// </summary>
        internal const string LockLampId = "lock";

        private const uint LampOn = 0xFFFF3030;
        private const uint LampOff = 0xFF7C6C65;

        private static readonly KeyShape s_white = new KeyShape(topColor: "#D4D3C6", topEdgeColor: "#AFACA0");
        private static readonly KeyShape s_orange = new KeyShape(topColor: "#C08326", topEdgeColor: "#96651E");
        private static readonly KeyShape s_red = new KeyShape(topColor: "#CA451C", topEdgeColor: "#9E3415");

        // Contact (column, row), then the place on the keypad (row, column).
        private static readonly int[] s_keypad =
        {
            9, 0, 0, 0,  9, 1, 0, 1,  9, 2, 0, 2,  0, 5, 0, 3,         // + - * /
            9, 3, 1, 0,  9, 4, 1, 1,  9, 5, 1, 2,  9, 6, 1, 3,         // 7 8 9 %
            10, 0, 2, 0,  10, 1, 2, 1,  10, 2, 2, 2,  9, 7, 2, 3,      // 4 5 6 =
            10, 4, 3, 0,  11, 2, 3, 1,  11, 3, 3, 2,                   // 1 2 3
            10, 5, 4, 0,  10, 6, 4, 2,                                 // 0 .
        };

        /// <summary>
        /// Puts the keys in their real places.
        /// </summary>
        /// <param name="wiring">
        /// The layout made from the key matrix.
        /// </param>
        /// <returns>
        /// The keyboard as it looks. A PC key that is only a second way to the same contact is left out.
        /// </returns>
        internal static KeyboardLayout Place(KeyboardLayout wiring)
        {
            KeyTops keys = new KeyTops(wiring, White);

            // The keypad first and by contact: its signs are on the main block too.
            for (int i = 0; i < s_keypad.Length; i += 4)
            {
                bool zero = s_keypad[i] == 10 && s_keypad[i + 1] == 5;
                keys.Contact(s_keypad[i], s_keypad[i + 1], s_keypad[i + 2], KeypadColumn + s_keypad[i + 3], zero ? 2 : 1, s_white);
            }

            keys.Key(HostKey.Oem3.ToString(), 0, 0, 1.46, 1, Orange, "GRA\nFIKK", s_orange, Lamp(GraphicsLampId, "GRAFIKK"));
            Run(keys, 0, 1.46, "1234567890+@");
            Special(keys, HostKey.Oem2.ToString(), 0, 13.46, "UTVID");
            Special(keys, "\b", 0, 14.46, "SLETT");

            Special(keys, HostKey.Escape.ToString(), 1, 0, "BRYT");
            Special(keys, HostKey.LeftCtrl.ToString(), 1, 1, "CTRL");
            Run(keys, 1, 2, "qwertyuiop\u00E5^");
            Special(keys, HostKey.Apps.ToString(), 1, 14, "HJELP", 1.46);

            Special(keys, HostKey.Insert.ToString(), 2, 0, "ANGRE");
            keys.Key(HostKey.CapsLock.ToString(), 2, 1, 1.26, print: "LOCK", shape: s_white, lamp: Lamp(LockLampId, "LOCK"));
            Run(keys, 2, 2.26, "asdfghjkl\u00F8\u00E6");
            keys.Key("'", 2, 13.26, 1.2, shape: s_white);
            Special(keys, "\r", 2, 14.46, "↵", 1, 2);

            Plain(keys, HostKey.LeftShift.ToString(), 3, 0, "SHIFT", 1.73);
            Run(keys, 3, 1.73, "<zxcvbnm,.-");
            Plain(keys, HostKey.RightShift.ToString(), 3, 12.73, "SHIFT", 1.73);

            // The space bar, from the left edge of X to the right edge of the key with the colon.
            Plain(keys, " ", 4, 3.73, "", 8);

            Special(keys, HostKey.F1.ToString(), 0, EditingColumn, "F1");
            Special(keys, HostKey.F2.ToString(), 0, EditingColumn + 1, "F2");
            Special(keys, HostKey.F3.ToString(), 0, EditingColumn + 2, "F3");
            Special(keys, HostKey.F4.ToString(), 1, EditingColumn, "F4");
            Special(keys, HostKey.F5.ToString(), 1, EditingColumn + 1, "F5");
            Special(keys, HostKey.F6.ToString(), 1, EditingColumn + 2, "F6");
            Arrow(keys, HostKey.PageUp.ToString(), 2, 0, "\u21D1");
            Arrow(keys, HostKey.Up.ToString(), 2, 1, "\u2191");
            Arrow(keys, HostKey.PageDown.ToString(), 2, 2, "\u21D3");
            Arrow(keys, HostKey.Left.ToString(), 3, 0, "\u2190");
            Arrow(keys, HostKey.Home.ToString(), 3, 1, "\u2196");
            Arrow(keys, HostKey.Right.ToString(), 3, 2, "\u2192");
            Arrow(keys, "\t", 4, 0, "\u21E4");
            Arrow(keys, HostKey.Down.ToString(), 4, 1, "\u2193");
            Arrow(keys, HostKey.Tab.ToString(), 4, 2, "\u21E5");

            Special(keys, "\r", 3, KeypadColumn + 3, "↵", 1, 2);
            return keys.Look(new KeyboardLook("#E9E9E8", KeyLettering.Engraved)).Build(onlyPlaced: true);
        }

        // At the left edge of the key, as on the photographs.
        private static KeyboardIndicator Lamp(string id, string label)
            => new KeyboardIndicator(id, label, IndicatorPlacement.OnKey, 0, 0, LampOn, LampOff, 0.1, 0.5);

        // White keys side by side; a letter is printed as a capital.
        private static void Run(KeyTops keys, double row, double column, string signs)
        {
            for (int i = 0; i < signs.Length; i++)
            {
                string? print = char.IsLetter(signs[i]) ? char.ToUpperInvariant(signs[i]).ToString() : null;
                keys.Key(signs[i].ToString(), row, column + i, print: print, shape: s_white);
            }
        }

        private static void Plain(KeyTops keys, string name, double row, double column, string print, double width)
            => keys.Key(name, row, column, width, print: print, shape: s_white);

        private static void Special(KeyTops keys, string name, double row, double column, string print, double width = 1, double height = 1)
            => keys.Key(name, row, column, width, height, Orange, print, s_orange);

        private static void Arrow(KeyTops keys, string name, double row, double column, string print)
            => keys.Key(name, row, EditingColumn + column, colour: Red, print: print, shape: s_red);
    }
}
