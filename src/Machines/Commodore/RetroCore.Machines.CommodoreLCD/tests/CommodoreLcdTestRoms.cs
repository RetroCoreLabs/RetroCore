//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The Commodore LCD ROM dumps the tests read directly: the files in the machine's ROMs folder,
    /// found through the ROM lookup. The package holds no ROM bytes, so a test that needs one fails
    /// with the standard text (which file, which folders were searched) when it is not installed.
    /// </summary>
    /// <remarks>
    /// Each dump is read from disk once and kept. A test that changes the bytes must copy them
    /// first.
    /// </remarks>
    internal static class CommodoreLcdTestRoms
    {
        private static byte[]? s_kernal;
        private static byte[]? s_applications;
        private static byte[]? s_wordProcessor;
        private static byte[]? s_spreadsheet;
        private static byte[]? s_character;

        /// <summary>U102 — KERNAL ROM (32 KB). Contains the reset and interrupt vectors.</summary>
        public static byte[] KernalU102
        {
            get { return s_kernal ??= TestRoms.Bytes(typeof(CommodoreLcdMachine), "kernal"); }
        }

        /// <summary>U103 — applications ROM (32 KB).</summary>
        public static byte[] ApplicationsU103
        {
            get { return s_applications ??= TestRoms.Bytes(typeof(CommodoreLcdMachine), "applications"); }
        }

        /// <summary>U104 — word processor / terminal / memo-pad ROM (32 KB).</summary>
        public static byte[] WordProcessorU104
        {
            get { return s_wordProcessor ??= TestRoms.Bytes(typeof(CommodoreLcdMachine), "wordprocessor"); }
        }

        /// <summary>U105 — spreadsheet / calculator ROM (32 KB).</summary>
        public static byte[] SpreadsheetU105
        {
            get { return s_spreadsheet ??= TestRoms.Bytes(typeof(CommodoreLcdMachine), "spreadsheet"); }
        }

        /// <summary>U16 — LCD character generator ROM (4 KB).</summary>
        public static byte[] CharacterRomU16
        {
            get { return s_character ??= TestRoms.Bytes(typeof(CommodoreLcdMachine), "character"); }
        }
    }
}
