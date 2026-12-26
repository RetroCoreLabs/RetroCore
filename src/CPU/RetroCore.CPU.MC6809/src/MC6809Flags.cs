//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// MC6809 Condition Code Register (CC) bit layout. Bit positions match the
    /// silicon so the CC register is simply this enum cast to a byte.
    /// </summary>
    /// <remarks>
    /// <para>Reference: Motorola MC6809 Programming Manual, section 1.5.1.</para>
    /// <list type="bullet">
    ///   <item><description><see cref="C"/> — carry from bit 7 (8-bit) or bit 15 (16-bit).</description></item>
    ///   <item><description><see cref="V"/> — signed overflow.</description></item>
    ///   <item><description><see cref="Z"/> — zero result.</description></item>
    ///   <item><description><see cref="N"/> — negative (MSB of result).</description></item>
    ///   <item><description><see cref="I"/> — IRQ mask (1 = disabled).</description></item>
    ///   <item><description><see cref="H"/> — half-carry (bit 3 → bit 4) used by <c>DAA</c>.</description></item>
    ///   <item><description><see cref="F"/> — FIRQ mask (1 = disabled).</description></item>
    ///   <item><description><see cref="E"/> — entire flag (1 = full state was saved on the last interrupt).</description></item>
    /// </list>
    /// </remarks>
    [Flags]
    public enum CCFlags : byte
    {
        /// <summary>No flag set.</summary>
        None = 0,

        /// <summary>Carry flag (bit 0). Set on carry / borrow out of bit 7 (8-bit) or bit 15 (16-bit) arithmetic.</summary>
        C = 1 << 0,

        /// <summary>Overflow flag (bit 1). Set on signed-arithmetic overflow.</summary>
        V = 1 << 1,

        /// <summary>Zero flag (bit 2). Set when the ALU result is zero.</summary>
        Z = 1 << 2,

        /// <summary>Negative flag (bit 3). Mirrors the MSB of the result (bit 7 on byte ops, bit 15 on word ops).</summary>
        N = 1 << 3,

        /// <summary>IRQ mask (bit 4). When set, maskable interrupts are disabled.</summary>
        I = 1 << 4,

        /// <summary>Half-carry flag (bit 5). Set on carry between bits 3 and 4 of an 8-bit operation. Used by <c>DAA</c>.</summary>
        H = 1 << 5,

        /// <summary>FIRQ mask (bit 6). When set, fast interrupts are disabled.</summary>
        F = 1 << 6,

        /// <summary>Entire flag (bit 7). Set to 1 when a full register set was pushed by an interrupt (IRQ / NMI / SWI / SWI2 / SWI3), 0 when only PC + CC were pushed (FIRQ).</summary>
        E = 1 << 7,
    }

    /// <summary>
    /// Which MC6809 opcode table an instruction lives in — selected by the
    /// optional prefix byte in front of the opcode. Non-prefixed instructions
    /// use the root table; a <c>0x10</c> prefix selects the extended table
    /// (long branches, <c>CMPY</c>, <c>LDY</c>, <c>STY</c>, <c>LDS</c>,
    /// <c>STS</c>, <c>SWI2</c>); a <c>0x11</c> prefix selects the alternate
    /// extended table (<c>CMPU</c>, <c>CMPS</c>, <c>SWI3</c>).
    /// </summary>
    public enum MC6809Prefix : byte
    {
        /// <summary>Main table — unprefixed opcodes.</summary>
        None = 0x00,

        /// <summary>0x10-prefix table — long branches, 16-bit compares for Y, Y/S loads+stores, SWI2.</summary>
        P10 = 0x10,

        /// <summary>0x11-prefix table — CMPU, CMPS, SWI3.</summary>
        P11 = 0x11,
    }

    /// <summary>
    /// Addressing modes available to an MC6809 instruction. Legacy spelling
    /// (<c>AdressingMode</c>) kept in the comments for anyone grepping the
    /// original source.
    /// </summary>
    /// <remarks>
    /// <para>Reference: Motorola MC6809 Programming Manual, section 2.2.</para>
    /// </remarks>
    public enum MC6809AddressingMode : byte
    {
        /// <summary>Inherent — all operand information lives in the opcode itself (e.g., <c>NOP</c>, <c>ABX</c>, <c>TFR</c>).</summary>
        Inherent,

        /// <summary>Immediate 8-bit — one byte of constant data follows the opcode.</summary>
        Immediate,

        /// <summary>Immediate 16-bit — two bytes of constant data follow the opcode (big-endian).</summary>
        ImmediateW,

        /// <summary>Extended 8-bit operation — two bytes form the full 16-bit effective address.</summary>
        Extended,

        /// <summary>Extended 16-bit operation — same as <see cref="Extended"/> but the operand is a word.</summary>
        ExtendedW,

        /// <summary>Direct — effective address is <c>DP:offset</c> (DP supplies the high byte).</summary>
        Direct,

        /// <summary>Indexed 8-bit — post-byte selects the sub-mode (5-bit / 8-bit / 16-bit offset, auto-inc/dec, accumulator-offset, PC-relative, indirect).</summary>
        Indexed,

        /// <summary>Indexed 16-bit — same post-byte decoding as <see cref="Indexed"/> but the operand is a word.</summary>
        IndexedW,

        /// <summary>Short PC-relative — signed 8-bit displacement (e.g., <c>BRA</c>, <c>BEQ</c>).</summary>
        Relative,

        /// <summary>Long PC-relative — signed 16-bit displacement (e.g., <c>LBRA</c>, <c>LBEQ</c>).</summary>
        RelativeW,
    }
}
