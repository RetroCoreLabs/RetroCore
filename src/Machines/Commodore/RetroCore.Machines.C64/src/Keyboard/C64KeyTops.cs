//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.C64.Keyboard
{
    /// <summary>
    /// Where the keys of the Commodore 64 sit, how wide they are and their colours.
    /// </summary>
    /// <remarks>
    /// Measured on the photograph "Commodore-64-Computer-FL.jpg" of Wikimedia Commons: dark brown keys
    /// with white print and grey-beige function keys.
    /// </remarks>
    internal static class C64KeyTops
    {
        private const string Brown = "#352C1B";
        private const string Beige = "#9C9580";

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
            return new KeyTops(wiring, Brown)
                .Row(0, 0.25, "← 1 2 3 4 5 6 7 8 9 0 + - £").Key("CLR HOME", 0, 14.25).Key("INST DEL", 0, 15.25)
                .Key("CTRL", 1, 0.25, 1.5).Row(1, 1.75, "Q W E R T Y U I O P @ * ↑").Key("RESTORE", 1, 14.75, 1.5)
                .Key("RUN STOP", 2, 0).Key("SHIFT LOCK", 2, 1).Row(2, 2, "A S D F G H J K L : ; =").Key("RETURN", 2, 14, 2)
                .Key("C=", 3, 0).Key("SHIFT", 3, 1, 1.5).Row(3, 2.5, "Z X C V B N M , . /").Key("SHIFT", 3, 12.5, 1.5)
                    .Key("↑↓", 3, 14, print: "↑\nCRSR\n↓").Key("←→", 3, 15, print: "←\nCRSR\n→")
                .Key("SPACE", 4, 3, 9, print: string.Empty)
                .Key("F1", 0, 17.5, 1.5, print: "f 1", colour: Beige).Key("F3", 1, 17.5, 1.5, print: "f 3", colour: Beige)
                .Key("F5", 2, 17.5, 1.5, print: "f 5", colour: Beige).Key("F7", 3, 17.5, 1.5, print: "f 7", colour: Beige)
                .Front("1", "BLK")
                .Front("2", "WHT")
                .Front("3", "RED")
                .Front("4", "CYN")
                .Front("5", "PUR")
                .Front("6", "GRN")
                .Front("7", "BLU")
                .Front("8", "YEL")
                .Front("9", "RVS\nON")
                .Front("0", "RVS\nOFF")
                .Front("f 1", "f 2")
                .Front("f 3", "f 4")
                .Front("f 5", "f 6")
                .Front("f 7", "f 8")
                .Look(new KeyboardLook("#D1CCB9", KeyLettering.Commodore64))
                .Build();
        }
    }
}
