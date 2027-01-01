//
// SPDX-License-Identifier: MIT AND BSD-2-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The register map comes from NetBSD, sys/arch/sparc/dev/sxreg.h:
//   https://github.com/NetBSD/src/blob/trunk/sys/arch/sparc/dev/sxreg.h
//   Copyright (c) 2013 The NetBSD Foundation, Inc., BSD-2-Clause licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;

namespace RetroCore.Chips.Sun
{
    /*
        SX, the pixel processor in the SPARCstation 20's memory controller (OpenBoot "SUNW,sx";
        the real SS20 prtconf in the kernel.org prtconfs tree has it at PA 0xF_80000000 and
        0xF_80001000, 0x500 bytes each).

        No Sun document for it has been found. The register map comes from NetBSD
        sys/arch/sparc/dev/sxreg.h, written from the SX manual and from SunOS's sxreg.h (its
        comments say so): control/status 0x0, error 0x4, page bound lower 0x8 and upper 0xC,
        plane mask 0x10, ROP control 0x14, IQ overflow counter 0x18, diagnostics 0x1C,
        instructions 0x20, ID 0x28, R0 init 0x2C, soft reset 0x30, sync 0x34, the 128 registers
        written directly at 0x100 and through the queue at 0x300; "registers are repeated at
        0x1000 with certain parts read only". The diagnostics register reads 0x4804 after a reset
        (SX_DIAG_INIT, "Setting of the diag reg upon reset").

        Built: a write to the soft reset register, which resets the processor (the diagnostics
        register then holds 0x4804). What the other registers hold after a reset is not given,
        and what the processor does is not built (it runs instructions on memory), so every
        other access throws.
    */

    /// <summary>
    /// The register window of the SX pixel processor of the SPARCstation 20. Only the soft reset
    /// is built; see the file comment.
    /// </summary>
    public sealed class SunSx
    {
        /// <summary>
        /// The size of the register window in bytes: the two copies, at 0x0 and 0x1000.
        /// </summary>
        public const uint WindowSize = 0x2000;

        // Byte offsets (NetBSD sxreg.h).
        private const uint OffSoftReset = 0x30;

        // NetBSD sxreg.h SX_DIAG_INIT: the diagnostics register after a reset.
        private const uint DiagnosticsAfterReset = 0x4804;

        private uint _diagnostics;
        private bool _hasBeenReset;

        /// <summary>
        /// True once software has reset the processor through the soft reset register.
        /// </summary>
        public bool HasBeenReset => _hasBeenReset;

        /// <summary>
        /// The diagnostics register.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// No reset has happened, so its value is not known.
        /// </exception>
        public uint Diagnostics => _hasBeenReset
            ? _diagnostics
            : throw new InvalidOperationException("SX: the diagnostics register is not known before a soft reset.");

        /// <summary>
        /// Puts the processor in its power-on state: nothing is known about its registers.
        /// </summary>
        public void PowerOn()
        {
            _hasBeenReset = false;
            _diagnostics = 0;
        }

        /// <summary>
        /// Reads the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <returns>
        /// Never returns: no register read is built.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Always.
        /// </exception>
        public uint ReadRegister(uint offset)
        {
            throw NotBuilt(offset, "read");
        }

        /// <summary>
        /// Writes the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <param name="value">
        /// The word written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Any register but the soft reset register.
        /// </exception>
        public void WriteRegister(uint offset, uint value)
        {
            if (offset == OffSoftReset)
            {
                _diagnostics = DiagnosticsAfterReset;
                _hasBeenReset = true;
                return;
            }
            throw NotBuilt(offset, "write");
        }

        private static NotSupportedException NotBuilt(uint offset, string what)
        {
            return new NotSupportedException(
                $"SX: a {what} of PA 0xF_{0x8000_0000u + offset:X8} (offset 0x{offset:X4}); only the soft reset register (0x30) is built.");
        }
    }
}
