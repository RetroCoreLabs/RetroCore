//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Dragon.Keyboard
{
    /// <summary>
    /// Where the keys of the Dragon 32 and Dragon 64 sit, how wide they are and what is printed on them.
    /// </summary>
    /// <remarks>
    /// Measured on the photographs "Dragon 32-2.jpg", "Dragon 32 (RetroMadrid 2018).jpg" and
    /// "Dragon 64.jpg" of Wikimedia Commons. Both models have the same key places. The Dragon 32 has
    /// blue-black keys, the Dragon 64 dark grey ones; the print is white.
    /// </remarks>
    internal static class DragonKeyTops
    {
        /// <summary>
        /// Key colour of the Dragon 32: dark blue once the yellow light of one photograph and the blue light
        /// of the other are taken out.
        /// </summary>
        internal const string Dragon32Colour = "#1A2845";

        /// <summary>
        /// Key colour of the Dragon 64.
        /// </summary>
        internal const string Dragon64Colour = "#373739";

        /// <summary>
        /// Case colour of the Dragon 32.
        /// </summary>
        internal const string Dragon32Case = "#D7DEE4";

        /// <summary>
        /// Case colour of the Dragon 64.
        /// </summary>
        internal const string Dragon64Case = "#A69B90";

        /// <summary>
        /// Puts the keys in their real places.
        /// </summary>
        /// <param name="wiring">
        /// The layout made from the key matrix.
        /// </param>
        /// <param name="colour">
        /// The colour of the keys.
        /// </param>
        /// <param name="caseColour">
        /// The colour of the case.
        /// </param>
        /// <returns>
        /// The keyboard as it looks.
        /// </returns>
        internal static KeyboardLayout Place(KeyboardLayout wiring, string colour, string caseColour)
        {
            return new KeyTops(wiring, colour)
                .Row(0, 0.5, "1 2 3 4 5 6 7 8 9 0 : -").Key("Escape", 0, 12.5, print: "BREAK")
                .Key("Up", 1, 0, print: "↑").Row(1, 1, "Q W E R T Y U I O P @")
                    .Key("Left", 1, 12, print: "←").Key("Right", 1, 13, print: "→")
                .Key("Down", 2, 0.25, print: "↓").Row(2, 1.25, "A S D F G H J K L ;")
                    .Key("\r", 2, 11.25, 2, print: "ENTER").Key("Home", 2, 13.25, print: "CLEAR")
                .Key("LeftShift", 3, 0.25, 1.5, print: "SHIFT").Row(3, 1.75, "Z X C V B N M , . /")
                    .Key("RightShift", 3, 11.75, 1.5, print: "SHIFT")
                .Key(" ", 4, 2.75, 8, print: string.Empty)
                .Look(new KeyboardLook(caseColour, KeyLettering.Engraved) { ZeroWithStroke = true })
                .Build();
        }
    }
}
