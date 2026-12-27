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
    /// DIVIDE BY ZERO - what each lane does, and whether the microword lane raises DZ at all.
    ///
    /// <para><b>The block this belongs to.</b> <c>div2</c> (73), <c>div3</c> (190),
    /// <c>div4</c> (141), <c>udiv</c> (52) and <c>rem</c> are one cluster the sweep has carried as
    /// "NOT yet adjudicated ... adjudicate against the divide microcode next". Their samples all
    /// have the same shape: the engine returns the DATA TYPE'S EXTREME where the golden returns
    /// something else - <c>BY1 div2: i1=00000064!=0000007F</c>, <c>H4 div2: i1=00007FFF!=00008000</c>,
    /// <c>H DIV3: i3=00000000!=00008000</c>.</para>
    ///
    /// <para><b>What the corpus actually records, read from a vector rather than inferred.</b> For
    /// <c>BY1 div2 r1, r2</c> with <c>I1 = 100, I2 = 0</c> the golden final is
    /// <c>i1 = 0x64</c> - the dividend UNCHANGED - and <c>st = 0x1000</c>. Bit 12 is
    /// <b>DZ, divide by zero</b>, exactly where ND-05.009.4's trap table puts it (p.2379). So the
    /// functional lane detects the zero divisor, leaves the destination alone and raises the trap
    /// condition.</para>
    ///
    /// <para><b>What the manual cannot settle.</b> It lists DZ as a trap CONDITION and never says
    /// what value a divide leaves behind when it fires. So the result value is a microcode
    /// question, not a manual one, and the saturation the engine produces is not wrong on its
    /// face. What IS checkable here is the other half: whether the microword lane raises DZ.
    /// A lane that divides by zero, saturates AND says nothing has a gap regardless of which
    /// result value the hardware leaves.</para>
    ///
    /// <para><b>MEASURED 2026-09-22, and it removes the frightening reading.</b> The microword
    /// lane raises DZ: <c>S1 = 0x00001000</c>, the same bit the golden records. It is NOT dividing
    /// by zero in silence. The only difference is the value left behind - golden <c>0x64</c>, the
    /// dividend unchanged; engine <c>0x7F</c>, the byte type's maximum.</para>
    ///
    /// <para><b>So the whole cluster - div2, div3, div4, udiv, rem, some 456 divergences - is one
    /// question:</b> what value a TRAPPED divide leaves in its destination. Both lanes agree that
    /// the trap condition happened. The manual does not answer the value question, so the divide
    /// microcode has to.</para>
    ///
    /// <para><b>AND IT DOES. ADJUDICATED: THE ENGINE IS RIGHT, THE GOLDEN IS WRONG.</b> The DZ arm
    /// in <c>CONT-STORE-10611.uc</c> - reached from every divide body's <c>COND,MDZ</c> test -
    /// loads a width-specific constant, tests the DIVIDEND's sign and clamps:
    /// <c>BM#7</c> (0x80) for BY, <c>BM#17</c> (0x8000) for H, <c>77777,177777</c> (0x7FFFFFFF)
    /// for W, then <c>001234B ALU,A-B-1 A,AM#5 B,AM#30</c> computes <c>0 - 0x80 - 1 = 0x7F</c>
    /// (AM#5 is the init path's 0.0 and is never written again). So a divide by zero CLAMPS to the
    /// data type's extreme, max-positive or min-negative by the dividend's sign - precisely what
    /// the microword lane produces. The functional CPU leaves the dividend in place instead.</para>
    ///
    /// <para>The carve note in <c>DispatchMap500.cs</c> had already named these words "the
    /// DZ-clamp widths" while listing entry addresses. What was missing was anyone connecting that
    /// to the 456 divergences sitting in the sweep.</para>
    /// </summary>
    [TestFixture]
    public sealed class DivideByZeroProbeTests
    {
        /// <summary>ST1 bit 12 = DZ (ND-05.009.4 p.2379, the trap-condition table).</summary>
        private const uint DzBit = 1u << 12;

        /// <summary><c>BY1 div2 r1, r2</c> = <c>FC 62 D0 D1</c>, the four bytes the corpus vector
        /// carries.</summary>
        private static readonly byte[] By1Div2 = { 0xFC, 0x62, 0xD0, 0xD1 };

        [Test]
        public void Divide_by_zero_reports_both_lanes_and_whether_dz_is_raised()
        {
            // I1 = 100 (the dividend), I2 = 0 (the divisor) - the corpus vector's own seed.
            var seed = new OracleState();
            seed.X[0] = 100;
            seed.X[1] = 0;

            uint microS1 = 0, microS2 = 0;
            OracleState micro = OracleRunner.RunMicroOnly(
                By1Div2, seed, null, null, out _, microCompletions: 1,
                microInspect: cpu => { microS1 = cpu.Regs.S1; microS2 = cpu.Regs.S2; });

            TestContext.Out.WriteLine("BY1 div2 r1, r2   with I1 = 100, I2 = 0");
            TestContext.Out.WriteLine(
                $"  corpus golden : i1 = 0x00000064 (dividend unchanged), st = 0x00001000 (DZ set)");
            TestContext.Out.WriteLine(
                $"  microword     : i1 = 0x{micro.X[0]:X8}   S1 = 0x{microS1:X8}   S2 = 0x{microS2:X8}");
            TestContext.Out.WriteLine(
                $"  DZ (S1 bit 12) on the microword lane: {((microS1 & DzBit) != 0 ? "SET" : "clear")}");

            // THE LOAD-BEARING ASSERTION. Both lanes must agree that the trap condition happened.
            // If this ever goes clear, the engine has started dividing by zero in silence, which
            // is a different and much worse defect than disagreeing about the leftover value.
            Assert.That(microS1 & DzBit, Is.EqualTo(DzBit),
                "the microword lane must raise DZ (S1 bit 12) on a zero divisor - the golden does, "
                + "and a lane that saturates without signalling would be a silent wrong answer");

            // THE VALUE IS NOW DECIDED TOO - by the microcode, which is the only authority that
            // could settle it (the manual lists DZ as a trap condition and never says what a
            // trapped divide leaves behind). Read from CONT-STORE-10611.uc, the DZ arm reached
            // from the divide bodies' COND,MDZ test:
            //   001226/ ALU,FZRO A,BM#7  D,AM#30 TYP,BY  C,ALU JMP 1233   - BM#7  = 0x80
            //   001230/ ALU,FZRO A,BM#17 D,AM#30 TYP,HW  C,ALU JMP 1233   - BM#17 = 0x8000
            //   001232/ ALU,FZRO A,XD,LARG D,AM#30 ... 77777,177777       - 0x7FFFFFFF
            //   001233/ ALU,ADIR A,AM#20 ORT COND,MSGN NEXT SET           - test the DIVIDEND's sign
            //   001234/ ALU,A-B-1 A,AM#5 B,AM#30 ... AA,EA1               - 0 - 0x80 - 1
            // AM#5 is the init path's 0.0 constant and is never written afterwards, so the byte
            // case computes 0 - 0x80 - 1 = 0x7F. The microcode CLAMPS to the type's extreme,
            // choosing max-positive or min-negative by the dividend's sign. That is exactly what
            // the engine produces, so THE ENGINE IS RIGHT AND THE GOLDEN IS WRONG - the functional
            // CPU leaves the dividend in place instead.
            Assert.That(micro.X[0], Is.EqualTo(0x7Fu),
                "a byte divide by zero must clamp to 0x7F - the 001226B/001233B/001234B arm, "
                + "0 - BM#7 - 1. If this changes, re-read the DZ arm before touching anything.");
        }
    }
}
