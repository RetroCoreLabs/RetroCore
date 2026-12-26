//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Every addressing mode supported by the 6502 / 65C02. One enum value per unique
    /// operand-resolution strategy — the fetch pipeline in <c>CpuMOS6502.Fetch.cs</c>
    /// branches on this value to read the right number of bytes after the opcode and
    /// compute the effective address. Execution handlers read the resolved value / EA
    /// from the fetched-instruction record and never inspect the mode directly; this
    /// keeps the hot path allocation-free and branch-predictable.
    ///
    /// <para><b>Mnemonic shortcuts</b> used throughout the 6502 literature:
    /// <c>#$nn</c> immediate, <c>$nn</c> zero-page, <c>$nn,X</c> zero-page indexed,
    /// <c>$nnnn</c> absolute, <c>($nn,X)</c> indexed indirect, <c>($nn),Y</c> indirect
    /// indexed, <c>($nnnn)</c> absolute indirect.</para>
    ///
    /// <para><b>CMOS 65C02 additions</b>: <see cref="ZeroPageIndirect"/> (<c>($nn)</c>)
    /// and <see cref="AbsoluteIndirectX"/> (<c>($nnnn,X)</c>) — both unique to the CMOS
    /// variant. All other modes are shared between NMOS and CMOS.</para>
    /// </summary>
    public enum AddressingMode : byte
    {
        /// <summary>
        /// Implicit — no operand encoded in the instruction stream. <c>CLC / SEC / CLI /
        /// SEI / CLV / CLD / SED / NOP / BRK / RTI / RTS / TXA / TYA / TAY / TAX / INY /
        /// INX / DEY / DEX / TXS / TSX / PHA / PLA / PHP / PLP</c>.
        /// </summary>
        Implicit = 0,

        /// <summary>
        /// Accumulator — operand is the accumulator itself; no memory access.
        /// <c>ASL A / LSR A / ROL A / ROR A</c>.
        /// </summary>
        Accumulator,

        /// <summary>
        /// Immediate — 1 byte of constant data follows the opcode. Disassembles as
        /// <c>#$nn</c>.
        /// </summary>
        Immediate,

        /// <summary>
        /// Zero page — 1-byte address follows the opcode; high byte implied zero.
        /// Disassembles as <c>$nn</c>.
        /// </summary>
        ZeroPage,

        /// <summary>
        /// Zero page, X-indexed — <c>$nn,X</c>. Effective address is
        /// (operand + X) AND 0xFF; the wrap is mandatory (no carry to page 1).
        /// </summary>
        ZeroPageX,

        /// <summary>
        /// Zero page, Y-indexed — <c>$nn,Y</c>. Only used by <c>LDX</c> and <c>STX</c>.
        /// Effective address is (operand + Y) AND 0xFF.
        /// </summary>
        ZeroPageY,

        /// <summary>
        /// Absolute — 2-byte address follows the opcode (little-endian). Disassembles
        /// as <c>$nnnn</c>.
        /// </summary>
        Absolute,

        /// <summary>
        /// Absolute, X-indexed — <c>$nnnn,X</c>. Read instructions pay +1 cycle when the
        /// indexed address crosses a page boundary.
        /// </summary>
        AbsoluteX,

        /// <summary>
        /// Absolute, Y-indexed — <c>$nnnn,Y</c>. Same page-crossing cost as AbsoluteX.
        /// </summary>
        AbsoluteY,

        /// <summary>
        /// Relative — 1-byte signed displacement follows the opcode. Used only by the
        /// conditional branches (<c>BCC / BCS / BNE / BEQ / BPL / BMI / BVC / BVS</c>).
        /// Taken branches pay +1 cycle; page-crossing taken branches pay +2.
        /// </summary>
        Relative,

        /// <summary>
        /// Indirect — 2-byte pointer follows the opcode. Only used by <c>JMP ($nnnn)</c>.
        /// On NMOS this has the famous page-wrap bug (<c>$xxFF / $xx00</c>); the CMOS
        /// 65C02 fixes the bug at the cost of one extra cycle.
        /// </summary>
        Indirect,

        /// <summary>
        /// Indexed indirect — <c>($nn,X)</c>. The zero-page pointer is <c>operand + X</c>
        /// (wrapped in zero page); the 16-bit address is read from that pointer.
        /// </summary>
        IndirectX,

        /// <summary>
        /// Indirect indexed — <c>($nn),Y</c>. The 16-bit base is read from zero-page
        /// pointer <c>operand</c>, then Y is added. Read variants pay +1 cycle on
        /// page cross.
        /// </summary>
        IndirectY,

        /// <summary>
        /// Zero-page indirect — <c>($nn)</c>. <b>CMOS 65C02 only</b>. The zero-page
        /// pointer holds a 16-bit address; no index register is added.
        /// </summary>
        ZeroPageIndirect,

        /// <summary>
        /// Absolute indexed indirect — <c>($nnnn,X)</c>. <b>CMOS 65C02 only</b>. Used
        /// by <c>JMP ($nnnn,X)</c>. The 16-bit pointer at <c>operand + X</c> holds the
        /// target.
        /// </summary>
        AbsoluteIndirectX,
    }
}
