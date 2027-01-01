//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// BCD / ASCII adjust instructions for the Intel 8086 / 8088 — AAA, AAS,
    /// AAM, AAD, DAA, DAS. These have subtle silicon-observed flag behaviour;
    /// the algorithms here mirror the legacy implementations byte-for-byte
    /// (legacy itself is matched against the SingleStepTests/8088 dataset).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b> <c>0x37</c> AAA, <c>0x3F</c> AAS, <c>0xD4</c>
    /// AAM imm8, <c>0xD5</c> AAD imm8, <c>0x27</c> DAA, <c>0x2F</c> DAS.
    /// </para>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{AAA,AAS,AAM,AAD,DAA,DAS}.cs</c>.
    /// DAA / DAS use the QEMU-style two-step adjust with the AMD D8088
    /// undocumented 0x9F upper-nibble threshold when AF was already set.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x37 — AAA ──────────────────────────────────────────────────

        /// <summary><c>0x37</c> — AAA: ASCII adjust AL after addition.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-51; printed as 4. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-43 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 print 8; measured on a real 8088 (SingleStepTests hardware recordings) it takes 8 or 9")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-43, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 49")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-15")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 2714")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23560; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpAaa_37(ref CpuState8086 cpu)
        {
            int al = cpu.AX & 0xFF;
            int ah = (cpu.AX >> 8) & 0xFF;
            // RCA 2026-05-18: 8088 silicon for AAA computes SF/ZF/PF from
            // the INTERMEDIATE AL value (after the conditional +6 but
            // BEFORE the &0x0F mask). Empirically verified across SST/8088
            // cases for opcode 37: adjust-branch flags come from (AL+6),
            // no-adjust-branch flags come from original AL. OF is cleared.
            // Intel spec marks these "undefined"; this rule matches silicon.
            byte alFlagSource;
            if ((al & 0x0F) > 9 || cpu.AF)
            {
                int alPlus6 = al + 6;                    // may exceed 0xFF
                alFlagSource = (byte)(alPlus6 & 0xFF);
                al = alPlus6 & 0x0F;
                // 80286+ perform AX += 0x106, so the carry out of AL+6
                // propagates into AH; the 8086/8088 (AMD D8088) only add 1 to
                // AH and drop that carry.
                int ahInc = cpu.BcdStandardAdjust ? (1 + (alPlus6 >> 8)) : 1;
                ah = (ah + ahInc) & 0xFF;
                cpu.AF = true;
                cpu.CF = true;
            }
            else
            {
                alFlagSource = (byte)al;
                al &= 0x0F;
                cpu.AF = false;
                cpu.CF = false;
            }
            cpu.AX = (ushort)((ah << 8) | al);
            cpu.SF = (alFlagSource & 0x80) != 0;
            cpu.ZF = alFlagSource == 0;
            cpu.PF = FlagCompute.ParityLut[alFlagSource];
            cpu.OF = false;
        }

        // ── 0x3F — AAS ──────────────────────────────────────────────────

        /// <summary><c>0x3F</c> — AAS: ASCII adjust AL after subtraction.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-51; printed as 4. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-46 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 print 8; measured on a real 8088 (SingleStepTests hardware recordings) it takes 8 or 9")]
        [Cycles(CpuLevel.Intel80186, Reg = 7, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-46, printed as 8(7); iAPX 186 data sheet (210451-002, Dec 1982) page 49")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-18")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 2837")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23692; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpAas_3F(ref CpuState8086 cpu)
        {
            int al = cpu.AX & 0xFF;
            int ah = (cpu.AX >> 8) & 0xFF;
            // RCA 2026-05-18: see AAA -- flags from intermediate AL
            // (after -6 if adjust, else original) before the &0x0F mask.
            byte alFlagSource;
            if ((al & 0x0F) > 9 || cpu.AF)
            {
                int alMinus6 = al - 6;                   // may go negative
                alFlagSource = (byte)(alMinus6 & 0xFF);
                al = alMinus6 & 0x0F;
                // 80286+ perform AX -= 0x106, so the borrow out of AL-6
                // propagates into AH; the 8086/8088 only subtract 1 from AH.
                int ahDec = cpu.BcdStandardAdjust ? (1 + (alMinus6 < 0 ? 1 : 0)) : 1;
                ah = (ah - ahDec) & 0xFF;
                cpu.AF = true;
                cpu.CF = true;
            }
            else
            {
                alFlagSource = (byte)al;
                al &= 0x0F;
                cpu.AF = false;
                cpu.CF = false;
            }
            cpu.AX = (ushort)((ah << 8) | al);
            cpu.SF = (alFlagSource & 0x80) != 0;
            cpu.ZF = alFlagSource == 0;
            cpu.PF = FlagCompute.ParityLut[alFlagSource];
            cpu.OF = false;
        }

        // ── 0xD4 — AAM imm8 ─────────────────────────────────────────────

        /// <summary><c>0xD4</c> — AAM: ASCII adjust AX after multiply. imm8 is the base (typically 10).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 83, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-51")]
        [Cycles(CpuLevel.Intel80186, Reg = 19, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-45, printed as 83(19); iAPX 186 data sheet (210451-002, Dec 1982) page 50")]
        [Cycles(CpuLevel.Intel80286, Reg = 16, Source = "80286 PRM (210498-005, 1987), page B-17")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 17, Source = "80386 PRM (1986), 386INTEL.PT2 line 2800")]
        [Cycles(CpuLevel.Intel80486, Reg = 15, Source = "i486 PRM (1992), ch26 486prm.txt line 23654; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpAam_D4(ref CpuState8086 cpu)
        {
            byte divisor = MemoryAccess.FetchByte(ref cpu);
            if (divisor == 0)
            {
                // AAM 0 divides by zero → #DE. The 8086/8088 wrote silicon-
                // observed SF/ZF/PF (and cleared CF/AF/OF) BEFORE vectoring;
                // the 80286 raises the fault before computing those result
                // flags, so it leaves SF/ZF/PF at their pre-instruction values.
                // (CF/AF are masked undefined by the suite either way.)
                if (!cpu.DivideErrorPushesStartIp)
                {
                    cpu.SF = false;
                    cpu.ZF = true;
                    cpu.PF = true;
                    cpu.CF = false;
                    cpu.AF = false;
                    cpu.OF = false;
                }
                RaiseDivideError(ref cpu);
                return;
            }
            byte tempAl = (byte)(cpu.AX & 0xFF);
            byte ah = (byte)(tempAl / divisor);
            byte al = (byte)(tempAl % divisor);
            cpu.AX = (ushort)((ah << 8) | al);
            // Flags from AL.
            cpu.SF = (al & 0x80) != 0;
            cpu.ZF = al == 0;
            cpu.PF = FlagCompute.ParityLut[al];
            // RCA 2026-05-18: 8088 silicon for AAM clears CF/AF/OF after
            // success. Intel spec marks these "undefined"; SingleStepTests/
            // 8088 captures the silicon-observed values. Adds ~85 % to D4
            // pass-rate.
            cpu.CF = false;
            cpu.AF = false;
            cpu.OF = false;
        }

        // ── 0xD5 — AAD imm8 ─────────────────────────────────────────────

        /// <summary><c>0xD5</c> — AAD: ASCII adjust AX before divide. <c>AL = AH*imm + AL; AH = 0</c>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 60, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-51")]
        [Cycles(CpuLevel.Intel80186, Reg = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-44, printed as 60(15); iAPX 186 data sheet (210451-002, Dec 1982) page 50")]
        [Cycles(CpuLevel.Intel80286, Reg = 14, Source = "80286 PRM (210498-005, 1987), page B-16")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 19, Source = "80386 PRM (1986), 386INTEL.PT2 line 2763")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), ch26 486prm.txt line 23614; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpAad_D5(ref CpuState8086 cpu)
        {
            byte multiplier = MemoryAccess.FetchByte(ref cpu);
            byte ah = (byte)(cpu.AX >> 8);
            byte al = (byte)(cpu.AX & 0xFF);
            // RCA 2026-05-18: 8088 silicon for AAD treats the final step
            // as a byte ADDITION `AL + (AH*imm)&0xFF`. ALL six arithmetic
            // flags (SF/ZF/PF/AF/CF/OF) reflect that addition. Intel spec
            // marks AF/CF/OF as undefined; SingleStepTests/8088 captures
            // the silicon-observed addition-derived values. Adds ~85 % to
            // D5 pass-rate.
            byte mulLow = (byte)(ah * multiplier);   // low byte of the AH*imm product
            int sum = al + mulLow;
            byte resultAl = (byte)sum;
            cpu.AX = resultAl;          // AH cleared.
            cpu.SF = (resultAl & 0x80) != 0;
            cpu.ZF = resultAl == 0;
            cpu.PF = FlagCompute.ParityLut[resultAl];
            cpu.CF = sum > 0xFF;
            cpu.AF = ((al ^ mulLow ^ resultAl) & 0x10) != 0;
            // OF: signed overflow on the addition (both operands same sign, result opposite).
            cpu.OF = (((al ^ resultAl) & (mulLow ^ resultAl)) & 0x80) != 0;
        }

        // ── 0x27 — DAA ──────────────────────────────────────────────────

        /// <summary><c>0x27</c> — DAA: decimal adjust AL after addition. Two-step adjust per QEMU + AMD D8088 0x9F upper-nibble quirk.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-54")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-66, printed as 4(4); iAPX 186 data sheet (210451-002, Dec 1982) page 49")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-36")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 4369")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25427; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpDaa_27(ref CpuState8086 cpu)
        {
            int oldAl = cpu.AX & 0xFF;
            int al = oldAl;
            bool oldCf = cpu.CF;
            bool oldAf = cpu.AF;

            if ((al & 0x0F) > 9 || oldAf)
            {
                al = (al + 6) & 0xFF;
                cpu.AF = true;
            }
            else
            {
                cpu.AF = false;
            }

            // Second step. The 80286+ use the documented Intel compare
            // (old_AL > 0x99 OR old_CF); the 8086/8088 (AMD D8088) use the
            // AF-dependent 0x9F-boundary quirk.
            bool daaCarryAdjust = cpu.BcdStandardAdjust
                ? (oldAl > 0x99 || oldCf)
                : ((oldAl > 0x99 && !oldAf) || oldAl > 0x9F || oldCf);
            if (daaCarryAdjust)
            {
                al = (al + 0x60) & 0xFF;
                cpu.CF = true;
            }
            else
            {
                cpu.CF = false;
            }

            cpu.AX = (ushort)((cpu.AX & 0xFF00) | (al & 0xFF));
            byte r = (byte)al;
            cpu.SF = (r & 0x80) != 0;
            cpu.ZF = r == 0;
            cpu.PF = FlagCompute.ParityLut[r];
            // RCA 2026-05-18: DAA OF — Intel spec says undefined; real
            // 8088 silicon (per SingleStepTests/8088) sets OF when the
            // adjust pushes a positive AL into negative space (bit 7
            // transitions 0 → 1). Mirrors legacy DAA.cs:108-109.
            cpu.OF = ((oldAl & 0x80) == 0) && ((r & 0x80) != 0);
        }

        // ── 0x2F — DAS ──────────────────────────────────────────────────

        /// <summary><c>0x2F</c> — DAS: decimal adjust AL after subtraction.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-54")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-67, printed as 4(4); iAPX 186 data sheet (210451-002, Dec 1982) page 49")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-37")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 4417")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25482; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpDas_2F(ref CpuState8086 cpu)
        {
            int al = cpu.AX & 0xFF;
            int al1 = al;
            bool oldCf = cpu.CF;
            bool oldAf = cpu.AF;

            bool newAf = false;
            bool newCf = false;

            if ((al & 0x0F) > 9 || oldAf)
            {
                newAf = true;
                // CF from the first step = old_CF OR borrow-out of (AL - 6).
                // The borrow occurs whenever AL < 6. The 80286+ use that
                // straight rule; the 8086/8088 (AMD D8088) gate the AL<6 term
                // on !oldAf (the same quirk family as the second-step compare).
                bool step1Borrow = cpu.BcdStandardAdjust
                    ? (al < 6 || oldCf)
                    : ((al < 6 && !oldAf) || oldCf);
                if (step1Borrow)
                {
                    newCf = true;
                }
                al = (al - 6) & 0xFF;
            }

            // Second step — 80286+ use the documented compare; 8086/8088 quirk.
            bool dasBorrowAdjust = cpu.BcdStandardAdjust
                ? (al1 > 0x99 || oldCf)
                : ((al1 > 0x99 && !oldAf) || al1 > 0x9F || oldCf);
            if (dasBorrowAdjust)
            {
                al = (al - 0x60) & 0xFF;
                newCf = true;
            }

            cpu.AX = (ushort)((cpu.AX & 0xFF00) | (al & 0xFF));
            cpu.AF = newAf;
            cpu.CF = newCf;
            byte r = (byte)al;
            cpu.SF = (r & 0x80) != 0;
            cpu.ZF = r == 0;
            cpu.PF = FlagCompute.ParityLut[r];
            // RCA 2026-05-18: DAS OF — set when the adjust pushes a
            // negative AL into positive space (bit 7 transitions 1 → 0).
            // Mirrors legacy DAS.cs OF rule for the subtraction direction.
            cpu.OF = ((al1 & 0x80) != 0) && ((r & 0x80) == 0);
        }
    }
}
