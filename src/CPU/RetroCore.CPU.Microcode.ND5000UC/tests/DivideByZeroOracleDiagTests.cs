//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// DIAGNOSTIC: asks the real B30 what an integer divide-by-zero leaves in the destination.
    /// </summary>
    /// <remarks>
    /// <para><b>The disagreement this exists to settle</b></para>
    /// The ND-500 conformance corpus and <c>CpuND500</c> disagree on every divide-by-zero row -
    /// 208 of the 266 remaining corpus failures, 78% of the whole gap, all failing identically:
    /// <code>
    ///   corpus row Div_DivByZero_TRAP_64:  bytes FC 4C 00, i1 = 100 in
    ///     expects   i1 = 100 (UNCHANGED),  st = 0x1000 (DZ only),  trap DivisionByZero
    ///     we give   i1 = 0x7F (saturated), st = 0x1080 (DZ + S)
    /// </code>
    ///
    /// <para><b>Why this is NOT a corpus-driven fix</b></para>
    /// <c>Divide.cs</c> saturates DELIBERATELY, and its comment cites the microcode: the integer
    /// divide-by-zero path branches on the dividend sign at <c>@024133</c>, positive going to
    /// <c>@024134</c> (max positive, S=0) and negative to <c>INTDN @024136</c> (most negative,
    /// S=1), with traced results <c>-12/0 -> X1=0x80000000 S=1</c> and <c>+5/0 -> X1=0x7FFFFFFF
    /// S=0</c>, adjudicated 2026-07-26.
    ///
    /// So this is a previously-adjudicated microcode measurement against a corpus expectation, and
    /// patching either one to match the other on the other's say-so would be guessing. The B30 is
    /// the oracle; ask it.
    ///
    /// <para><b>The vectors are chosen so the two answers cannot be confused</b></para>
    /// Dividend <c>0x64</c> is not a saturation value at any width, so "unchanged" and "saturated"
    /// are different numbers. The negative vector is the one the 2026-07-26 note traced, so a
    /// disagreement there contradicts that note directly rather than merely failing to reproduce
    /// it. And a dividend that IS <c>0x7F</c> is included precisely because it is the one value
    /// where the two hypotheses predict the SAME answer - a vector that cannot discriminate, kept
    /// visible so nobody later mistakes it for confirmation.
    ///
    /// <para><b>This test PRINTS, it does not assert.</b></para>
    /// Same reason as the string-flag diagnostic: asserting would bake in whichever answer is
    /// currently believed, and that is the thing in dispute.
    /// </remarks>
    [TestFixture]
    public class DivideByZeroOracleDiagTests
    {
        /// <summary>
        /// Runs one divide-by-zero vector through both engines and prints what each produced.
        /// </summary>
        /// <param name="title">
        /// Vector name, for the report.
        /// </param>
        /// <param name="code">
        /// The instruction bytes, exactly as the corpus stores them.
        /// </param>
        /// <param name="dividend">
        /// The value seeded into I1 before the divide.
        /// </param>
        /// <param name="corpusI1">
        /// What the corpus expects I1 to be afterwards, or -1 when there is no corpus row.
        /// </param>
        private static void Report(string title, byte[] code, uint dividend, long corpusI1)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = dividend;   // X1 == I1: the ND-500 names the X registers "I"

            TestContext.Out.WriteLine($"----- {title} -----");
            TestContext.Out.WriteLine(
                $"  dividend I1 = 0x{dividend:X} / 0"
                + (corpusI1 >= 0 ? $"   corpus expects I1 = 0x{corpusI1:X} (UNCHANGED)" : string.Empty));

            MacroInstructionOracle.Result r;
            try
            {
                r = MacroInstructionOracle.RunBoth(code, seed);
            }
            catch (System.Exception ex)
            {
                // A divide-by-zero RAISES, so an engine may throw rather than retire. That is a
                // result, not a crash to hide - report it and say what it does and does not mean.
                TestContext.Out.WriteLine($"  DID NOT COMPLETE: {ex.GetType().Name}: {ex.Message}");
                TestContext.Out.WriteLine(
                    "  => nothing about the destination can be read from this vector. Fix the "
                    + "harness before drawing any conclusion from its absence.");
                return;
            }

            TestContext.Out.WriteLine(
                $"  MICROWORD (real B30) : I1=0x{r.Micro.X[0]:X8} Z={r.Micro.Zro} S={r.Micro.Sgn} "
                + $"C={r.Micro.Cry} O={r.Micro.Ovfl}");
            TestContext.Out.WriteLine(
                $"  FUNCTIONAL CpuND500  : I1=0x{r.Functional.X[0]:X8} Z={r.Functional.Zro} "
                + $"S={r.Functional.Sgn} C={r.Functional.Cry} O={r.Functional.Ovfl}");

            // Name the two hypotheses explicitly, so the reader is not left to infer which won.
            string verdict = r.Micro.X[0] == dividend
                ? "MICROWORD LEFT THE DESTINATION UNCHANGED - the corpus is right and Divide.cs saturates wrongly"
                : "MICROWORD WROTE A SATURATED VALUE - the 2026-07-26 adjudication holds and the corpus rows are wrong";
            TestContext.Out.WriteLine($"  => {verdict}");
        }

        /// <summary>
        /// Asks the real B30 what a byte-width divide-by-zero leaves behind.
        /// </summary>
        [Test]
        public void DivideByZero_WhatTheRealMicrocodeLeavesInTheDestination()
        {
            // by1 / $0  -  the exact bytes and seed of corpus row Div_DivByZero_TRAP_64.
            byte[] byDivZero = { 252, 76, 0 };

            Report("BY 0x64 / 0  (corpus row Div_DivByZero_TRAP_64)", byDivZero, 0x64, 0x64);

            // The corpus covers a spread of dividends; these two are the interesting ends.
            Report("BY 0x00 / 0  (corpus row Div_DivZeroByZero_TRAP_0)", byDivZero, 0x00, 0x00);
            Report("BY 0xFF / 0  (corpus row Div_DivByZero_Edge14_TRAP_FF)", byDivZero, 0xFF, 0xFF);

            // NEGATIVE dividend - the case the 2026-07-26 note traced as X1=0x80.. S=1. If the
            // microword leaves 0x80 here it confirms that note; if it leaves 0x80 UNCHANGED it
            // proves nothing, which is why it is labelled.
            Report("BY 0xAA / 0  (negative dividend; corpus row Div_DivByZero_Edge12_TRAP_AA)",
                byDivZero, 0xAA, 0xAA);

            // THE VECTOR THAT CANNOT DISCRIMINATE, kept visible on purpose: 0x7F is both the
            // dividend and the positive saturation value, so "unchanged" and "saturated" predict
            // the SAME answer. Do not read this row as confirmation of either.
            Report("BY 0x7F / 0  (CANNOT DISCRIMINATE - 0x7F is also the saturation value)",
                byDivZero, 0x7F, 0x7F);

            Assert.Pass("Diagnostic only - read the printed comparison above.");
        }
    }
}
