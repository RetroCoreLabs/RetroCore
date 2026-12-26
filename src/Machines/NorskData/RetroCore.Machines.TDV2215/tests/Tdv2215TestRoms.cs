//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The TDV 2215 ROM dumps the tests read directly: the files in the machine's ROMs folder, found
    /// through the ROM lookup. The package holds no bytes of these chips, so a test that needs one
    /// fails with the standard text (which file, which folders were searched) when it is not
    /// installed.
    /// </summary>
    /// <remarks>
    /// Each dump is read from disk once and kept, because some tests read a chip entry by entry in
    /// a loop. A test that changes the bytes must copy them first.
    /// </remarks>
    internal static class Tdv2215TestRoms
    {
        private static byte[]? s_u31;
        private static byte[]? s_u32;
        private static byte[]? s_u33;
        private static byte[]? s_u55;
        private static byte[]? s_u63;

        /// <summary>
        /// U31, firmware part 1 of 3 (2764, 8 KB at 0x0000).
        /// </summary>
        public static byte[] U31
        {
            get { return s_u31 ??= TestRoms.Bytes(typeof(TDV2215Machine), "u31"); }
        }

        /// <summary>
        /// U32, firmware part 2 of 3 (2764, 8 KB at 0x2000).
        /// </summary>
        public static byte[] U32
        {
            get { return s_u32 ??= TestRoms.Bytes(typeof(TDV2215Machine), "u32"); }
        }

        /// <summary>
        /// U33, firmware part 3 of 3 (2716, 2 KB at 0x4000).
        /// </summary>
        public static byte[] U33
        {
            get { return s_u33 ??= TestRoms.Bytes(typeof(TDV2215Machine), "u33"); }
        }

        /// <summary>
        /// U55, the attribute lookup PROM (82S131, 512 entries of 4 bits).
        /// </summary>
        public static byte[] U55
        {
            get { return s_u55 ??= TestRoms.Bytes(typeof(TDV2215Machine), "u55"); }
        }

        /// <summary>
        /// U63, the character generator (2732, 4 KB).
        /// </summary>
        public static byte[] U63
        {
            get { return s_u63 ??= TestRoms.Bytes(typeof(TDV2215Machine), "u63"); }
        }
    }
}
