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
    /// Z80 status flags. Bit layout matches silicon — the F register is this
    /// enum cast to a byte. <see cref="X"/> and <see cref="U"/> are the
    /// undocumented bits 3 and 5 that carry copies of the result's bits 3 and
    /// 5 after most arithmetic / logic operations; real Z80 programs don't
    /// test them but many test suites (including the famous "zexall") do, so
    /// the emulator has to set them correctly.
    /// </summary>
    [Flags]
    public enum Z80Flags : byte
    {
        /// <summary>No flag set.</summary>
        None = 0,

        /// <summary>Carry flag. Set on carry / borrow out of bit 7 (8-bit) or bit 15 (16-bit add).</summary>
        C = 1 << 0,

        /// <summary>Add / Subtract flag. Used by DAA — set for SUB-family instructions, cleared for ADD-family.</summary>
        N = 1 << 1,

        /// <summary>Parity / Overflow flag. Set when the result has even parity (logical ops) or when signed overflow occurs (arithmetic).</summary>
        P = 1 << 2,

        /// <summary>Undocumented bit 3 of the result — copy of bit 3 of the last ALU result. Not a real semantic flag, but test suites require it.</summary>
        X = 1 << 3,

        /// <summary>Half-carry flag. Set on carry / borrow between bits 3 and 4 of an 8-bit operation. Required by DAA.</summary>
        H = 1 << 4,

        /// <summary>Undocumented bit 5 of the result — copy of bit 5 of the last ALU result. Not a real semantic flag, but test suites require it.</summary>
        U = 1 << 5,

        /// <summary>Zero flag. Set when the result of an ALU operation is zero.</summary>
        Z = 1 << 6,

        /// <summary>Sign flag. Mirrors bit 7 of the result — set for negative two's-complement values.</summary>
        S = 1 << 7,
    }

    /// <summary>
    /// Z80 interrupt mode — selected by <c>IM 0</c> / <c>IM 1</c> / <c>IM 2</c>
    /// instructions. Determines how the CPU responds to a maskable interrupt:
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description><see cref="Mode0"/> — external device places an opcode on the data bus; CPU executes it (usually an <c>RST n</c>).</description></item>
    ///   <item><description><see cref="Mode1"/> — fixed restart at <c>0x0038</c>, regardless of the data bus.</description></item>
    ///   <item><description><see cref="Mode2"/> — vectored: I register supplies the high byte, data bus the low byte; together they point into a jump table in memory.</description></item>
    /// </list>
    /// </remarks>
    public enum InterruptMode : byte
    {
        /// <summary>Mode 0 — execute the opcode the external device places on the data bus (typically RST n).</summary>
        Mode0 = 0,

        /// <summary>Mode 1 — always restart at 0x0038.</summary>
        Mode1 = 1,

        /// <summary>Mode 2 — indirect through I register + data-bus byte; reads a 16-bit vector from memory.</summary>
        Mode2 = 2,
    }
}
