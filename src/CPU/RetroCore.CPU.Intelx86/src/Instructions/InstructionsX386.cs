//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Common;
using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// Instructions the 80386 added, most of them behind the <c>0x0F</c> two-byte escape: Jcc
    /// near, SETcc, MOVZX, MOVSX, BT / BTS / BTR / BTC, BSF, BSR, SHLD, SHRD, two-operand IMUL,
    /// PUSH and POP of FS and GS, LSS, LFS, LGS and MOV to and from the control and debug
    /// registers. The file also holds ICEBP (<c>0xF1</c>), the two LOADALL forms and the
    /// 80486's MOV to and from the test registers.
    /// </summary>
    /// <remarks>
    /// <para><b>Opcode coverage</b></para>
    /// <list type="bullet">
    ///   <item><description><c>0x0F 0x80..0x8F</c> — Jcc near rel16/rel32: 16-variant conditional jump with a 16-bit (or 32-bit under <c>0x66</c> override) PC-relative displacement. Same 4-bit condition selector as the 8086 <c>0x70..0x7F</c> Jcc-short family.</description></item>
    ///   <item><description><c>0x0F 0x90..0x9F</c> — SETcc r/m8: 16-variant "set byte on condition". Writes 1 to the destination byte when the condition is true, 0 otherwise. ModR/M reg field is ignored (must be 0 on canonical encoding).</description></item>
    ///   <item><description><c>0x0F 0xB6</c> — MOVZX r16/r32, r/m8: zero-extend byte source to 16-bit (default) or 32-bit (under <c>0x66</c> override) destination.</description></item>
    ///   <item><description><c>0x0F 0xB7</c> — MOVZX r32, r/m16: zero-extend word source to 32-bit destination. Only meaningful when <see cref="CpuState8086.OperandSize"/> == 4.</description></item>
    ///   <item><description><c>0x0F 0xBE</c> — MOVSX r16/r32, r/m8: same shape as <c>0xB6</c> but sign-extend.</description></item>
    ///   <item><description><c>0x0F 0xBF</c> — MOVSX r32, r/m16: same shape as <c>0xB7</c> but sign-extend.</description></item>
    /// </list>
    /// <para><b>CpuLevel filter</b></para>
    /// <para>
    /// <c>DispatchTable</c> wires the handlers of this file when the level is at least
    /// <see cref="CpuLevel.Intel80386"/>, except LOADALL286 (<c>0x0F 0x05</c>), wired only on
    /// <see cref="CpuLevel.Intel80286"/>, and the two test-register moves (<c>0x0F 0x24</c> and
    /// <c>0x0F 0x26</c>), wired from <see cref="CpuLevel.Intel80486"/> on. Below those levels the
    /// slots stay at <see cref="DispatchTable.OpInvalid"/>. On the 8086 and 80186 the primary
    /// <c>0x0F</c> slot is itself <see cref="DispatchTable.OpInvalid"/>, so the second byte
    /// never reaches the Secondary table. The 80286 has Group 6 (<c>0x00</c>), Group 7
    /// (<c>0x01</c>), LAR (<c>0x02</c>), LSL (<c>0x03</c>), LOADALL286 (<c>0x05</c>) and CLTS
    /// (<c>0x06</c>) in its Secondary table.
    /// </para>
    /// <para>
    /// <b>Condition-code dispatch.</b> Jcc-near and SETcc both index the
    /// same 16-entry condition table (<see cref="EvaluateJccCondition"/>)
    /// off the low 4 bits of <see cref="CpuState8086.CurrentOpcode"/>. The
    /// <c>0x0F</c> escape promotes the second opcode byte INTO
    /// <c>CurrentOpcode</c> (see <see cref="DispatchTable.OpTwoByteEscape"/>),
    /// so (CurrentOpcode AND 0x0F) yields the same condition
    /// selector that the Jcc-short handler at <c>0x70..0x7F</c> consumes.
    /// One condition table; three call sites (Jcc-short, Jcc-near, SETcc).
    /// </para>
    /// <para>
    /// <b>0x66 operand-size override.</b> MOVZX/MOVSX use
    /// <see cref="CpuState8086.OperandSize"/> (2 or 4) to pick a 16-bit or
    /// 32-bit destination at runtime. Jcc-near reads a 16-bit signed
    /// displacement when <c>OperandSize == 2</c> (default on 80386 in
    /// real mode) and a 32-bit signed displacement when <c>OperandSize == 4</c>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x0F 0x80..0x8F — Jcc near rel16/rel32 ────────────────────

        /// <summary>
        /// <c>0x0F 0x80..0x8F</c> — conditional jump near. Reads a 16-bit
        /// (or 32-bit under <c>0x66</c> override) signed displacement and
        /// branches if the 4-bit condition in the low nibble of the second
        /// opcode byte is satisfied. Single handler shared by all 16
        /// condition codes; the condition selector lives in
        /// state.CurrentOpcode AND 0x0F after the 0x0F escape.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 5637; printed as 7+m,3 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Taken = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 29651; App E 486prm.txt line 35437 (page E-7, PDF p.819); printed as 3,1 (taken, not taken)")]
        internal static void OpJcc_0F80_Rel(ref CpuState8086 cpu)
        {
            int rel;
            if (cpu.OperandSize == 4)
            {
                rel = (int)MemoryAccess.FetchDword(ref cpu);
            }
            else
            {
                rel = (short)MemoryAccess.FetchWord(ref cpu);  // sign-extend rel16 to int
            }
            bool take = EvaluateJccCondition(in cpu, (byte)(cpu.CurrentOpcode & 0x0F));
            if (take)
            {
                cpu.BranchTaken = 1;
                // 16-bit IP wraps modulo 64 KB; 32-bit EIP wraps modulo 2^32.
                // BranchRelative picks the modulus from OperandSize (Intel SDM
                // Vol 2A "Jcc": op16 clears the upper half of EIP).
                BranchRelative(ref cpu, rel);
            }
        }

        // ── 0x0F 0x90..0x9F — SETcc r/m8 ───────────────────────────────

        /// <summary>
        /// <c>0x0F 0x90..0x9F</c> — set byte on condition. Reads the ModR/M
        /// byte, evaluates the 4-bit condition encoded in the second opcode
        /// byte, and writes <c>0x01</c> to the destination byte when the
        /// condition is true and <c>0x00</c> otherwise. The ModR/M.reg field
        /// is ignored on canonical encodings (the Intel manual says it must
        /// be 0; some assemblers emit non-zero reg fields and silicon
        /// accepts them — we follow that lenient behaviour).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 8920")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35437 (page E-7, PDF p.819); ch26 486prm.txt line 33180 prints 4/3")]
        internal static void OpSetcc_0F90_Rm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            bool set = EvaluateJccCondition(in cpu, (byte)(cpu.CurrentOpcode & 0x0F));
            Operand.WriteRm8(ref cpu, in m, (byte)(set ? 1 : 0));
        }

        // ── 0x0F 0xB6 / 0xB7 — MOVZX ───────────────────────────────────

        /// <summary>
        /// <c>0x0F 0xB6</c> — MOVZX r16/r32, r/m8. Zero-extend the source
        /// byte into a 16-bit destination (default operand size on 80386 in
        /// real mode) or a 32-bit destination (with <c>0x66</c> override).
        /// No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7168")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31279; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMovzx_0FB6_RRm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte src = Operand.ReadRm8(ref cpu, in m);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, src);    // implicit zero-extend uint widening
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, src);
            }
        }

        /// <summary>
        /// <c>0x0F 0xB7</c> — MOVZX r16/r32, r/m16. With a 32-bit operand size
        /// the 16-bit source is zero-extended into a 32-bit destination; with a
        /// 16-bit operand size it is a plain 16-bit register move (the upper
        /// half of the 32-bit register is left UNCHANGED — a 16-bit operation
        /// never touches it). No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7170")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31281; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMovzx_0FB7_R32Rm16(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, src);   // implicit zero-extend uint widening
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, src);   // 16-bit move; upper half of E-reg preserved
            }
        }

        // ── 0x0F 0xBE / 0xBF — MOVSX ───────────────────────────────────

        /// <summary>
        /// <c>0x0F 0xBE</c> — MOVSX r16/r32, r/m8. Sign-extend the source
        /// byte into a 16-bit or 32-bit destination. No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7127")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31238; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMovsx_0FBE_RRm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            sbyte src = (sbyte)Operand.ReadRm8(ref cpu, in m);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, (uint)(int)src);  // sign-extend to int, reinterpret as uint
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)(short)src);  // sign-extend byte → short → ushort bit pattern
            }
        }

        /// <summary>
        /// <c>0x0F 0xBF</c> — MOVSX r16/r32, r/m16. With a 32-bit operand size
        /// the 16-bit source is sign-extended into a 32-bit destination; with a
        /// 16-bit operand size it is a plain 16-bit register move (sign-extending
        /// 16→16 is the identity, and the upper half of the 32-bit register is
        /// left UNCHANGED). No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7129")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31240; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMovsx_0FBF_R32Rm16(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, (uint)(int)(short)src);   // sign-extend 16→32
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, src);   // 16-bit move; upper half of E-reg preserved
            }
        }

        // ── 0x0F 0xA3 / AB / B3 / BB — BT / BTS / BTR / BTC r/m, r ────
        //
        // Bit-test family — register-form bit index. The bit index in
        // the source register selects a bit in the destination r/m
        // operand. CF receives the original bit value; OF/SF/ZF/AF/PF
        // are documented as undefined (we leave them as-is).
        //
        // Intel 80386 Programmer's Reference Manual (1986), BT / BTS /
        // BTR / BTC pages: with a REGISTER destination the bit index is
        // taken modulo the operand size (16 or 32). With a MEMORY
        // destination and the bit index in a register, the index is a
        // SIGNED offset into a bit string that starts at the addressed
        // operand: the processor accesses the word at
        // EffectiveAddress + 2 * (BitOffset DIV 16) (16-bit operand size)
        // or the dword at EffectiveAddress + 4 * (BitOffset DIV 32)
        // (32-bit operand size) and uses BitOffset MOD 16 / MOD 32 within
        // it - so bit 17 of [x] is bit 1 of [x+2], and bit -1 is bit 15 of
        // [x-2]. The immediate form (0x0F 0xBA) takes only the low 4 / 5
        // bits of the immediate, memory or not. BT itself never writes
        // its operand.

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 3282")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 24227; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpBt_0FA3_RmR(ref CpuState8086 cpu)
        {
            BitOp(ref cpu, BitTestMode.Test);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 6, Mem = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 3498")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 24452; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpBts_0FAB_RmR(ref CpuState8086 cpu)
        {
            BitOp(ref cpu, BitTestMode.Set);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 6, Mem = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 3425")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 24377; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpBtr_0FB3_RmR(ref CpuState8086 cpu)
        {
            BitOp(ref cpu, BitTestMode.Reset);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 6, Mem = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 3352")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 24302; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpBtc_0FBB_RmR(ref CpuState8086 cpu)
        {
            BitOp(ref cpu, BitTestMode.Complement);
        }

        /// <summary><c>0x0F 0xBA /4..7</c> — Group 8: BT/BTS/BTR/BTC r/m, imm8. Reg field selects which (4=BT, 5=BTS, 6=BTR, 7=BTC); reg field 0..3 is reserved.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 3284")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 24229; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 6, Mem = 8, Source = "80386 PRM (1986), 386INTEL.PT2 line 3500")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 6, Mem = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 24454; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 6, Mem = 8, Source = "80386 PRM (1986), 386INTEL.PT2 line 3427")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 6, Mem = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 24379; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 6, Mem = 8, Source = "80386 PRM (1986), 386INTEL.PT2 line 3354")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 6, Mem = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 24304; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpGroup8_0FBA_RmImm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            BitTestMode mode = m.Reg switch
            {
                4 => BitTestMode.Test,
                5 => BitTestMode.Set,
                6 => BitTestMode.Reset,
                7 => BitTestMode.Complement,
                _ => BitTestMode.Test,    // reserved — silicon behaviour varies; treat as BT
            };
            BitOpCore(ref cpu, in m, bitIndex: imm, mode: mode);
        }

        private enum BitTestMode { Test, Set, Reset, Complement }

        /// <summary>Register-form bit-test: bit index taken from the ModR/M reg-encoded register.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void BitOp(ref CpuState8086 cpu, BitTestMode mode)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            int idx;
            if (cpu.OperandSize == 4)
            {
                idx = (int)Operand.ReadReg32(in cpu, m.Reg);
            }
            else
            {
                idx = Operand.ReadReg16(in cpu, m.Reg);
            }
            if (!m.IsRegister)
            {
                // Bit string in memory: the signed bit offset picks the word
                // (or dword) that holds the bit. An arithmetic shift is the
                // DIV that rounds toward minus infinity, so a negative offset
                // reaches the operands before the addressed one.
                int signedOffset = cpu.OperandSize == 4 ? idx : (short)idx;
                int unitShift = cpu.OperandSize == 4 ? 5 : 4;
                int byteDisplacement = (signedOffset >> unitShift) * cpu.OperandSize;
                m = BitStringOperand(in m, byteDisplacement);
            }
            BitOpCore(ref cpu, in m, bitIndex: idx, mode: mode);
        }

        /// <summary>Shared inner step. Reads the destination operand, samples the indexed bit into CF, applies the mutation, writes back.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void BitOpCore(ref CpuState8086 cpu, in DecodedModRm m, int bitIndex, BitTestMode mode)
        {
            // Register r/m: full width mod by 16 or 32. Memory operand
            // form would extend the bit index across multiple words and
            // is deferred (see file-level comment).
            if (cpu.OperandSize == 4)
            {
                // Register-form bit index masks mod 32; the 32-bit r/m operand
                // is read/written full-width via the dword operand helpers.
                bitIndex &= 31;
                uint value = Operand.ReadRm32(ref cpu, in m);
                uint mask = 1u << bitIndex;
                cpu.CF = (value & mask) != 0;
                value = mode switch
                {
                    BitTestMode.Test => value,
                    BitTestMode.Set => value | mask,
                    BitTestMode.Reset => value & ~mask,
                    BitTestMode.Complement => value ^ mask,
                    _ => value,
                };
                if (mode != BitTestMode.Test)
                {
                    Operand.WriteRm32(ref cpu, in m, value);
                }
            }
            else
            {
                bitIndex &= 15;
                ushort value = Operand.ReadRm16(ref cpu, in m);
                ushort mask = (ushort)(1 << bitIndex);
                cpu.CF = (value & mask) != 0;
                value = mode switch
                {
                    BitTestMode.Test => value,
                    BitTestMode.Set => (ushort)(value | mask),
                    BitTestMode.Reset => (ushort)(value & ~mask),
                    BitTestMode.Complement => (ushort)(value ^ mask),
                    _ => value,
                };
                if (mode != BitTestMode.Test)
                {
                    Operand.WriteRm16(ref cpu, in m, value);
                }
            }
        }

        /// <summary>
        /// The memory operand moved by a byte displacement along a bit string: the same segment
        /// register, the effective address plus the displacement, wrapped at the address size
        /// (64 KB for a 16-bit address, 4 GB for a 32-bit one) as any effective address is.
        /// </summary>
        /// <param name="m">The decoded memory operand (the start of the bit string).</param>
        /// <param name="byteDisplacement">Signed byte distance to the word or dword holding the bit.</param>
        /// <returns>The operand at the moved address.</returns>
        private static DecodedModRm BitStringOperand(in DecodedModRm m, int byteDisplacement)
        {
            if (m.Is32Bit)
            {
                return new DecodedModRm(m.Mod, m.Reg, m.Rm, unchecked(m.EffectiveAddress32 + (uint)byteDisplacement),
                    m.Segment, isRegister: false, m.Sib, m.SegmentReg);
            }
            return new DecodedModRm(m.Mod, m.Reg, m.Rm, unchecked((ushort)(m.EffectiveAddress + byteDisplacement)),
                m.Segment, isRegister: false, m.SegmentReg);
        }

        // ── 0x0F 0xBC / BD — BSF / BSR r, r/m ─────────────────────────

        /// <summary><c>0x0F 0xBC</c> — Bit Scan Forward. Finds the lowest set bit in r/m and stores its index in r. ZF=1 when source is zero (destination is then undefined per spec; we leave it unchanged).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Mem = 10, PerBit = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 3174; printed as 10+3n")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 24063; App E 486prm.txt line 35617 (page E-9, PDF p.821); printed as the range 6-42, the low end is charged; printed as the range 7-43, the low end is charged")]
        internal static void OpBsf_0FBC_RRm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint src32 = Operand.ReadRm32(ref cpu, in m);
                if (src32 == 0)
                {
                    cpu.ZF = true;     // destination undefined — left as-is
                    return;
                }
                cpu.ZF = false;
                int idx32 = 0;
                uint scan32 = src32;
                while ((scan32 & 1) == 0) { scan32 >>= 1; idx32++; }
                Operand.WriteReg32(ref cpu, m.Reg, (uint)idx32);
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            if (src == 0)
            {
                cpu.ZF = true;
                // destination undefined — left as-is
                return;
            }
            cpu.ZF = false;
            int idx = 0;
            ushort scan = src;
            while ((scan & 1) == 0) { scan >>= 1; idx++; }
            Operand.WriteReg16(ref cpu, m.Reg, (ushort)idx);
        }

        /// <summary><c>0x0F 0xBD</c> — Bit Scan Reverse. Finds the highest set bit in r/m and stores its index in r. ZF=1 when source is zero. Honours a 32-bit operand size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Mem = 10, PerBit = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 3229; printed as 10+3n")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 24123; App E 486prm.txt line 35617 (page E-9, PDF p.821); printed as the range 6-103, the low end is charged; printed as the range 7-104, the low end is charged")]
        internal static void OpBsr_0FBD_RRm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint src32 = Operand.ReadRm32(ref cpu, in m);
                if (src32 == 0)
                {
                    cpu.ZF = true;
                    return;
                }
                cpu.ZF = false;
                int idx32 = 31;
                while ((src32 & 0x80000000u) == 0) { src32 <<= 1; idx32--; }
                Operand.WriteReg32(ref cpu, m.Reg, (uint)idx32);
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            if (src == 0)
            {
                cpu.ZF = true;
                return;
            }
            cpu.ZF = false;
            int idx = 15;
            while ((src & 0x8000) == 0) { src <<= 1; idx--; }
            Operand.WriteReg16(ref cpu, m.Reg, (ushort)idx);
        }

        // ── 0x0F 0xA4 / A5 / AC / AD — SHLD / SHRD ─────────────────────

        /// <summary><c>0x0F 0xA4</c> — SHLD r/m16, r16, imm8: shift dest left by imm8, filling low bits from source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9049")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33309; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShld_0FA4_RmRImm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            ShldCore(ref cpu, in m, count: imm);
        }

        /// <summary><c>0x0F 0xA5</c> — SHLD r/m16, r16, CL: shift dest left by CL, filling low bits from source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9053")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 33311; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShld_0FA5_RmRCl(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            ShldCore(ref cpu, in m, count: (byte)(cpu.CX & 0xFF));
        }

        /// <summary><c>0x0F 0xAC</c> — SHRD r/m16, r16, imm8: shift dest right by imm8, filling high bits from source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9129")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33406; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShrd_0FAC_RmRImm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            ShrdCore(ref cpu, in m, count: imm);
        }

        /// <summary><c>0x0F 0xAD</c> — SHRD r/m16, r16, CL: shift dest right by CL, filling high bits from source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9133")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 33408; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShrd_0FAD_RmRCl(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            ShrdCore(ref cpu, in m, count: (byte)(cpu.CX & 0xFF));
        }

        /// <summary>
        /// Reads the operand of an SHLD or SHRD with count 0 and does nothing with it: the chip reads it
        /// before it looks at the count, so an operand that ends past its segment still faults
        /// (measured, SingleStepTests/80386, files 0FA4 to 0FAD).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="m">The operand.</param>
        private static void TouchOperand(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (cpu.OperandSize == 4) _ = Operand.ReadRm32(ref cpu, in m);
            else _ = Operand.ReadRm16(ref cpu, in m);
        }

        /// <summary>SHLD core: count masked to 5 bits per Intel spec; count==0 is a no-op. CF=last bit shifted out; SF/ZF/PF from result; OF/AF undefined.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ShldCore(ref CpuState8086 cpu, in DecodedModRm m, byte count)
        {
            int n = count & 0x1F;
            if (n == 0)
            {
                TouchOperand(ref cpu, in m);
                return;
            }
            // Bit width: 16 by default, 32 under 0x66. SHLD r/m, r — the
            // source provides the bits shifted IN from the right.
            if (cpu.OperandSize == 4)
            {
                uint dst32 = Operand.ReadRm32(ref cpu, in m);
                uint src32 = Operand.ReadReg32(in cpu, m.Reg);
                // 64-bit dest:src shift register, slide left by n (n ≤ 31).
                ulong combined32 = ((ulong)dst32 << 32) | src32;
                uint result32 = (uint)((combined32 << n) >> 32);
                cpu.CF = ((dst32 >> (32 - n)) & 1u) != 0;
                Operand.WriteRm32(ref cpu, in m, result32);
                cpu.SF = (result32 & 0x80000000u) != 0;
                cpu.ZF = result32 == 0;
                cpu.PF = FlagCompute.ParityLut[(byte)result32];
                // OF = carry-out XOR new sign bit (the last shift changed sign).
                cpu.OF = cpu.CF ^ cpu.SF;
                return;
            }
            ushort dest = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            if (n > 16)
            {
                // Intel leaves a count above 16 undefined for 16-bit operands. The 80386 shifts
                // the source in twice, so the result is the source turned left by n - 16
                // (measured, SingleStepTests/80386, files 0FA4 and 0FA5). The 80486 is taken to
                // do the same, not measured.
                dest = src;
                n -= 16;
            }
            // Combine dest:src into a 32-bit shift register and slide left.
            uint combined = ((uint)dest << 16) | src;
            uint shifted = combined << n;
            ushort result = (ushort)(shifted >> 16);
            // CF = bit that was at position 16-n before the shift.
            cpu.CF = ((dest >> (16 - n)) & 1) != 0;
            Operand.WriteRm16(ref cpu, in m, result);
            cpu.SF = (result & 0x8000) != 0;
            cpu.ZF = result == 0;
            cpu.PF = FlagCompute.ParityLut[(byte)result];
            // OF = carry-out XOR new sign bit (the last shift changed sign).
            cpu.OF = cpu.CF ^ cpu.SF;
        }

        // ── 0xF1 — ICEBP (80386+) ──────────────────────────────────────
        //
        // In-Circuit-Emulator Breakpoint. Real silicon raises INT 1
        // (debug exception). We don't model the debug-exception path
        // yet, so this is log + no-op — same as INVD/WBINVD. If a real
        // 386+ debugger ever lands on this opcode in our emulator it
        // would expect a debug trap; for now the closest fidelity is
        // INT 1, but doing so risks side effects on machines that
        // haven't installed an INT 1 vector. Stub stays as log + no-op.

        /// <summary><c>0xF1</c> — ICEBP (80386+). One-byte INT 1 equivalent; here a log + no-op stub.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), not in 386INTEL.PT2; not printed in the manual")]
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), not in 486prm.txt; not printed in the manual")]
        internal static void OpIcebp_F1(ref CpuState8086 cpu)
        {
            Logger.Log(
                $"[8086] ICEBP (stub) at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }

        // ── 0x0F 0x05 / 0x0F 0x07 — LOADALL (286 / 386) ─────────────────
        //
        // Undocumented OS exotica. LOADALL286 (0x0F 0x05) loads every
        // 80286 register from a fixed memory area at 0x0800. LOADALL386
        // (0x0F 0x07) loads every 80386 register from [ES:EDI]. Both
        // are real-silicon undocumented and only ever used by OS-level
        // task-switch code (Windows 3.0 used LOADALL286 famously).
        // Our stubs log + no-op.

        /// <summary><c>0x0F 0x05</c> — LOADALL286 (80286 only). Undocumented.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, Source = "Intel, Undocumented iAPX 286 Test Instruction (undated), page 2 prints both 195 clocks and 190 clocks with no wait states; not printed in the manual")]
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), not in 386INTEL.PT2; not printed in the manual")]
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), not in 486prm.txt; not printed in the manual")]
        internal static void OpLoadall286_0F05(ref CpuState8086 cpu)
        {
            Logger.Log(
                $"[8086] LOADALL286 (stub) at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }

        /// <summary><c>0x0F 0x07</c> — LOADALL386 (80386 only). Undocumented; replaced LOADALL286 on the 386.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), not in 386INTEL.PT2; not printed in the manual")]
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), not in 486prm.txt; not printed in the manual")]
        internal static void OpLoadall386_0F07(ref CpuState8086 cpu)
        {
            Logger.Log(
                $"[8086] LOADALL386 (stub) at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }

        // ── 0x0F 0x20..0x26 — MOV r, CRn / DRn / TRn (80386+ / 80486+) ──
        //
        // System-register move family. Protected-mode init code uses these
        // heavily — CR0 to flip PE bit, CR3 to install the page directory,
        // DR0..DR7 for hardware breakpoints, TR6/TR7 for cache test on 486.
        //
        // Encoding form (all of 0x20..0x26):
        //   mod must be 11 (register-direct). Reg field selects the system
        //   register (CR0..CR7 / DR0..DR7 / TR3..TR7); rm field selects the
        //   destination/source GPR. Memory r/m forms are reserved and on
        //   real silicon raise #UD.
        //
        // MOV CR and MOV DR read and write the CR0 / CR2 / CR3 (and CR4 on the
        // later 486 DX) and DR0..DR7 fields of the CPU state. MOV r32, TRn
        // reads 0; MOV TRn, r32 logs the value and drops it.
        //
        // 0x0F 0x20 — MOV r32, CR  (read CRn into r32)
        // 0x0F 0x21 — MOV r32, DR  (read DRn into r32)
        // 0x0F 0x22 — MOV CR, r32  (write r32 into CRn)
        // 0x0F 0x23 — MOV DR, r32  (write r32 into DRn)
        // 0x0F 0x24 — MOV r32, TR  (read TRn into r32, 80486+)
        // 0x0F 0x26 — MOV TR, r32  (write r32 into TRn, 80486+)

        /// <summary>
        /// <c>0x0F 0x20</c> — MOV r32, CRn: reads CR0, CR2 or CR3, and CR4 on the later 486 DX
        /// (<see cref="CpuLevel.Intel80486DX"/>); any other index is #UD.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 6980")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 31081; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpMovRegFromCr_0F20(ref CpuState8086 cpu)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            // The control registers the 80386 and the early i486 have are CR0, CR2 and CR3: "Control
            // registers CR0, CR2, and CR3" (i486 Programmer's Reference Manual (1992), MOV, 486prm.txt
            // line 31101). OUR READING, not a quote: that manual names no fault for another index;
            // Intel's later manuals give #UD for a reserved control register, and that is raised
            // here. Until 2026-11-10 CR4 was kept and read back, and CR1 and CR5-CR7 were dropped
            // or read as 0 (Early486Tests).
            // CR4 on the later 486 DX (CpuLevel.Intel80486DX), since 2026-12-26. Intel's data book for
            // the family (241731-002, January 1995, section 4.2.3.1, page 2-56) describes CR4 with VME
            // (bit 0), PVI (bit 1) and PSE (bit 4), and says those features are in particular models
            // only, shown by the CPUID feature flags. The SL Enhanced Intel486 addendum (241696-002,
            // November 1993) names no CR4 feature for this part, and Intel's Pentium manual
            // (241430-004, 1995, section 23.2.1) says MOV to or from CR4 "is undefined on the Intel486
            // processor, and an invalid opcode exception occurs". No Intel document found for what CR4
            // does on a part without those features. CHOSEN, by the owner's decision: a plain register
            // that keeps every bit written and refuses no reserved bit.
            bool hasCr4 = cpu.Level >= (byte)CpuLevel.Intel80486DX;
            if (m.Reg != 0 && m.Reg != 2 && m.Reg != 3 && !(hasCr4 && m.Reg == 4))
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            uint value = m.Reg switch
            {
                0 => cpu.CR0,
                2 => cpu.CR2,
                4 => cpu.CR4,
                _ => cpu.CR3,
            };
            Operand.WriteReg32(ref cpu, m.Rm, value);
        }

        /// <summary>
        /// <c>0x0F 0x21</c> — MOV r32, DRn. Reads from CpuState DR0..DR7 storage.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 22, Source = "80386 PRM (1986), 386INTEL.PT2 line 6984")]
        [Cycles(CpuLevel.Intel80486, Reg = 9, Source = "i486 PRM (1992), App E 486prm.txt line 35792 (page E-11, PDF p.823); ch26 486prm.txt line 31083 prints 10")]
        internal static void OpMovRegFromDr_0F21(ref CpuState8086 cpu)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            uint value = m.Reg switch
            {
                0 => cpu.DR0,
                1 => cpu.DR1,
                2 => cpu.DR2,
                3 => cpu.DR3,
                4 => cpu.DR4,
                5 => cpu.DR5,
                6 => cpu.DR6,
                7 => cpu.DR7,
                _ => 0u,
            };
            Operand.WriteReg32(ref cpu, m.Rm, value);
        }

        /// <summary>
        /// <c>0x0F 0x22</c> — MOV CRn, r32: writes CR0, CR2 or CR3, and CR4 on the later 486 DX
        /// (<see cref="CpuLevel.Intel80486DX"/>); any other index is #UD.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 6982")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Source = "i486 PRM (1992), App E 486prm.txt line 35792 (page E-11, PDF p.823); ch26 486prm.txt line 31080 prints 16 for CR0")]
        internal static void OpMovCrFromReg_0F22(ref CpuState8086 cpu)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            // The control registers the 80386 and the early i486 have are CR0, CR2 and CR3: "Control
            // registers CR0, CR2, and CR3" (i486 Programmer's Reference Manual (1992), MOV, 486prm.txt
            // line 31101). OUR READING, not a quote: that manual names no fault for another index;
            // Intel's later manuals give #UD for a reserved control register, and that is raised
            // here. Until 2026-11-10 CR4 was kept and read back, and CR1 and CR5-CR7 were dropped
            // or read as 0 (Early486Tests).
            // CR4 on the later 486 DX (CpuLevel.Intel80486DX), since 2026-12-26. Intel's data book for
            // the family (241731-002, January 1995, section 4.2.3.1, page 2-56) describes CR4 with VME
            // (bit 0), PVI (bit 1) and PSE (bit 4), and says those features are in particular models
            // only, shown by the CPUID feature flags. The SL Enhanced Intel486 addendum (241696-002,
            // November 1993) names no CR4 feature for this part, and Intel's Pentium manual
            // (241430-004, 1995, section 23.2.1) says MOV to or from CR4 "is undefined on the Intel486
            // processor, and an invalid opcode exception occurs". No Intel document found for what CR4
            // does on a part without those features. CHOSEN, by the owner's decision: a plain register
            // that keeps every bit written and refuses no reserved bit.
            bool hasCr4 = cpu.Level >= (byte)CpuLevel.Intel80486DX;
            if (m.Reg != 0 && m.Reg != 2 && m.Reg != 3 && !(hasCr4 && m.Reg == 4))
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            uint src = Operand.ReadReg32(in cpu, m.Rm);
            // Store the value. A CR0 write tells the owning Cpu8086, which
            // picks the segmenter for the new PE bit, and flushes the TLB when
            // PG or PE changed; a CR3 or CR4 write flushes the TLB.
            switch (m.Reg)
            {
                case 0:
                    // On the i486 ET (bit 4) "is hardwired to 1" (i486 PRM 1992, 486prm.txt
                    // lines 21880-21886); the 80386 keeps what is written, which is how its BIOS
                    // records an 80287 (ET = 0) or 80387 (ET = 1). Until 2026-11-10 the 486
                    // stored it as written (Cr0ExtensionTypeTests).
                    if (cpu.Level >= (byte)CpuLevel.Intel80486)
                    {
                        src |= 0x10u;
                    }
                    // Paging without protection is refused. "Loading the CR0 register with a set PG bit (paging
                    // enabled) and a clear PE bit (protection disabled)" is in the list of causes of the general
                    // protection exception: 386 DX Programmer's Reference Manual (1990), section 9.9.13, page
                    // 9-20; i486 Processor Programmer's Reference Manual (1990), section 9.9.13, page 9-21; Intel
                    // Architecture Software Developer's Manual, Volume 3 (1997, 243192-001), page 5-39. No
                    // descriptor is loaded, so the error code is 0 (page 9-20: "otherwise, the error code is
                    // null"); in real-address mode no error code is pushed. It is a fault: the saved address is
                    // this MOV, and CR0 keeps its value (section 9.2, page 9-3). This covers a program in
                    // real-address mode that sets PG alone, and one in protected mode that clears PE while PG
                    // stays set. LMSW needs no check: it "does not affect the PG bit, and it cannot be used to
                    // clear the PE bit" (section 4.2, page 4-9). Until this was written the value was stored.
                    if ((src & Cr0PgAndPe) == Cr0Pg)
                    {
                        RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                        return;
                    }
                    // StoreCr0 tells the owning Cpu8086, which swaps the segmenter for the new PE bit,
                    // and empties the TLB when PG or PE changed.
                    StoreCr0(ref cpu, src);
                    break;
                case 2: cpu.CR2 = src; break;
                case 3:
                    cpu.CR3 = src;
                    // CR3 reload flushes the TLB.
                    cpu.OwningCpu?.OnCr3Changed();
                    break;
                case 4:
                    // Only the later 486 DX gets here (the check above). The value is kept as
                    // written, every bit (see the comment at the check). The page walk reads bit 4 (PSE) and bit 7 (PGE)
                    // from it on every lookup, so the stored translations are dropped as on a
                    // CR3 load: an entry cached under the old bits must not outlive them.
                    cpu.CR4 = src;
                    cpu.OwningCpu?.OnCr3Changed();
                    break;
            }
        }

        /// <summary>
        /// <c>0x0F 0x23</c> — MOV DRn, r32. Writes to CpuState DR0..DR7 storage.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 22, Source = "80386 PRM (1986), 386INTEL.PT2 line 6988")]
        [Cycles(CpuLevel.Intel80486, Reg = 10, Source = "i486 PRM (1992), App E 486prm.txt line 35792 (page E-11, PDF p.823); ch26 486prm.txt line 31085 prints 11")]
        internal static void OpMovDrFromReg_0F23(ref CpuState8086 cpu)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            uint src = Operand.ReadReg32(in cpu, m.Rm);
            switch (m.Reg)
            {
                case 0: cpu.DR0 = src; break;
                case 1: cpu.DR1 = src; break;
                case 2: cpu.DR2 = src; break;
                case 3: cpu.DR3 = src; break;
                case 4: cpu.DR4 = src; break;
                case 5: cpu.DR5 = src; break;
                case 6: cpu.DR6 = src; break;
                case 7: cpu.DR7 = src; break;
                default:
                    Logger.Log(
                        $"[8086] MOV DR{m.Reg}, r32 (reserved) value={src:X8} at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                        Logger.LogLevel.CPU);
                    break;
            }
        }

        /// <summary><c>0x0F 0x24</c> — MOV r32, TRn (80486+). Real-mode stub: returns 0.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 6992")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 31087; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpMovRegFromTr_0F24(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            // Privileged: "#GP(0) if the current privilege level is not 0", and "#GP(0) if
            // instruction execution is attempted" in virtual-8086 mode (i486 PRM 1992, MOV to/from
            // special registers, 486prm.txt lines 31076-31115). Until 2026-11-10 it ran at any
            // privilege. What the register does is still not modelled.
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            Operand.WriteReg32(ref cpu, m.Rm, 0);
        }

        /// <summary><c>0x0F 0x26</c> — MOV TRn, r32 (80486+). Real-mode stub: logs and discards.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 6994")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 31088; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpMovTrFromReg_0F26(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.DecodeRegister(ref cpu);
            // Privileged: "#GP(0) if the current privilege level is not 0", and "#GP(0) if
            // instruction execution is attempted" in virtual-8086 mode (i486 PRM 1992, MOV to/from
            // special registers, 486prm.txt lines 31076-31115). Until 2026-11-10 it ran at any
            // privilege. What the register does is still not modelled.
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            uint src = Operand.ReadReg32(in cpu, m.Rm);
            Logger.Log(
                $"[8086] MOV TR{m.Reg}, r32 (stub) value={src:X8} at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }

        // ── 0x0F 0xA0 / 0xA1 / 0xA8 / 0xA9 — FS / GS PUSH / POP (80386+) ─
        //
        // FS and GS are the two extra segment registers introduced on
        // 80386. The PUSH / POP forms parallel the 8086 PUSH ES / POP ES
        // family at 0x06 / 0x07 — same shape, different segment index.
        // PushWord / PopWord are shared helpers from InstructionsStack.

        /// <summary><c>0x0F 0xA0</c> — PUSH FS (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7868")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32054; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_0FA0_Fs(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.FS);

        /// <summary><c>0x0F 0xA1</c> — POP FS (operand-size aware; POP dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7630")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31778; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPop_0FA1_Fs(ref CpuState8086 cpu) => Operand.WriteSeg(ref cpu, 4, PopSeg(ref cpu));

        /// <summary><c>0x0F 0xA8</c> — PUSH GS (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7869")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32055; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_0FA8_Gs(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.GS);

        /// <summary><c>0x0F 0xA9</c> — POP GS (operand-size aware; POP dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7631")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31779; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPop_0FA9_Gs(ref CpuState8086 cpu) => Operand.WriteSeg(ref cpu, 5, PopSeg(ref cpu));

        // ── 0x0F 0xB2 / 0xB4 / 0xB5 — LSS / LFS / LGS (80386+) ──────────
        //
        // Load far pointer into r16:seg from memory. Same shape as the
        // 8086 LES (0xC4) / LDS (0xC5): two-word read at the effective
        // address, low word → register, high word → segment.
        //   0xB2 = LSS — SS load (engages one-instruction interrupt inhibit
        //                 same as POP SS / MOV SS, per errata §2.7.5)
        //   0xB4 = LFS — FS load
        //   0xB5 = LGS — GS load

        /// <summary><c>0x0F 0xB2</c> — LSS r16, m16:16. Loads r16 ← [m]; SS ← [m+2]. SS write engages the one-instruction interrupt inhibit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 6331")]
        [Cycles(CpuLevel.Intel80486, Mem = 6, Source = "i486 PRM (1992), ch26 486prm.txt line 30393; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLss_0FB2(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // LSS/LFS/LGS require a memory source (a far pointer); a register
            // source (mod=11) is an invalid encoding → #UD (these are 80386+
            // instructions, so #UD always applies).
            if (m.IsRegister)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // The far pointer: m16:16 (offset word, selector at +2) under a 16-bit operand size,
            // m32:16 (offset dword, selector at +4) under a 32-bit one, at a 16- or 32-bit EA
            // (Operand.ReadFarPointer; before 2026-11-04 a 32-bit EA above 64 KB was cut to 16 bits).
            Operand.ReadFarPointer(ref cpu, in m, out uint farOffset, out ushort farSelector);
            // Route through Operand.WriteSeg with index 2 (SS) to inherit
            // the interrupt-inhibit latch — same as POP SS.
            Operand.WriteSeg(ref cpu, 2, farSelector);
            // The segment register is loaded FIRST: a load that faults throws, so the
            // register below is not written and the restarted instruction finds it as
            // it was (80386 PRM section 9.1; Intel's LDS/LES/LFS/LGS/LSS pseudocode
            // checks and loads the segment before DEST is written).
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, farOffset);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)farOffset);
            }
        }

        /// <summary><c>0x0F 0xB4</c> — LFS r16, m16:16. Loads r16 ← [m]; FS ← [m+2].</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 6335")]
        [Cycles(CpuLevel.Intel80486, Mem = 6, Source = "i486 PRM (1992), ch26 486prm.txt line 30397; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLfs_0FB4(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (m.IsRegister)     // register source is invalid → #UD (see OpLss_0FB2)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // The far pointer: m16:16 (offset word, selector at +2) under a 16-bit operand size,
            // m32:16 (offset dword, selector at +4) under a 32-bit one, at a 16- or 32-bit EA
            // (Operand.ReadFarPointer; before 2026-11-04 a 32-bit EA above 64 KB was cut to 16 bits).
            Operand.ReadFarPointer(ref cpu, in m, out uint farOffset, out ushort farSelector);
            Operand.WriteSeg(ref cpu, 4, farSelector);
            // The segment register is loaded FIRST: a load that faults throws, so the
            // register below is not written and the restarted instruction finds it as
            // it was (80386 PRM section 9.1; Intel's LDS/LES/LFS/LGS/LSS pseudocode
            // checks and loads the segment before DEST is written).
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, farOffset);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)farOffset);
            }
        }

        /// <summary><c>0x0F 0xB5</c> — LGS r16, m16:16. Loads r16 ← [m]; GS ← [m+2].</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 6337")]
        [Cycles(CpuLevel.Intel80486, Mem = 6, Source = "i486 PRM (1992), ch26 486prm.txt line 30399; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLgs_0FB5(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (m.IsRegister)     // register source is invalid → #UD (see OpLss_0FB2)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // The far pointer: m16:16 (offset word, selector at +2) under a 16-bit operand size,
            // m32:16 (offset dword, selector at +4) under a 32-bit one, at a 16- or 32-bit EA
            // (Operand.ReadFarPointer; before 2026-11-04 a 32-bit EA above 64 KB was cut to 16 bits).
            Operand.ReadFarPointer(ref cpu, in m, out uint farOffset, out ushort farSelector);
            Operand.WriteSeg(ref cpu, 5, farSelector);
            // The segment register is loaded FIRST: a load that faults throws, so the
            // register below is not written and the restarted instruction finds it as
            // it was (80386 PRM section 9.1; Intel's LDS/LES/LFS/LGS/LSS pseudocode
            // checks and loads the segment before DEST is written).
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, farOffset);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)farOffset);
            }
        }

        // ── 0x0F 0xAF — IMUL r16, r/m16 (two-operand, 80386+) ─────────
        //
        // Two-operand IMUL: r = r * r/m, signed multiply, low N bits go
        // into the destination register. CF and OF are set when the full
        // 2N-bit signed product does not fit in the N-bit destination
        // (i.e. the upper N bits are not the sign-extension of bit N-1
        // of the result). SF / ZF / AF / PF are left at the spec's
        // "undefined" (80386 PRM, IMUL, Flags Affected) — we don't
        // update them.
        //
        // Note this is DISTINCT from:
        //   - the 8086 one-operand IMUL (0xF6 /5, 0xF7 /5) that uses
        //     AL/AX as the implicit other operand
        //   - the 80186+ three-operand IMUL (0x69, 0x6B) with explicit
        //     imm16/imm8 source

        /// <summary><c>0x0F 0xAF</c> — IMUL r16, r/m16 (or r32, r/m32 under 0x66). Signed multiply; CF/OF flag overflow beyond the destination width.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4763; printed as the range 9-22, the low end is charged; printed as the range 12-25, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 28581; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-26, the low end is charged")]
        internal static void OpImul_0FAF_RRm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // 32-bit signed multiply, truncate to 32 bits. r/m32 read via
                // the proper 32-bit operand helper (register or dword memory).
                int dst = (int)Operand.ReadReg32(in cpu, m.Reg);
                int src = (int)Operand.ReadRm32(ref cpu, in m);
                CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((long)src));
                long product = (long)dst * src;
                uint low32 = (uint)product;
                bool overflow = (int)low32 != product;
                Operand.WriteReg32(ref cpu, m.Reg, low32);
                cpu.CF = overflow;
                cpu.OF = overflow;
                // 286/386 silicon ALSO set SF/ZF/PF — from the HIGH dword of the
                // 64-bit product, NOT the truncated destination (same model as
                // the corpus-validated three-operand IMUL 0x69/0x6B). AF stays
                // genuinely undefined (left as-is).
                uint hi32 = (uint)((ulong)product >> 32);
                cpu.SF = (hi32 & 0x80000000u) != 0;
                cpu.ZF = hi32 == 0;
                cpu.PF = FlagCompute.ParityLut[hi32 & 0xFF];
            }
            else
            {
                short dst = (short)Operand.ReadReg16(in cpu, m.Reg);
                short src = (short)Operand.ReadRm16(ref cpu, in m);
                CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((int)src));
                int product = dst * src;
                ushort low16 = (ushort)product;
                bool overflow = (short)low16 != product;
                Operand.WriteReg16(ref cpu, m.Reg, low16);
                cpu.CF = overflow;
                cpu.OF = overflow;
                // SF/ZF/PF from the HIGH word of the 32-bit product.
                ushort hi16 = (ushort)((product >> 16) & 0xFFFF);
                cpu.SF = (hi16 & 0x8000) != 0;
                cpu.ZF = hi16 == 0;
                cpu.PF = FlagCompute.ParityLut[hi16 & 0xFF];
            }
        }

        /// <summary>SHRD core: count masked to 5 bits; count==0 is a no-op.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ShrdCore(ref CpuState8086 cpu, in DecodedModRm m, byte count)
        {
            int n = count & 0x1F;
            if (n == 0)
            {
                TouchOperand(ref cpu, in m);
                return;
            }
            if (cpu.OperandSize == 4)
            {
                uint dst32 = Operand.ReadRm32(ref cpu, in m);
                uint src32 = Operand.ReadReg32(in cpu, m.Reg);
                // src:dest as the 64-bit shift register; slide right by n.
                ulong combined32 = ((ulong)src32 << 32) | dst32;
                uint result32 = (uint)(combined32 >> n);
                cpu.CF = ((dst32 >> (n - 1)) & 1u) != 0;
                Operand.WriteRm32(ref cpu, in m, result32);
                cpu.SF = (result32 & 0x80000000u) != 0;
                cpu.ZF = result32 == 0;
                cpu.PF = FlagCompute.ParityLut[(byte)result32];
                // OF = XOR of the result's top two bits (sign change on the
                // last shift) — defined for a 1-bit shift, undefined otherwise.
                cpu.OF = (((result32 >> 31) ^ (result32 >> 30)) & 1u) != 0;
                return;
            }
            ushort dest = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            if (n > 16)
            {
                // The source comes in twice, as in ShldCore (files 0FAC and 0FAD).
                dest = src;
                n -= 16;
            }
            // src:dest as the 32-bit shift register; slide right.
            uint combined = ((uint)src << 16) | dest;
            uint shifted = combined >> n;
            ushort result = (ushort)(shifted & 0xFFFF);
            cpu.CF = ((dest >> (n - 1)) & 1) != 0;
            Operand.WriteRm16(ref cpu, in m, result);
            cpu.SF = (result & 0x8000) != 0;
            cpu.ZF = result == 0;
            cpu.PF = FlagCompute.ParityLut[(byte)result];
            // OF = XOR of the result's top two bits (sign change on the last
            // shift) — defined for a 1-bit shift, undefined otherwise.
            cpu.OF = (((result >> 15) ^ (result >> 14)) & 1) != 0;
        }
    }
}
