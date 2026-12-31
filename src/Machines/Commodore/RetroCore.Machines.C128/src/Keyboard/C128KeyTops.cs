//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.C128.Keyboard
{
    /// <summary>
    /// Where the keys of the Commodore 128 sit, how wide they are and their colours, and the keys it has
    /// more than the Commodore 64.
    /// </summary>
    /// <remarks>
    /// Measured on the photograph "Commodore-128.jpg" of Wikimedia Commons: light keys, and a grey row at
    /// the top with ESC to CAPS LOCK, HELP to NO SCROLL, four cursor keys and the function keys.
    /// </remarks>
    internal static class C128KeyTops
    {
        /// <summary>
        /// The grey-blue print on the front of the keys. On the photograph it is #8F97A3 and hard to read;
        /// here it is darker, so that it can be read.
        /// </summary>
        internal const uint FrontInk = 0xFF566072;

        private const string Light = "#D5D4D2";
        private const string Grey = "#B3B0AD";

        // The main block begins this far below the grey row.
        private const double Main = 1.6;

        /// <summary>
        /// The keys the Commodore 128 has more than the Commodore 64, not yet in their places.
        /// </summary>
        /// <returns>
        /// The section with these keys.
        /// </returns>
        /// <remarks>
        /// CAPS LOCK and 40/80 DISPLAY are switches on lines of their own, not contacts of the key matrix.
        /// 40/80 DISPLAY is drawn and sends nothing: it is read when the machine starts, and is an option
        /// of the machine.
        /// </remarks>
        internal static KeyboardSection ExtraKeys()
        {
            KeyDefinition[] keys =
            {
                Extra("ESC", HostKey.F9), Extra("TAB", HostKey.F10),
                new KeyDefinition(0, 0, 1, 1, KeyCategory.Modifier, KeyRenderMode.Text, null, KeyModifier.Alt,
                    new[] { new KeyLegend("ALT") }, new[] { KeyOutput.Host(HostKey.F11) }, -1, -1),
                Extra("CAPS\nLOCK", HostKey.CapsLock), Extra("HELP", HostKey.F12), Extra("LINE\nFEED", HostKey.PageDown),
                Extra("40/80\nDISPLAY", HostKey.None), Extra("NO\nSCROLL", HostKey.Scroll),
                Extra("↑", HostKey.Up), Extra("↓", HostKey.Down), Extra("←", HostKey.Left), Extra("→", HostKey.Right),
                Extra("7", HostKey.NumPad7), Extra("8", HostKey.NumPad8), Extra("9", HostKey.NumPad9), Extra("+", HostKey.Add),
                Extra("4", HostKey.NumPad4), Extra("5", HostKey.NumPad5), Extra("6", HostKey.NumPad6), Extra("-", HostKey.Subtract),
                Extra("1", HostKey.NumPad1), Extra("2", HostKey.NumPad2), Extra("3", HostKey.NumPad3),
                Extra("E\nN\nT\nE\nR", HostKey.NumPadEnter), Extra("0", HostKey.NumPad0), Extra(".", HostKey.Decimal),
            };
            return new KeyboardSection("extra", 0, 0, keys);
        }

        /// <summary>
        /// Puts the keys in their real places.
        /// </summary>
        /// <param name="wiring">
        /// The layout made from the key matrix, with the section of <see cref="ExtraKeys"/> last.
        /// </param>
        /// <returns>
        /// The keyboard as it looks.
        /// </returns>
        internal static KeyboardLayout Place(KeyboardLayout wiring)
        {
            // The main block first: some of its signs are also on the other keys.
            KeyTops keys = new KeyTops(wiring, Light)
                .Row(Main, 0.25, "← 1 2 3 4 5 6 7 8 9 0 + - £").Key("CLR HOME", Main, 14.25).Key("INST DEL", Main, 15.25)
                .Key("CTRL", Main + 1, 0.25, 1.5, print: "CONTROL").Row(Main + 1, 1.75, "Q W E R T Y U I O P @ * ↑")
                    .Key("RESTORE", Main + 1, 14.75, 1.5)
                .Key("RUN STOP", Main + 2, 0).Key("SHIFT LOCK", Main + 2, 1).Row(Main + 2, 2, "A S D F G H J K L : ; =")
                    .Key("RETURN", Main + 2, 14, 2)
                .Key("C=", Main + 3, 0).Key("SHIFT", Main + 3, 1, 1.5).Row(Main + 3, 2.5, "Z X C V B N M , . /")
                    .Key("SHIFT", Main + 3, 12.5, 1.5)
                    .Key("↑↓", Main + 3, 14, print: "↑\nCRSR\n↓").Key("←→", Main + 3, 15, print: "←\nCRSR\n→")
                .Key("SPACE", Main + 4, 3.5, 9, print: string.Empty);

            string[] grey =
            {
                "ESC", "TAB", "ALT", "CAPS LOCK", "HELP", "LINE FEED", "40/80 DISPLAY", "NO SCROLL",
                "↑", "↓", "←", "→", "F1", "F3", "F5", "F7",
            };
            double[] groups = { 0.25, 6.25, 12.25, 17 };
            for (int i = 0; i < grey.Length; i++) keys.Key(grey[i], 0, groups[i / 4] + (i % 4), colour: Grey);

            keys.Row(Main, 17, "7 8 9 +").Row(Main + 1, 17, "4 5 6 -").Row(Main + 2, 17, "1 2 3")
                .Key("E N T E R", Main + 2, 20, 1, 2).Key("0", Main + 3, 17, 2).Key(".", Main + 3, 19);
            // The names of the colours and of the four other function keys are on the front.
            string[] front = { "Blk\nOrng", "Wht\nBrn", "Red\nL Red", "Cyn\nD Gry", "Pur\nM Gry", "Grn\nL Grn", "Blu\nL Blu", "Yel\nL Gry", "Rvs\nOn", "Rvs\nOff" };
            for (int i = 0; i < front.Length; i++) keys.Front(((char)('0' + ((i + 1) % 10))).ToString(), front[i], FrontInk);
            return keys.Look(new KeyboardLook("#D5D4D2", KeyLettering.Geometric) { PrintAtTopLeft = true, ZeroWithStroke = true }).Build();
        }

        private static KeyDefinition Extra(string print, HostKey key)
        {
            KeyOutput[] outputs = key == HostKey.None ? System.Array.Empty<KeyOutput>() : new[] { KeyOutput.Host(key) };
            return new KeyDefinition(0, 0, 1, 1, KeyCategory.Special, KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend(print) }, outputs, -1, -1);
        }
    }
}
