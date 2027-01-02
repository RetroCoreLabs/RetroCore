//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80 status flags. The bit layout matches the silicon: the F register is this enum cast to a byte.
    /// </summary>
    /// <remarks>
    /// <see cref="X"/> and <see cref="U"/> are the undocumented bits 3 and 5 that carry copies of the result's bits 3
    /// and 5 after most arithmetic and logic operations. Real Z80 programs do not test them, but many test suites
    /// (including the famous "zexall") do, so the emulator has to set them correctly.
    /// </remarks>
    [Flags]
    public enum Z80Flags : byte
    {
        /// <summary>
        /// No flag set.
        /// </summary>
        None = 0,

        /// <summary>
        /// Carry flag. Set on carry / borrow out of bit 7 (8-bit) or bit 15 (16-bit add).
        /// </summary>
        C = 1 << 0,

        /// <summary>
        /// Add / Subtract flag. Used by DAA — set for SUB-family instructions, cleared for ADD-family.
        /// </summary>
        N = 1 << 1,

        /// <summary>
        /// Parity / Overflow flag. Set when the result has even parity (logical ops) or when signed overflow occurs
        /// (arithmetic).
        /// </summary>
        P = 1 << 2,

        /// <summary>
        /// Undocumented bit 3 of the result — copy of bit 3 of the last ALU result. Not a real semantic flag, but test
        /// suites require it.
        /// </summary>
        X = 1 << 3,

        /// <summary>
        /// Half-carry flag.
        /// </summary>
        /// <remarks>
        /// Set on carry / borrow between bits 3 and 4 of an 8-bit operation. Required by DAA.
        /// </remarks>
        H = 1 << 4,

        /// <summary>
        /// Undocumented bit 5 of the result — copy of bit 5 of the last ALU result. Not a real semantic flag, but test
        /// suites require it.
        /// </summary>
        U = 1 << 5,

        /// <summary>
        /// Zero flag. Set when the result of an ALU operation is zero.
        /// </summary>
        Z = 1 << 6,

        /// <summary>
        /// Sign flag. Mirrors bit 7 of the result — set for negative two's-complement values.
        /// </summary>
        S = 1 << 7,
    }
}
