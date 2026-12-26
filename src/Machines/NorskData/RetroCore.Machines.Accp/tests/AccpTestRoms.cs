//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The ACCP EPROM image the tests read directly: the file <c>octo.bin</c> in the machine's ROMs
    /// folder, found through the ROM lookup. The package holds no firmware bytes, so a test that
    /// needs the image fails with the standard text (which file, which folders were searched) when
    /// it is not installed.
    /// </summary>
    /// <remarks>
    /// The image is read from disk once and kept. A test that changes the bytes must copy them
    /// first.
    /// </remarks>
    internal static class AccpTestRoms
    {
        private static byte[]? s_octo;

        /// <summary>
        /// The ACCP EPROM image, 131072 bytes.
        /// </summary>
        public static byte[] Octo
        {
            get { return s_octo ??= TestRoms.Bytes(typeof(AccpMachine), AccpMachine.RomSlot); }
        }
    }
}
