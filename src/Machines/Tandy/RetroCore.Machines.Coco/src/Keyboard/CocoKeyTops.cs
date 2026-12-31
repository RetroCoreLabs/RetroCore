//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Coco.Keyboard
{
    /// <summary>
    /// Where the keys of the three Color Computers sit, how wide they are, what is printed on them and
    /// their colours.
    /// </summary>
    /// <remarks>
    /// Measured on these photographs of Wikimedia Commons:
    ///  - Color Computer: "TRS-80 Color Computer 1.jpg" and "TRS-80 Color Computer 1 front right.jpg".
    ///  - Color Computer 2: "TRS-80 Color Computer 2-64K.jpg".
    ///  - Color Computer 3: "TRS-80 Color Computer 3.jpg".
    /// </remarks>
    internal static class CocoKeyTops
    {
        /// <summary>
        /// Puts the keys in the places of the given model.
        /// </summary>
        /// <param name="wiring">
        /// The layout made from the key matrix.
        /// </param>
        /// <param name="model">
        /// The Color Computer.
        /// </param>
        /// <returns>
        /// The keyboard as it looks.
        /// </returns>
        internal static KeyboardLayout Place(KeyboardLayout wiring, CocoModel model)
        {
            if (model == CocoModel.Coco3) return Coco3(wiring);
            return model == CocoModel.Coco1
                ? Coco12(wiring, "#B4B3AF", "#FFFADB", "#CC483D", 2.0, 4.25, 5.5, new KeyboardLook("#AFB6B7", KeyLettering.EngravedWide) { PanelColor = "#414749", CapStyle = KeyCapStyle.Flat })
                : Coco12(wiring, "#E4DBD0", "#FAFAF6", "#A6201E", 1.5, 3.0, 8.0, new KeyboardLook("#ECE0D6", KeyLettering.PlainBold) { PanelColor = "#353136" });
        }

        // The first two models differ in the width of ENTER, in the space bar and in the colours.
        private static KeyboardLayout Coco12(KeyboardLayout wiring, string grey, string white, string red,
            double enterWidth, double spaceColumn, double spaceWidth, KeyboardLook look)
        {
            return new KeyTops(wiring, grey)
                .Row(0, 0.5, "1 2 3 4 5 6 7 8 9 0 : -").Key("Escape", 0, 12.5, colour: red, print: "BREAK")
                .Key("Up", 1, 0, colour: white, print: "↑").Row(1, 1, "Q W E R T Y U I O P @")
                    .Key("Left", 1, 12, colour: white, print: "←").Key("Right", 1, 13, colour: white, print: "→")
                .Key("Down", 2, 0.25, colour: white, print: "↓").Row(2, 1.25, "A S D F G H J K L ;")
                    .Key("\r", 2, 11.25, enterWidth, colour: white, print: "ENTER")
                    .Key("Home", 2, 11.25 + enterWidth, colour: white, print: "CLEAR")
                .Key("LeftShift", 3, 0.25, 1.5, colour: white, print: "SHIFT").Row(3, 1.75, "Z X C V B N M , . /")
                    .Key("RightShift", 3, 11.75, 1.5, colour: white, print: "SHIFT")
                .Key(" ", 4, spaceColumn, spaceWidth, print: string.Empty)
                .Look(look)
                .Build();
        }

        private static KeyboardLayout Coco3(KeyboardLayout wiring)
        {
            const string White = "#FDFFFE";
            return new KeyTops(wiring, "#E6DDD6")
                .Row(0, 0.5, "1 2 3 4 5 6 7 8 9 0 : -").Key("Escape", 0, 13.5, colour: "#B22E32", print: "ESC\nBREAK")
                .Key("ALT", 1, 0, colour: White).Row(1, 1, "Q W E R T Y U I O P @")
                    .Key("Home", 1, 12, colour: White, print: "CLEAR").Key("Up", 1, 13, print: "↑")
                .Key("CTRL", 2, 0.25, colour: White).Row(2, 1.25, "A S D F G H J K L ;")
                    .Key("\r", 2, 11.25, 1.25, colour: White, print: "ENTER")
                    .Key("Left", 2, 12.5, print: "←").Key("Right", 2, 13.5, print: "→")
                .Key("LeftShift", 3, 0.5, 1.25, colour: White, print: "SHIFT").Row(3, 1.75, "Z X C V B N M , . /")
                    .Key("RightShift", 3, 11.75, 1.25, colour: White, print: "SHIFT").Key("Down", 3, 13, print: "↓")
                .Key(" ", 4, 2.75, 8, print: string.Empty).Key("F1", 4, 12.4, colour: White).Key("F2", 4, 13.4, colour: White)
                .Look(new KeyboardLook("#DAD3C3", KeyLettering.PlainBold) { PanelColor = "#696566", PrintAtTopLeft = true })
                .Build(onlyPlaced: true);
        }
    }
}
