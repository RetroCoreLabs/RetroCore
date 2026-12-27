//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// POLY (176340B+ = 0xFCE0+) through the real carved entry 000244B - the first
    /// instruction whose OPERAND LIST HAS A RUN-TIME LENGTH.
    ///
    /// <para><c>tn POLY &lt;x&gt;,&lt;m&gt;,&lt;c(m)&gt;...&lt;c(0)&gt;</c> (ND-05.009.4
    /// ch.12) carries m+1 coefficients after the degree, so the number of operands is not
    /// known until the second one has been read. The microcode reads it exactly that way:</para>
    /// <code>
    /// 000244B  D,AM#20 ORB JMP 002027 PRF,PCONT              ; x
    /// 002027B  D,LC ORB TYP,BY SET COND,CONOP                ; the DEGREE, a BYTE, into LC
    /// 002030B  ALU,FZRO D,AM#30 SET COND,LCZ C,SEQ T,NEXT F,JMP 002352
    ///                                                        ; acc := 0.0; and CONOP guards
    ///                                                        ; the degree - a NON-constant
    ///                                                        ; degree leaves for 002352B
    /// 002033B  C,SEQ T,JMP F,NEXT 002040 PRF,PCONT           ; LCZ picks the single-
    ///                                                        ; coefficient arm
    /// 002034B  C,SEQ T,JSR F,NEXT 002045 PRF,FADC            ; the per-coefficient step
    /// 002035B  A,AM#30 D,AM#30 ORB TYP,F ... EX,SUM          ; += c(i)
    /// 002036B  LCDECR SET COND,LCZ                           ; loop while elements remain
    /// 002037B  A,AM#20 B,AM#30 D,AM#30 ... EX,MUL            ; *= x   (Horner)
    /// 002041B  ORB ORD TYP,F ... ST,SAVA                     ; deliver the result
    /// </code>
    ///
    /// <para><b>THE DEGREE MUST BE A CONSTANT.</b> 002030B tests <c>COND,CONOP</c> - "next
    /// operand is a constant" - and branches to 002352B when it is not, so the hardware
    /// treats a non-constant degree as an illegal operand rather than reading it from
    /// memory. The engine mirrors that: only a constant extends the operand list.</para>
    ///
    /// <para><b>Why the golden corpus cannot judge this instruction.</b> All 48
    /// <c>FLOAT_MATH_poly.json</c> vectors encode the degree as <c>C4 00 00 00 00</c>, and
    /// address code 0xC4 is ABSOLUTE (see DecodeGeneralOperand's table) - an absolute
    /// memory operand at address 0, not the constant 0. The functional lane reads
    /// <c>Operands[1].ConstantValue</c> from it regardless and gets 0, so it computes a
    /// polynomial; the microcode correctly refuses. The corpus generator needs fixing
    /// before those vectors mean anything - see the plan's T3 notes.</para>
    ///
    /// <para><b>What these cases check.</b> Each uses a REAL short constant for the degree
    /// (address codes 0x00-0x3F are short sign-extended constants) and varies it, so the
    /// three instructions have DIFFERENT LENGTHS. If the engine decoded a fixed operand
    /// count, the instruction would end at the wrong byte and the final PC - which the
    /// oracle compares - would disagree. The coefficients are seeded zero so the
    /// comparison is about the operand walk and the loop count, not float formatting.</para>
    /// </summary>
    [TestFixture]
    public sealed class PolyOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// F1 POLY with degree 0, 1 and 2 - one, two and three coefficients, so one, two
        /// and three operand slots after the degree and three different instruction lengths.
        /// </summary>
        [Test]
        public void Oracle_Poly_RunTimeLengthOperandList()
        {
            var tally = new OracleRunner.Tally("poly (176340B -> 244B)");

            // degree 0 -> exactly ONE coefficient, the LCZ arm at 002040B/002041B.
            tally.Count("F1 POLY x,0,c0 (single coefficient, LCZ arm)",
                RunPoly(0, 1));

            // degree 1 -> TWO coefficients, so one pass of the Horner loop.
            tally.Count("F1 POLY x,1,c1,c0 (one loop pass)",
                RunPoly(1, 2));

            // degree 2 -> THREE coefficients, two passes. A fixed-count decoder would end
            // the instruction five bytes early here.
            tally.Count("F1 POLY x,2,c2,c1,c0 (two loop passes)",
                RunPoly(2, 3));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// Builds `F1 POLY &lt;abs x&gt;,&lt;short const degree&gt;,&lt;abs c&gt;...` and runs
        /// it on both engines. Absolute operands (address code 0xC4 + a 4-byte address) keep
        /// the encoding obvious; the degree is a short constant, which is what the microcode
        /// insists on.
        /// </summary>
        private static OracleRunner.Result RunPoly(byte degree, int coeffCount)
        {
            var code = new System.Collections.Generic.List<byte> { 0xFC, 0xE0 };

            // operand 0: x, absolute 06090H
            code.Add(0xC4); code.Add(0x00); code.Add(0x00); code.Add(0x60); code.Add(0x90);
            // operand 1: the DEGREE as a short constant (0x00-0x3F)
            code.Add(degree);
            // operands 2..: the coefficients, absolute 060A0H upward, 4 bytes apart
            var seedMem = new System.Collections.Generic.List<OracleRunner.MemCell>
            {
                new OracleRunner.MemCell(0x6090, 4, 0),          // x = 0.0
            };
            for (int i = 0; i < coeffCount; i++)
            {
                uint addr = (uint)(0x60A0 + i * 4);
                code.Add(0xC4);
                code.Add((byte)(addr >> 24)); code.Add((byte)(addr >> 16));
                code.Add((byte)(addr >> 8)); code.Add((byte)addr);
                seedMem.Add(new OracleRunner.MemCell(addr, 4, 0));   // c(i) = 0.0
            }

            OracleState seed = new OracleState { B = BaseB, R = BaseR };
            return OracleRunner.RunBoth(code.ToArray(), seed, seedMem.ToArray(), null,
                null, true, 1, 1, false, null, null, 4096);
        }
    }
}
