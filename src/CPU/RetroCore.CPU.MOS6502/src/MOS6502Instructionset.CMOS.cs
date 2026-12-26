//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// WDC 65C02 specific additions — opcodes that replace NMOS illegals on the CMOS
    /// variant. Registered by <see cref="RegisterCMOSOverrides"/> from
    /// <see cref="initializeInstructions"/> when <c>CpuLevel == CMOS_65C02</c>.
    ///
    /// <para>Reference: http://www.6502.org/tutorials/65c02opcodes.html</para>
    ///
    /// <list type="bullet">
    ///   <item><description><c>STZ</c> — store zero to memory (4 encodings).</description></item>
    ///   <item><description><c>PHX / PHY / PLX / PLY</c> — push / pull X and Y.</description></item>
    ///   <item><description><c>TSB / TRB</c> — test-and-set / test-and-reset memory bits.</description></item>
    ///   <item><description><c>BRA</c> — unconditional branch.</description></item>
    ///   <item><description><c>BBR0..7 / BBS0..7</c> — branch-on-bit-reset / branch-on-bit-set (Rockwell / WDC).</description></item>
    ///   <item><description><c>RMB0..7 / SMB0..7</c> — reset / set memory bit (Rockwell / WDC).</description></item>
    ///   <item><description><c>WAI</c> — wait for interrupt.</description></item>
    ///   <item><description><c>STP</c> — stop the CPU (wait for reset).</description></item>
    ///   <item><description><c>INA / DEA</c> — INC / DEC the accumulator (CMOS aliases).</description></item>
    ///   <item><description>Zero-page-indirect variants of <c>ORA / AND / EOR / ADC / STA / LDA / CMP / SBC</c>.</description></item>
    ///   <item><description>Absolute-indirect-X <c>JMP</c> target (opcode <c>$7C</c>).</description></item>
    /// </list>
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>
        /// STZ — Store Zero. Writes <c>0</c> to the effective-address target. No flags
        /// affected.
        /// </summary>
        internal void STZ()
        {
            store(0);
        }

        /// <summary>
        /// BIT #immediate — 65C02-only. Sets <c>Z = (A AND #imm) == 0</c> and, unlike BIT with a
        /// memory operand, leaves N and V UNCHANGED (a documented 65C02 quirk). Without this the
        /// CMOS-only opcode <c>$89</c> ran as a NOP, leaving the Z flag stale across the KERNAL's
        /// <c>bit #$01</c> app-dispatch tests (e.g. the Commodore LCD boot fell to the recovery monitor).
        /// </summary>
        internal void BIT_IMM()
        {
            _regs.State.Z = (_regs.State.A & _regs.FetchedValue) == 0;
        }

        /// <summary>
        /// TSB — Test and Set Bits. <c>Z = (A AND M) == 0</c>, then <c>M = M OR A</c>.
        /// Pre-write-back preserved for IO-device compatibility.
        /// </summary>
        internal void TSB()
        {
            _regs.State.Z = (_regs.State.A & _regs.FetchedValue) == 0;
            byte result = (byte)(_regs.FetchedValue | _regs.State.A);
            store(_regs.FetchedValue);   // pre-write-back
            store(result);
        }

        /// <summary>
        /// TRB — Test and Reset Bits. <c>Z = (A AND M) == 0</c>, then <c>M = M AND NOT A</c>.
        /// </summary>
        internal void TRB()
        {
            _regs.State.Z = (_regs.State.A & _regs.FetchedValue) == 0;
            byte result = (byte)(_regs.FetchedValue & ~_regs.State.A);
            store(_regs.FetchedValue);
            store(result);
        }

        /// <summary>INA — Increment Accumulator. CMOS alias for <c>INC A</c>; the Accumulator mode resolves FetchedValue from A for us.</summary>
        internal void INA()
        {
            SetA(_regs.State.A + 1);
        }

        /// <summary>DEA — Decrement Accumulator. CMOS alias for <c>DEC A</c>.</summary>
        internal void DEA()
        {
            SetA(_regs.State.A - 1);
        }

        /// <summary>
        /// WAI — Wait for Interrupt. Halts the CPU in a low-power state until an IRQ
        /// or NMI fires; the interrupt wakes the CPU and is serviced immediately.
        /// </summary>
        internal void WAI()
        {
            _regs.State.stopMode |= StopMode.WAIT;
        }

        /// <summary>
        /// STP — Stop the Processor. Halts until hardware reset. Distinct from JAM —
        /// STP is a documented opcode on the 65C02.
        /// </summary>
        internal void STP()
        {
            _regs.State.stopMode |= StopMode.STOP;
        }

        // ── Bit-manipulation family (Rockwell / WDC extension) ─────────────────

        private void RMBx(int bit)
        {
            byte mask = (byte)~(1 << bit);
            store(_regs.FetchedValue);
            store((byte)(_regs.FetchedValue & mask));
        }

        private void SMBx(int bit)
        {
            byte mask = (byte)(1 << bit);
            store(_regs.FetchedValue);
            store((byte)(_regs.FetchedValue | mask));
        }

        internal void RMB0() => RMBx(0);
        internal void RMB1() => RMBx(1);
        internal void RMB2() => RMBx(2);
        internal void RMB3() => RMBx(3);
        internal void RMB4() => RMBx(4);
        internal void RMB5() => RMBx(5);
        internal void RMB6() => RMBx(6);
        internal void RMB7() => RMBx(7);

        internal void SMB0() => SMBx(0);
        internal void SMB1() => SMBx(1);
        internal void SMB2() => SMBx(2);
        internal void SMB3() => SMBx(3);
        internal void SMB4() => SMBx(4);
        internal void SMB5() => SMBx(5);
        internal void SMB6() => SMBx(6);
        internal void SMB7() => SMBx(7);

        /// <summary>
        /// BBRx / BBSx — Branch if memory Bit Reset / Set. Three-byte instruction:
        /// opcode + zero-page address + signed branch offset. The zero-page byte is
        /// read into FetchedValue by the pipeline; this routine reads the branch
        /// offset from the byte immediately after the zero-page address and branches
        /// when the tested bit matches.
        /// </summary>
        private void BBRx(int bit)
        {
            // The pipeline addressed the zero-page byte into FetchedValue. The branch
            // offset is the byte AFTER the zero-page operand — read it directly.
            byte offset = _bus.ReadMemory(_regs.State.PC);
            _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

            // Sign-extend for the branch helper.
            _regs.AddressRelative = (offset & 0x80) != 0 ? (ushort)(offset | 0xFF00) : offset;

            Branch((_regs.FetchedValue & (1 << bit)) == 0);
        }

        private void BBSx(int bit)
        {
            byte offset = _bus.ReadMemory(_regs.State.PC);
            _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

            _regs.AddressRelative = (offset & 0x80) != 0 ? (ushort)(offset | 0xFF00) : offset;

            Branch((_regs.FetchedValue & (1 << bit)) != 0);
        }

        internal void BBR0() => BBRx(0);
        internal void BBR1() => BBRx(1);
        internal void BBR2() => BBRx(2);
        internal void BBR3() => BBRx(3);
        internal void BBR4() => BBRx(4);
        internal void BBR5() => BBRx(5);
        internal void BBR6() => BBRx(6);
        internal void BBR7() => BBRx(7);

        internal void BBS0() => BBSx(0);
        internal void BBS1() => BBSx(1);
        internal void BBS2() => BBSx(2);
        internal void BBS3() => BBSx(3);
        internal void BBS4() => BBSx(4);
        internal void BBS5() => BBSx(5);
        internal void BBS6() => BBSx(6);
        internal void BBS7() => BBSx(7);

        /// <summary>
        /// Replace the NMOS illegal slots with the 65C02 defined opcodes. Called from
        /// <see cref="initializeInstructions"/> when <c>CpuLevel == CMOS_65C02</c>,
        /// BEFORE the generic <see cref="RemapIllegalsForCMOS"/> fallback so the
        /// specific CMOS overrides win.
        /// </summary>
        private void RegisterCMOSOverrides()
        {
            // --- STZ ---
            OpcodeTable[0x64] = new MOS6502Instruction(0x64, "STZ", AddressingMode.ZeroPage, STZ, 3, 3, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x74] = new MOS6502Instruction(0x74, "STZ", AddressingMode.ZeroPageX, STZ, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x9C] = new MOS6502Instruction(0x9C, "STZ", AddressingMode.Absolute, STZ, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x9E] = new MOS6502Instruction(0x9E, "STZ", AddressingMode.AbsoluteX, STZ, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- BIT additions (65C02): #imm sets ONLY Z; zp,X and abs,X set N/V/Z like NMOS BIT ---
            OpcodeTable[0x89] = new MOS6502Instruction(0x89, "BIT", AddressingMode.Immediate, BIT_IMM, 2, 2, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x34] = new MOS6502Instruction(0x34, "BIT", AddressingMode.ZeroPageX, BIT, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x3C] = new MOS6502Instruction(0x3C, "BIT", AddressingMode.AbsoluteX, BIT, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- TSB / TRB ---
            OpcodeTable[0x04] = new MOS6502Instruction(0x04, "TSB", AddressingMode.ZeroPage, TSB, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x0C] = new MOS6502Instruction(0x0C, "TSB", AddressingMode.Absolute, TSB, 6, 6, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x14] = new MOS6502Instruction(0x14, "TRB", AddressingMode.ZeroPage, TRB, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x1C] = new MOS6502Instruction(0x1C, "TRB", AddressingMode.Absolute, TRB, 6, 6, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- Stack PHX / PHY / PLX / PLY ---
            OpcodeTable[0xDA] = new MOS6502Instruction(0xDA, "PHX", AddressingMode.Implicit, PHX, 3, 3, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x5A] = new MOS6502Instruction(0x5A, "PHY", AddressingMode.Implicit, PHY, 3, 3, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xFA] = new MOS6502Instruction(0xFA, "PLX", AddressingMode.Implicit, PLX, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x7A] = new MOS6502Instruction(0x7A, "PLY", AddressingMode.Implicit, PLY, 4, 4, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- INA / DEA ---
            OpcodeTable[0x1A] = new MOS6502Instruction(0x1A, "INA", AddressingMode.Accumulator, INA, 2, 2, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x3A] = new MOS6502Instruction(0x3A, "DEA", AddressingMode.Accumulator, DEA, 2, 2, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- BRA ---
            OpcodeTable[0x80] = new MOS6502Instruction(0x80, "BRA", AddressingMode.Relative, BRA, 2, 2, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- Zero-page-indirect variants of ORA / AND / EOR / ADC / STA / LDA / CMP / SBC ---
            OpcodeTable[0x12] = new MOS6502Instruction(0x12, "ORA", AddressingMode.ZeroPageIndirect, ORA, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x32] = new MOS6502Instruction(0x32, "AND", AddressingMode.ZeroPageIndirect, AND, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x52] = new MOS6502Instruction(0x52, "EOR", AddressingMode.ZeroPageIndirect, EOR, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x72] = new MOS6502Instruction(0x72, "ADC", AddressingMode.ZeroPageIndirect, ADC, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x92] = new MOS6502Instruction(0x92, "STA", AddressingMode.ZeroPageIndirect, STA, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xB2] = new MOS6502Instruction(0xB2, "LDA", AddressingMode.ZeroPageIndirect, LDA, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xD2] = new MOS6502Instruction(0xD2, "CMP", AddressingMode.ZeroPageIndirect, CMP, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xF2] = new MOS6502Instruction(0xF2, "SBC", AddressingMode.ZeroPageIndirect, SBC, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- JMP ($nnnn,X) ---
            OpcodeTable[0x7C] = new MOS6502Instruction(0x7C, "JMP", AddressingMode.AbsoluteIndirectX, JMP, 6, 6, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- WAI / STP ---
            OpcodeTable[0xCB] = new MOS6502Instruction(0xCB, "WAI", AddressingMode.Implicit, WAI, 3, 3, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xDB] = new MOS6502Instruction(0xDB, "STP", AddressingMode.Implicit, STP, 3, 3, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- RMB0..7 ($07, $17, $27, $37, $47, $57, $67, $77) ---
            OpcodeTable[0x07] = new MOS6502Instruction(0x07, "RMB0", AddressingMode.ZeroPage, RMB0, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x17] = new MOS6502Instruction(0x17, "RMB1", AddressingMode.ZeroPage, RMB1, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x27] = new MOS6502Instruction(0x27, "RMB2", AddressingMode.ZeroPage, RMB2, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x37] = new MOS6502Instruction(0x37, "RMB3", AddressingMode.ZeroPage, RMB3, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x47] = new MOS6502Instruction(0x47, "RMB4", AddressingMode.ZeroPage, RMB4, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x57] = new MOS6502Instruction(0x57, "RMB5", AddressingMode.ZeroPage, RMB5, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x67] = new MOS6502Instruction(0x67, "RMB6", AddressingMode.ZeroPage, RMB6, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x77] = new MOS6502Instruction(0x77, "RMB7", AddressingMode.ZeroPage, RMB7, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- SMB0..7 ($87, $97, $A7, $B7, $C7, $D7, $E7, $F7) ---
            OpcodeTable[0x87] = new MOS6502Instruction(0x87, "SMB0", AddressingMode.ZeroPage, SMB0, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x97] = new MOS6502Instruction(0x97, "SMB1", AddressingMode.ZeroPage, SMB1, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xA7] = new MOS6502Instruction(0xA7, "SMB2", AddressingMode.ZeroPage, SMB2, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xB7] = new MOS6502Instruction(0xB7, "SMB3", AddressingMode.ZeroPage, SMB3, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xC7] = new MOS6502Instruction(0xC7, "SMB4", AddressingMode.ZeroPage, SMB4, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xD7] = new MOS6502Instruction(0xD7, "SMB5", AddressingMode.ZeroPage, SMB5, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xE7] = new MOS6502Instruction(0xE7, "SMB6", AddressingMode.ZeroPage, SMB6, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xF7] = new MOS6502Instruction(0xF7, "SMB7", AddressingMode.ZeroPage, SMB7, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- BBR0..7 ($0F, $1F, $2F, $3F, $4F, $5F, $6F, $7F) ---
            OpcodeTable[0x0F] = new MOS6502Instruction(0x0F, "BBR0", AddressingMode.ZeroPage, BBR0, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x1F] = new MOS6502Instruction(0x1F, "BBR1", AddressingMode.ZeroPage, BBR1, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x2F] = new MOS6502Instruction(0x2F, "BBR2", AddressingMode.ZeroPage, BBR2, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x3F] = new MOS6502Instruction(0x3F, "BBR3", AddressingMode.ZeroPage, BBR3, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x4F] = new MOS6502Instruction(0x4F, "BBR4", AddressingMode.ZeroPage, BBR4, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x5F] = new MOS6502Instruction(0x5F, "BBR5", AddressingMode.ZeroPage, BBR5, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x6F] = new MOS6502Instruction(0x6F, "BBR6", AddressingMode.ZeroPage, BBR6, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x7F] = new MOS6502Instruction(0x7F, "BBR7", AddressingMode.ZeroPage, BBR7, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- BBS0..7 ($8F, $9F, $AF, $BF, $CF, $DF, $EF, $FF) ---
            OpcodeTable[0x8F] = new MOS6502Instruction(0x8F, "BBS0", AddressingMode.ZeroPage, BBS0, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0x9F] = new MOS6502Instruction(0x9F, "BBS1", AddressingMode.ZeroPage, BBS1, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xAF] = new MOS6502Instruction(0xAF, "BBS2", AddressingMode.ZeroPage, BBS2, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xBF] = new MOS6502Instruction(0xBF, "BBS3", AddressingMode.ZeroPage, BBS3, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xCF] = new MOS6502Instruction(0xCF, "BBS4", AddressingMode.ZeroPage, BBS4, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xDF] = new MOS6502Instruction(0xDF, "BBS5", AddressingMode.ZeroPage, BBS5, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xEF] = new MOS6502Instruction(0xEF, "BBS6", AddressingMode.ZeroPage, BBS6, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            OpcodeTable[0xFF] = new MOS6502Instruction(0xFF, "BBS7", AddressingMode.ZeroPage, BBS7, 5, 5, minimumCpuLevel: CpuLevel6502.CMOS_65C02);

            // --- Undefined-opcode NOPs (65C02) ---
            // Every remaining undefined slot is a NOP on the 65C02, but with sizes/cycles that DIFFER
            // from the NMOS "illegal" instructions occupying those slots — so PC would advance by the
            // wrong amount if we merely re-pointed Execute to NOP (RemapIllegalsForCMOS keeps the NMOS
            // addressing mode). The $x3 and $xB columns are 1-byte / 1-cycle; $02/$22/$42/$62 are
            // 2-byte / 2-cycle. ($44, $54/$D4/$F4, $5C, $DC/$FC and $x2 slots $82/$C2/$E2 already carry
            // the correct NOP size in the base table.) Verified against the full SingleStepTests/wdc65c02
            // corpus (these were the only state-diverging opcodes once the defined ones passed).
            byte[] oneByteNops =
            {
                0x03, 0x13, 0x23, 0x33, 0x43, 0x53, 0x63, 0x73, 0x83, 0x93, 0xA3, 0xB3, 0xC3, 0xD3, 0xE3, 0xF3,
                0x0B, 0x1B, 0x2B, 0x3B, 0x4B, 0x5B, 0x6B, 0x7B, 0x8B, 0x9B, 0xAB, 0xBB, 0xEB, 0xFB,
            };
            for (int i = 0; i < oneByteNops.Length; i++)
            {
                OpcodeTable[oneByteNops[i]] = new MOS6502Instruction(oneByteNops[i], "NOP", AddressingMode.Implicit, NOP, 1, 1, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            }

            byte[] twoByteNops = { 0x02, 0x22, 0x42, 0x62 };
            for (int i = 0; i < twoByteNops.Length; i++)
            {
                OpcodeTable[twoByteNops[i]] = new MOS6502Instruction(twoByteNops[i], "NOP", AddressingMode.Immediate, NOP, 2, 2, minimumCpuLevel: CpuLevel6502.CMOS_65C02);
            }
        }
    }
}
