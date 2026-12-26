//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The TDV 2200/9 S ROM dumps the tests read directly: the files in the machine's ROMs folder,
    /// found through the ROM lookup. The package holds no bytes of these chips, so a test that
    /// needs one fails with the standard text (which file, which folders were searched) when it is
    /// not installed.
    /// </summary>
    /// <remarks>
    /// Every read gives a fresh copy of the file's bytes, as the built-in dumps did, so a test or a
    /// chip may change them.
    /// </remarks>
    internal static class Tdv2200TestRoms
    {
        /// <summary>
        /// U93 965090-24, main firmware part 1 (27128, 16 KB at 0000).
        /// </summary>
        public static byte[] U93
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "u93"); }
        }

        /// <summary>
        /// U55 961127, attribute PROM (82S131, 512 bytes).
        /// </summary>
        public static byte[] U55
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "u55"); }
        }

        /// <summary>
        /// U63 965115, character generator (27128, 16 KB).
        /// </summary>
        public static byte[] U63
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "u63"); }
        }

        /// <summary>
        /// U61 067141, graphics board firmware part 1 (2764, 8 KB at Z80 0000).
        /// </summary>
        public static byte[] U61
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "u61"); }
        }

        /// <summary>
        /// U53 067142, graphics board firmware part 2 (2764, 8 KB at Z80 2000).
        /// </summary>
        public static byte[] U53
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "u53"); }
        }

        /// <summary>
        /// The 4580 keyboard ROM 965313 (2716, 2 KB).
        /// </summary>
        public static byte[] Keyboard965313
        {
            get { return TestRoms.Bytes(typeof(TDV2200Machine), "kbd"); }
        }
    }
}
