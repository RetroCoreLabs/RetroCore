//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// HackerCorp Labs - https://github.com/HackerCorpLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// DIAGNOSTIC: names what the real B30 does with <c>F REM</c> and <c>D REM</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// <c>ARITHMETIC_rem.json</c> is the worst file in the microword-vs-functional sweep -
    /// 0 match, 200 diverge, 280 unsupported - and it was picked as the next target on that
    /// strength. Reading the corpus first changed the question:
    ///  - all 480 vectors are <c>REM BY ZERO</c>. Every single one expects final <c>ST=0x1000</c>
    ///    (bit 12, DZ) and nothing else, so the file has NO coverage of an actual remainder.
    ///  - 256 of the 480 are EXACT duplicates - same bytes, same seed, same RAM, same name. Only
    ///    224 distinct inputs exist, and one of them is repeated 35 times.
    ///  - the split is exactly the bucket split: 280 <c>F REM</c> (0xFE 0x58) all Unsupported,
    ///    200 <c>D REM</c> (0xFE 0x5C) all Diverge.
    /// So "fix ARITHMETIC_rem" would turn 480 rows green while proving ONE behaviour, and would
    /// leave REM itself entirely unmeasured. That is a corpus-generation defect of the same shape
    /// as the SFILLN one in standoff section 129 - the generator varied the instruction and not
    /// the expectation.
    ///
    /// <para><b>What is still a REAL engine finding, and why it needs this test</b></para>
    /// The 280 Unsupported are NOT a missing dispatch entry. Both opcodes are in the generated
    /// map, sourced from the label file:
    /// <code>
    ///     map[65112] = new DispatchEntry(1115, 0, 1);   // 0xFE58  F1 REM  [labe]
    ///     map[65116] = new DispatchEntry(1118, 0, 5);   // 0xFE5C  D1 REM  [labe]
    /// </code>
    /// The routine is therefore REACHED and something inside it throws - which by the standing
    /// rule is an unimplemented microword to IMPLEMENT, not a hole to tolerate. A bucket label
    /// ("Unsupported") does not name the field; this prints the exception the microword CPU
    /// actually raises, and for D REM prints where the two engines part company.
    ///
    /// <para><b>Deliberately a printer, not an assertion</b></para>
    /// Asserting a REM result needs an adjudicated answer, and the corpus cannot supply one -
    /// it only ever divides by zero. This names the defect so the fix has a target.
    /// </remarks>
    [TestFixture]
    public class RemOracleDiagTests
    {
        /// <summary>
        /// <c>F REM B.100, B.200, B.300</c> - the exact bytes of the first corpus vector.
        /// </summary>
        private static readonly byte[] FloatRem = { 254, 88, 89, 114, 194, 1, 44 };

        /// <summary>
        /// <c>D REM</c> - same operand shape, the 0x5C sub-opcode.
        /// </summary>
        private static readonly byte[] DoubleRem = { 254, 92, 89, 114, 194, 1, 44 };

        /// <summary>
        /// Runs one REM through both engines and prints whatever happens.
        /// </summary>
        /// <param name="title">
        /// Vector name, for the report.
        /// </param>
        /// <param name="code">
        /// The instruction bytes, exactly as the corpus stores them.
        /// </param>
        private static void Report(string title, byte[] code)
        {
            // A1 = 1.0f, matching the corpus seed. The divisor operands are unseeded memory, so
            // they are ZERO - which is the whole (and only) case the corpus covers.
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            seed.A[0] = 1065353216;

            TestContext.Out.WriteLine($"----- {title} -----");
            TestContext.Out.WriteLine("  corpus expects final ST=0x1000 (bit 12 = DZ) for ALL 480 vectors");

            MacroInstructionOracle.Result r;
            try
            {
                r = MacroInstructionOracle.RunBoth(code, seed, 8192, null, null);
            }
            catch (System.Exception ex)
            {
                // THIS is the line worth having. The sweep collapses every throw into the single
                // word "Unsupported"; the exception text names the microword field that is missing.
                TestContext.Out.WriteLine($"  THREW: {ex.GetType().Name}: {ex.Message}");
                return;
            }

            // NOTE: MacroOracleState carries Zro/Sgn/Cry/Ovfl/K and NO DZ flag - so the ONE thing
            // the corpus asserts for all 480 rows (ST bit 12, divide-by-zero) is not even in the
            // oracle's comparison set. Another reason this file cannot adjudicate itself.
            TestContext.Out.WriteLine(
                $"  MICROWORD Z={r.Micro.Zro} S={r.Micro.Sgn} C={r.Micro.Cry} O={r.Micro.Ovfl} K={r.Micro.K}");
            TestContext.Out.WriteLine(
                $"  FUNCTIONAL Z={r.Functional.Zro} S={r.Functional.Sgn} C={r.Functional.Cry} "
                + $"O={r.Functional.Ovfl} K={r.Functional.K}");
            TestContext.Out.WriteLine(string.IsNullOrEmpty(r.Diff)
                ? "  ENGINES AGREE - so a corpus row that fails here is the corpus, not the engines."
                : "  ENGINES DISAGREE:\n" + r.Diff);
        }

        /// <summary>
        /// Asks the real B30 what REM does at float and double width.
        /// </summary>
        [Test]
        public void Rem_WhatTheRealMicrocodeDoes()
        {
            Report("F REM (0xFE58 - all 280 corpus rows are Unsupported)", FloatRem);
            Report("D REM (0xFE5C - all 200 corpus rows Diverge)", DoubleRem);

            Assert.Pass("Diagnostic only - read the printed comparison above.");
        }
    }
}
