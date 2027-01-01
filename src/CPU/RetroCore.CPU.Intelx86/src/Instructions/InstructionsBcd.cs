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
    /// BCD / ASCII adjust instructions for the Intel x86 family — AAA, AAS,
    /// AAM, AAD, DAA, DAS. The flags the manuals leave undefined, and the
    /// differences between the processors, are those of the recorded chips of
    /// the SingleStepTests data.
    /// </summary>
    /// <remarks>
    /// <b>Opcode coverage:</b> <c>0x37</c> AAA, <c>0x3F</c> AAS, <c>0xD4</c>
    /// AAM imm8, <c>0xD5</c> AAD imm8, <c>0x27</c> DAA, <c>0x2F</c> DAS.
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x37 — AAA ──────────────────────────────────────────────────

        /// <summary><c>0x37</c> — AAA: ASCII adjust AL after addition. Makes one decimal digit in AL and counts AH up by one on a decimal carry.</summary>
        /// <remarks>
        /// <para>Steps: Intel SDM Vol. 2A, "AAA". If the low four bits of AL are above 9, or AF is set, 6 is added
        /// to AL and 1 to AH, and AF and CF are set; else AF and CF are cleared. Bits 4-7 of AL are then cleared.</para>
        /// <para>80286 and later add 106H to the whole of AX, so a carry out of AL + 6 also goes into AH (SDM:
        /// "AX := AX + 106H"). The 8086 adds to AL and to AH separately and drops that carry (80C186XL User's
        /// Manual, 1995, table C-4: "(AL) + 6", "(AH) + 1"). SingleStepTests 8088, 8086, 80286 and 80386,
        /// file 37, show both.</para>
        /// <para>OF, SF, ZF and PF are undefined in the manuals. In those same files they are always the flags of
        /// the byte addition AL + 6 (AL + 0 when nothing is adjusted), taken before bits 4-7 are cleared.</para>
        /// </remarks>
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
            ushort ax = cpu.AX;
            byte al = (byte)ax;
            bool adjust = (al & 0x0F) > 9 || cpu.AF;

            // The byte addition gives OF, SF, ZF and PF. AF and CF are set below.
            byte sum = FlagCompute.Add8(ref cpu, al, adjust ? (byte)0x06 : (byte)0x00);
            if (adjust)
            {
                ax = cpu.BcdStandardAdjust
                    ? (ushort)(ax + 0x0106)
                    : (ushort)(((ax + 0x0100) & 0xFF00) | sum);
            }

            cpu.AX = (ushort)(ax & 0xFF0F);
            cpu.AF = adjust;
            cpu.CF = adjust;
        }

        // ── 0x3F — AAS ──────────────────────────────────────────────────

        /// <summary><c>0x3F</c> — AAS: ASCII adjust AL after subtraction. Makes one decimal digit in AL and counts AH down by one on a decimal borrow.</summary>
        /// <remarks>
        /// <para>Steps: Intel SDM Vol. 2A, "AAS". If the low four bits of AL are above 9, or AF is set, 6 is taken
        /// from AL and 1 from AH, and AF and CF are set; else AF and CF are cleared. Bits 4-7 of AL are then cleared.</para>
        /// <para>80286 and later take the 6 from the whole of AX, so a borrow out of AL - 6 also goes into AH (SDM:
        /// "AX := AX - 6; AH := AH - 1"). The 8086 takes from AL and from AH separately and drops that borrow
        /// (80C186XL User's Manual, 1995, table C-4: "(AL) - 6", "(AH) - 1"). SingleStepTests 8088, 8086,
        /// 80286 and 80386, file 3F, show both.</para>
        /// <para>OF, SF, ZF and PF are undefined in the manuals. In those same files they are always the flags of
        /// the byte subtraction AL - 6 (AL - 0 when nothing is adjusted), taken before bits 4-7 are cleared.</para>
        /// </remarks>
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
            ushort ax = cpu.AX;
            byte al = (byte)ax;
            bool adjust = (al & 0x0F) > 9 || cpu.AF;

            // The byte subtraction gives OF, SF, ZF and PF. AF and CF are set below.
            byte difference = FlagCompute.Sub8(ref cpu, al, adjust ? (byte)0x06 : (byte)0x00);
            if (adjust)
            {
                ax = cpu.BcdStandardAdjust
                    ? (ushort)(ax - 0x0106)
                    : (ushort)(((ax - 0x0100) & 0xFF00) | difference);
            }

            cpu.AX = (ushort)(ax & 0xFF0F);
            cpu.AF = adjust;
            cpu.CF = adjust;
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

        /// <summary><c>0x27</c> — DAA: decimal adjust AL after addition. Makes two packed decimal digits in AL.</summary>
        /// <remarks>
        /// <para>Steps: Intel SDM Vol. 2A, "DAA". Both tests look at AL and CF as they were before the instruction.
        /// Low digit: if the low four bits of AL are above 9, or AF is set, add 6 and set AF, else clear AF.
        /// High digit: if AL was above 99H, or CF was set, add 60H and set CF, else clear CF.</para>
        /// <para>The 80286, 80386 and i486 manuals test "AL &gt; 9FH" after the 6 is added. That gives another result
        /// for AL = FAH-FFH with CF clear, and there the chips follow the SDM
        /// (SingleStepTests 80286 and 80386, file 27).</para>
        /// <para>8086 and 8088: when AF is set the high digit is adjusted only from AL = A0H, not from 9AH
        /// (SingleStepTests 8088 and 8086, file 27: AL = 9AH-9FH with AF set and CF clear gets only the 6).</para>
        /// <para>SF, ZF and PF follow the result. OF is undefined in the manuals; in all those files it is the
        /// overflow of one byte addition of the whole correction (0, 6, 60H or 66H).</para>
        /// </remarks>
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
            byte al = (byte)cpu.AX;
            bool adjustLow = (al & 0x0F) > 9 || cpu.AF;
            int highLimit = cpu.AF && !cpu.BcdStandardAdjust ? 0x9F : 0x99;
            bool adjustHigh = al > highLimit || cpu.CF;
            byte correction = (byte)((adjustLow ? 0x06 : 0x00) | (adjustHigh ? 0x60 : 0x00));

            // The byte addition gives OF, SF, ZF and PF. AF and CF tell which digits were adjusted.
            byte result = FlagCompute.Add8(ref cpu, al, correction);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | result);
            cpu.AF = adjustLow;
            cpu.CF = adjustHigh;
        }

        // ── 0x2F — DAS ──────────────────────────────────────────────────

        /// <summary><c>0x2F</c> — DAS: decimal adjust AL after subtraction. Makes two packed decimal digits in AL.</summary>
        /// <remarks>
        /// <para>Steps: Intel SDM Vol. 2A, "DAS". Both tests look at AL and CF as they were before the instruction.
        /// Low digit: if the low four bits of AL are above 9, or AF is set, take away 6 and set AF, else clear AF.
        /// High digit: if AL was above 99H, or CF was set, take away 60H and set CF.
        /// CF is also set when taking away the 6 borrows, which is when AL was below 6.</para>
        /// <para>The 80286, 80386 and i486 manuals test "AL &gt; 9FH" after the 6 is taken away. That gives another
        /// result for some values of AL, and there the chips follow the SDM
        /// (SingleStepTests 80286 and 80386, file 2F).</para>
        /// <para>8086 and 8088: when AF is set the high digit is adjusted only from AL = A0H, not from 9AH, and the
        /// borrow of the low digit does not set CF (SingleStepTests 8088 and 8086, file 2F: AL = 9AH-9FH and
        /// AL = 00H-05H, with AF set and CF clear).</para>
        /// <para>SF, ZF and PF follow the result. OF is undefined in the manuals; in all those files it is the
        /// overflow of one byte subtraction of the whole correction (0, 6, 60H or 66H).</para>
        /// </remarks>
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
            byte al = (byte)cpu.AX;
            bool adjustLow = (al & 0x0F) > 9 || cpu.AF;
            int highLimit = cpu.AF && !cpu.BcdStandardAdjust ? 0x9F : 0x99;
            bool adjustHigh = al > highLimit || cpu.CF;
            bool lowBorrow = cpu.BcdStandardAdjust && adjustLow && al < 0x06;
            byte correction = (byte)((adjustLow ? 0x06 : 0x00) | (adjustHigh ? 0x60 : 0x00));

            // The byte subtraction gives OF, SF, ZF and PF. AF and CF tell which digits were adjusted.
            byte result = FlagCompute.Sub8(ref cpu, al, correction);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | result);
            cpu.AF = adjustLow;
            cpu.CF = adjustHigh || lowBorrow;
        }
    }
}
