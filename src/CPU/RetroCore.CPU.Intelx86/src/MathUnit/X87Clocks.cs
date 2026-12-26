//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86.MathUnit
{
    /// <summary>
    /// The clocks each floating-point instruction takes on the i486 DX.
    /// </summary>
    /// <remarks>
    /// <para>Source: Intel486 Microprocessor Family Programmer's Reference Manual (1992),
    /// chapter 26 instruction pages and Table 10.3 "Floating Point Clock Count Summary" (pages
    /// E-16 to E-20); the same table is in the i486 DX data sheet (October 1992). The counts are
    /// the cache-hit counts; the cache is not modelled (Nuget/BUGS.md, "Intel x86, instruction
    /// fetch, bus wait states and the 486 cache are not modelled"), so the miss penalty and the
    /// overlap with integer instructions are not charged.</para>
    /// <para>Where Intel prints a typical count with a range, as "10 (8-20)", the LOW END of the
    /// range is charged, the rule the integer instructions of this CPU follow (see the WAIT
    /// handler). Where the summary table and the instruction page disagree (FIDIV/FIDIVR: 87 and
    /// 85.5 in the table, 73 on the page) the instruction page is used. Not charged: note 7's
    /// extra clocks for FSIN/FCOS/FSINCOS/FPTAN above pi/4 are charged by the caller
    /// (<see cref="ReductionExtra"/>); note 1/2's "27/26 if the operand is 0" for FST m32/m64 is
    /// not modelled (it does not say which form takes which).</para>
    /// </remarks>
    internal static class X87Clocks
    {
        /// <summary>FLD m32real and m64real: 3.</summary>
        internal const int FldReal = 3;

        /// <summary>FLD m80real: 6.</summary>
        internal const int FldExtended = 6;

        /// <summary>FLD ST(i): 4.</summary>
        internal const int FldRegister = 4;

        /// <summary>FBLD: 75 (70-103).</summary>
        internal const int Fbld = 70;

        /// <summary>FST/FSTP ST(i): 3.</summary>
        internal const int FstRegister = 3;

        /// <summary>FSTP m80real: 6.</summary>
        internal const int FstpExtended = 6;

        /// <summary>FBSTP: 175 (172-176).</summary>
        internal const int Fbstp = 172;

        /// <summary>FXCH: 4.</summary>
        internal const int Fxch = 4;

        /// <summary>FCOM/FCOMP/FUCOM/FUCOMP/FTST and the memory forms: 4; FCOMPP and FUCOMPP: 5 (4 charged).</summary>
        internal const int Compare = 4;

        /// <summary>FICOM/FICOMP m16 18 (16-20), m32 16.5 (15-17): 15.</summary>
        internal const int CompareInteger = 15;

        /// <summary>FXAM: 8.</summary>
        internal const int Fxam = 8;

        /// <summary>FLDZ and FLD1: 4.</summary>
        internal const int FldOneZero = 4;

        /// <summary>FLDPI, FLDL2T, FLDL2E, FLDLG2, FLDLN2: 8.</summary>
        internal const int FldConstant = 8;

        /// <summary>FSQRT: 85.5 (83-87).</summary>
        internal const int Fsqrt = 83;

        /// <summary>FSCALE: 31 (30-32).</summary>
        internal const int Fscale = 30;

        /// <summary>FXTRACT: 19 (16-20).</summary>
        internal const int Fxtract = 16;

        /// <summary>FRNDINT: 29.1 (21-30).</summary>
        internal const int Frndint = 21;

        /// <summary>FPREM: 84 (70-138); FPREM1 94.5 (72-167) - 70 charged for both.</summary>
        internal const int Fprem = 70;

        /// <summary>FABS: 3.</summary>
        internal const int Fabs = 3;

        /// <summary>FCHS: 6.</summary>
        internal const int Fchs = 6;

        /// <summary>FSIN and FCOS: 241 (193-279).</summary>
        internal const int Fsin = 193;

        /// <summary>FSINCOS: 291 (243-329).</summary>
        internal const int Fsincos = 243;

        /// <summary>FPTAN: 244 (200-273).</summary>
        internal const int Fptan = 200;

        /// <summary>FPATAN: 289 (218-303).</summary>
        internal const int Fpatan = 218;

        /// <summary>F2XM1: 242 (140-279).</summary>
        internal const int F2xm1 = 140;

        /// <summary>FYL2X: 311 (196-329).</summary>
        internal const int Fyl2x = 196;

        /// <summary>FYL2XP1: 313 (171-326).</summary>
        internal const int Fyl2xp1 = 171;

        /// <summary>FINIT: 17.</summary>
        internal const int Finit = 17;

        /// <summary>FCLEX: 7.</summary>
        internal const int Fclex = 7;

        /// <summary>FSTSW AX and m16: 3.</summary>
        internal const int Fstsw = 3;

        /// <summary>FSTCW: 3.</summary>
        internal const int Fstcw = 3;

        /// <summary>FLDCW: 4.</summary>
        internal const int Fldcw = 4;

        /// <summary>FSTENV in protected mode: 56.</summary>
        internal const int Fstenv = 56;

        /// <summary>FSTENV in real and virtual-8086 mode: 67.</summary>
        internal const int FstenvReal = 67;

        /// <summary>FLDENV in protected mode: 34.</summary>
        internal const int Fldenv = 34;

        /// <summary>FLDENV in real and virtual-8086 mode: 44.</summary>
        internal const int FldenvReal = 44;

        /// <summary>FSAVE in protected mode: 143.</summary>
        internal const int Fsave = 143;

        /// <summary>FSAVE in real and virtual-8086 mode: 154.</summary>
        internal const int FsaveReal = 154;

        /// <summary>FRSTOR in protected mode: 120.</summary>
        internal const int Frstor = 120;

        /// <summary>FRSTOR in real and virtual-8086 mode: 131.</summary>
        internal const int FrstorReal = 131;

        /// <summary>FINCSTP, FDECSTP: 3.</summary>
        internal const int Fincstp = 3;

        /// <summary>FFREE: 3.</summary>
        internal const int Ffree = 3;

        /// <summary>FNOP: 3 (also charged for FENI, FDISI and FSETPM, which the manual does not time).</summary>
        internal const int Fnop = 3;

        /// <summary>
        /// The clocks of FADD, FSUB(R), FMUL and FDIV(R) with a register or a memory real operand.
        /// </summary>
        /// <param name="reg">
        /// The ModR/M reg field: 0 add, 1 multiply, 4/5 subtract, 6/7 divide.
        /// </param>
        /// <param name="operandBytes">
        /// 0 for a register operand, 4 for m32real, 8 for m64real.
        /// </param>
        /// <param name="precisionControl">
        /// The control word's PC field (bits 8-9).
        /// </param>
        /// <returns>
        /// FADD/FSUB/FSUBR 10 (8-20) in every form: 8. FMUL m32 11, m64 14, register 16.
        /// FDIV/FDIVR 73, less 36 with PC = 24 bits and less 11 with PC = 53 bits (note 3).
        /// </returns>
        internal static int ForArith(int reg, int operandBytes, int precisionControl)
        {
            switch (reg)
            {
                case 1:
                    return operandBytes == 4 ? 11 : (operandBytes == 8 ? 14 : 16);
                case 6:
                case 7:
                    return 73 - (precisionControl == 0 ? 36 : (precisionControl == 2 ? 11 : 0));
                default:
                    return 8;
            }
        }

        /// <summary>
        /// The clocks of FIADD, FISUB(R), FIMUL and FIDIV(R).
        /// </summary>
        /// <param name="reg">
        /// The ModR/M reg field.
        /// </param>
        /// <param name="operandBytes">
        /// 2 for m16int, 4 for m32int.
        /// </param>
        /// <returns>
        /// FIADD/FISUB/FISUBR m16 24 (20-35), m32 22.5 (19-32); FIMUL m16 25 (23-27),
        /// m32 23.5 (22-24); FIDIV/FIDIVR 73 (instruction page).
        /// </returns>
        internal static int ForIntegerArith(int reg, int operandBytes)
        {
            switch (reg)
            {
                case 1:
                    return operandBytes == 2 ? 23 : 22;
                case 6:
                case 7:
                    return 73;
                default:
                    return operandBytes == 2 ? 20 : 19;
            }
        }

        /// <summary>
        /// FILD by operand size: m16int 13, m32int 9, m64int 10 (low ends).
        /// </summary>
        /// <param name="operandBytes">
        /// 2, 4 or 8.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int FildFor(int operandBytes)
        {
            return operandBytes == 2 ? 13 : (operandBytes == 4 ? 9 : 10);
        }

        /// <summary>
        /// FST/FSTP m32real 7, m64real 8.
        /// </summary>
        /// <param name="eightBytes">
        /// True for m64real.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int FstRealFor(bool eightBytes)
        {
            return eightBytes ? 8 : 7;
        }

        /// <summary>
        /// FIST m32 28, FIST m16 and FISTP of every size 29 (low ends).
        /// </summary>
        /// <param name="operandBytes">
        /// 2, 4 or 8.
        /// </param>
        /// <param name="pop">
        /// True for FISTP.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int FistFor(int operandBytes, bool pop)
        {
            return !pop && operandBytes == 4 ? 28 : 29;
        }

        /// <summary>
        /// Picks the real-mode or protected-mode count of FSTENV, FLDENV, FSAVE and FRSTOR.
        /// </summary>
        /// <param name="protectedMode">
        /// True in protected mode (not virtual-8086).
        /// </param>
        /// <param name="realCount">
        /// The count in real and virtual-8086 mode.
        /// </param>
        /// <param name="protectedCount">
        /// The count in protected mode.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int ForMode(bool protectedMode, int realCount, int protectedCount)
        {
            return protectedMode ? protectedCount : realCount;
        }

        /// <summary>
        /// Note 7 of Table 10.3: FSIN, FCOS, FSINCOS and FPTAN take n more clocks when |operand|
        /// is above pi/4, n = |operand| / (pi/4).
        /// </summary>
        /// <param name="eighthTurns">
        /// The whole number of pi/4 in |operand|.
        /// </param>
        /// <returns>
        /// The extra clocks.
        /// </returns>
        internal static int ReductionExtra(long eighthTurns)
        {
            return eighthTurns > int.MaxValue / 2 ? int.MaxValue / 2 : (int)eighthTurns;
        }
    }
}
