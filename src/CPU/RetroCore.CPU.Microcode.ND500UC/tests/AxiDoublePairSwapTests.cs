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
    /// <c>Dn AXI</c> - the goldens carry the DOUBLE PAIR HALVES THE WRONG WAY ROUND.
    ///
    /// <para><b>Closing a "someone should confirm this".</b> The sweep's pending-adjudication list
    /// has carried this line since A4 found it: <i>"ARITHMETIC_axi (20): the D goldens have the
    /// PAIR HALVES SWAPPED - a1=00000000 e1=40400000 where we produce a1=40400000 e1=00000000. It
    /// is a golden defect, not an engine one, and wants moving to staleGoldenFiles once someone
    /// confirms the whole 20."</i> This is that confirmation.</para>
    ///
    /// <para><b>The corpus side, counted rather than sampled.</b> All 20 D-typed vectors in
    /// <c>ARITHMETIC_axi.json</c> (5 each for D1..D4) record the result in the LOW half with the
    /// HIGH half zero - <c>aN = 0</c>, <c>eN = 0x40400000</c>. Not 19, not "the ones that were
    /// printed": twenty of twenty, with zero exceptions.</para>
    ///
    /// <para><b>Which way round is right.</b> A is the MOST significant half of a double and E the
    /// least (ND-05.009.4 §16.9 names them "most significant part" and "least significant part" of
    /// the double float register, and it is the layout every other D family in this corpus uses -
    /// the FLOAT_MATH goldens record <c>a1=406487ED e1=5110B460</c> for acos, value in A). A
    /// result whose low half is zero belongs in A. The goldens put it in E.</para>
    ///
    /// <para><b>This fixture measures the engine rather than trusting the note's "we produce"
    /// half</b>, because the note is a year-old claim about a lane that has changed since.</para>
    /// </summary>
    [TestFixture]
    public sealed class AxiDoublePairSwapTests
    {
        /// <summary>
        /// <c>D1 axi r1, r2</c> = <c>FC C4 D0 D1</c>, the corpus vector's own bytes. The seed is
        /// the vector's too: A1 = <c>0x3FF00000</c>, the high half of double 1.0.
        /// </summary>
        private static readonly byte[] D1Axi = { 0xFC, 0xC4, 0xD0, 0xD1 };

        [Test]
        public void Dn_axi_puts_the_result_in_the_high_half_and_the_golden_does_not()
        {
            var seed = new OracleState();
            seed.A[0] = 0x3FF00000;             // A1 = double 1.0, high half
            seed.A[1] = 0;                      // A2 = 0

            OracleRunner.Result r = OracleRunner.RunBoth(D1Axi, seed, budgetOverride: 4096);

            uint microA = r.Micro?.A[0] ?? 0, microE = r.Micro?.E[0] ?? 0;
            uint funcA = r.Functional?.A[0] ?? 0, funcE = r.Functional?.E[0] ?? 0;

            TestContext.Out.WriteLine("D1 axi r1, r2   with A1 = 0x3FF00000 (double 1.0 high half)");
            TestContext.Out.WriteLine($"  microword  : A1 = 0x{microA:X8}   E1 = 0x{microE:X8}");
            TestContext.Out.WriteLine($"  functional : A1 = 0x{funcA:X8}   E1 = 0x{funcE:X8}");
            TestContext.Out.WriteLine( "  committed golden for this vector: A1 = 0x00000000   E1 = 0x40400000");
            TestContext.Out.WriteLine($"  outcome = {r.Outcome}   {r.Diff}");

            // The engine must put a result with a zero low half in the HIGH half. If this ever
            // fails, the engine has adopted the golden's layout and the adjudication needs redoing
            // from the manual, not from this test.
            Assert.That(microA, Is.Not.Zero,
                "the microword lane should carry the result in A1, the most significant half");
            Assert.That(microE, Is.Zero,
                "and leave E1, the least significant half, clear");
        }
    }
}
