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
    /// DIAGNOSTIC: runs the two conformance vectors that disagree about the string-instruction Z flag
    /// through BOTH engines and reports what each produces.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists: measure, do not derive</b></para>
    /// The corpus and the functional core disagree on Z for byte-width SCHPAR and SSKIP, and BOTH the
    /// positive and the negative vector fail for each - the signature of a genuine divergence rather
    /// than a reading error. Four successive attempts to settle it by STATIC microcode decoding each
    /// produced a different answer:
    ///  - the terminations are <c>ALU,FZRO</c> + <c>ST,SAVA</c>, so Z=1 always.
    ///  - withdrawn, because SCHPAR reports a parity result in Z.
    ///  - restored, because ND-05.022.1's <c>H ADD2</c> example proves ST,SAVA takes the CURRENT
    ///    word's ALU result, with no lag.
    ///  - premise broken: <c>0o10364</c> jumps back to <c>0o10361</c>, so it is a LOOP BODY, not one
    ///    of four straight-line terminations.
    ///
    /// Four revisions on one question is the signal to stop deriving. The microword
    /// <see cref="CpuND5000UC"/> executes the real MICRO-5800-B30 store, so it can simply be ASKED -
    /// the same way the single-float -0.0 question was finally settled.
    ///
    /// <para><b>This test PRINTS, it does not assert</b></para>
    /// Asserting would bake in whichever answer we currently believe, and that belief has changed four
    /// times. It reports both engines' Z and the corpus expectation side by side so a person can
    /// adjudicate from evidence.
    /// </remarks>
    [TestFixture]
    public class StringFlagTraceDiagTests
    {
        /// <summary>
        /// SCHPAR vector: descriptor at 0x2000 with 4 elements, buffer 0x2100 = "A B C D".
        /// Corpus index 36304, expects i1=4 and st=0 (Z=0). Our functional core returns st=32 (Z=1).
        /// </summary>
        private static readonly int[][] SchparRam =
        {
            new[] { 8192, 0 }, new[] { 8193, 0 }, new[] { 8194, 0 }, new[] { 8195, 4 },
            new[] { 8196, 0 }, new[] { 8197, 0 }, new[] { 8198, 33 }, new[] { 8199, 0 },
            new[] { 8448, 65 }, new[] { 8449, 66 }, new[] { 8450, 67 }, new[] { 8451, 68 },
        };

        /// <summary>
        /// SSKIP vector: descriptor at 0x2000 with 8 elements, buffer 0x2100 = "A A A B C D E F".
        /// Corpus index 36356, expects i1=3 and st=32 (Z=1). Our functional core returns Z=0.
        /// </summary>
        private static readonly int[][] SskipRam =
        {
            new[] { 8192, 0 }, new[] { 8193, 0 }, new[] { 8194, 0 }, new[] { 8195, 8 },
            new[] { 8196, 0 }, new[] { 8197, 0 }, new[] { 8198, 33 }, new[] { 8199, 0 },
            new[] { 8448, 65 }, new[] { 8449, 65 }, new[] { 8450, 65 }, new[] { 8451, 66 },
            new[] { 8452, 67 }, new[] { 8453, 68 }, new[] { 8454, 69 }, new[] { 8455, 70 },
        };


        /// <summary>
        /// SSKIP probe: EVERY element matches, so the scan runs off the end of the string.
        /// </summary>
        /// <remarks>
        /// Descriptor at 0x2000, 4 elements, buffer 0x2100 = "A A A A", test = 'A'. The manual's
        /// terminating conditions call this "source empty" and give it Z=1.
        /// </remarks>
        private static readonly int[][] SskipAllMatchRam =
        {
            new[] { 8192, 0 }, new[] { 8193, 0 }, new[] { 8194, 0 }, new[] { 8195, 4 },
            new[] { 8196, 0 }, new[] { 8197, 0 }, new[] { 8198, 33 }, new[] { 8199, 0 },
            new[] { 8448, 65 }, new[] { 8449, 65 }, new[] { 8450, 65 }, new[] { 8451, 65 },
        };

        /// <summary>
        /// SSKIP probe: the FIRST element already differs, so nothing is skipped at all.
        /// </summary>
        /// <remarks>
        /// Descriptor at 0x2000, 4 elements, buffer 0x2100 = "B C D E", test = 'A'. The manual
        /// calls this "different element" and gives it Z=0.
        /// </remarks>
        private static readonly int[][] SskipNoneMatchRam =
        {
            new[] { 8192, 0 }, new[] { 8193, 0 }, new[] { 8194, 0 }, new[] { 8195, 4 },
            new[] { 8196, 0 }, new[] { 8197, 0 }, new[] { 8198, 33 }, new[] { 8199, 0 },
            new[] { 8448, 66 }, new[] { 8449, 67 }, new[] { 8450, 68 }, new[] { 8451, 69 },
        };

        /// <summary>
        /// Turns a vector's byte-wise RAM seed into the oracle's memory-cell list.
        /// </summary>
        /// <param name="ram">Address/value pairs, one byte each, exactly as the corpus stores them.</param>
        /// <returns>One single-byte cell per entry.</returns>
        private static MacroInstructionOracle.MemCell[] Cells(int[][] ram)
        {
            MacroInstructionOracle.MemCell[] cells = new MacroInstructionOracle.MemCell[ram.Length];
            for (int i = 0; i < ram.Length; i++)
            {
                cells[i] = new MacroInstructionOracle.MemCell((uint)ram[i][0], 1, (uint)ram[i][1]);
            }
            return cells;
        }

        /// <summary>
        /// Runs one vector through both engines and prints the flags each produced.
        /// </summary>
        /// <param name="title">Vector name, for the report.</param>
        /// <param name="code">The instruction bytes, exactly as the corpus stores them.</param>
        /// <param name="ram">The vector's RAM seed.</param>
        /// <param name="corpusSt">The ST value expected - see the caller for whether that comes
        /// from the corpus or is the MANUAL's prediction.</param>
        /// <param name="expectedI1">The index the scan should stop at, or -1 to skip the check.</param>
        private static void Report(string title, byte[] code, int[][] ram, int corpusSt, int expectedI1)
        {
            MacroOracleState seed = new MacroOracleState { B = 8192 };

            TestContext.Out.WriteLine($"----- {title} -----");

            // The microword engine may PARK rather than retire - measured 2026-08-31: SCHPAR loops at
            // CS 0o10357 (SCHPAR_M01, reached from 0o10363) and never reaches an instruction boundary
            // in this harness. Report that instead of throwing: "the real microcode does not retire
            // here" is itself the finding, and a diagnostic that dies takes its own evidence with it.
            MacroInstructionOracle.Result r;
            try
            {
                r = MacroInstructionOracle.RunBoth(code, seed, 8192, Cells(ram), null);
            }
            catch (System.InvalidOperationException ex)
            {
                TestContext.Out.WriteLine($"  MICROWORD DID NOT RETIRE: {ex.Message}");
                TestContext.Out.WriteLine(
                    "  => the harness does not give this instruction what the real microcode waits on "
                    + "(string descriptor form, or a register the string unit reads). The Z question "
                    + "CANNOT be answered from this run - fix the setup before reading anything into it.");
                return;
            }

            TestContext.Out.WriteLine($"  expected ST = {corpusSt}  (Z = {(corpusSt & 0x20) != 0})"
                + (expectedI1 >= 0 ? $"   expected I1 = {expectedI1}" : string.Empty));

            // I1 IS THE PROOF THE INSTRUMENT DISCRIMINATES. Z came back 1 for all three SSKIP
            // vectors, and a constant answer has two readings: the flag genuinely does not depend
            // on the outcome, or the microword never ran the scan and 1 is a leftover. Only a
            // value that MUST differ between the vectors can tell those apart - I1 is 3, 4 and 0
            // for partial-skip, all-match and none-match. If it does not move, nothing below is
            // evidence about Z.
            TestContext.Out.WriteLine(
                $"  MICROWORD I1={r.Micro.X[0]} K={r.Micro.K}    FUNCTIONAL I1={r.Functional.X[0]} K={r.Functional.K}");
            TestContext.Out.WriteLine(
                $"  MICROWORD (real B30) : Z={r.Micro.Zro} S={r.Micro.Sgn} C={r.Micro.Cry} O={r.Micro.Ovfl}");
            TestContext.Out.WriteLine(
                $"  FUNCTIONAL CpuND500  : Z={r.Functional.Zro} S={r.Functional.Sgn} "
                + $"C={r.Functional.Cry} O={r.Functional.Ovfl}");
            TestContext.Out.WriteLine(
                "  VERDICT: the engine that disagrees with the MICROWORD column is the one to fix. "
                + "If the microword disagrees with the CORPUS, the corpus generator is wrong.");
        }

        /// <summary>
        /// Asks the real B30 what SCHPAR and SSKIP actually set, for the two disputed vectors.
        /// </summary>
        [Test]
        public void StringZFlag_WhatTheRealMicrocodeProduces()
        {
            // BY1 schpar $0x2000, $0
            Report("Schpar_BY_ClearParity (corpus 36304)",
                new byte[] { 253, 181, 207, 0, 0, 32, 0, 0 }, SchparRam, 0, 4);

            // BY sskip 0x2000, $65
            Report("Sskip_BY_Skip3 (corpus 36356, expectations ARE the corpus)",
                new byte[] { 253, 174, 196, 0, 0, 32, 0, 205, 65 }, SskipRam, 32, 3);

            // THE DISCRIMINATORS. One vector cannot say what Z MEANS - it can only be believed.
            // These two put the instruction in the manual's other two terminating conditions, so
            // the three answers together say whether Z tracks the outcome or is simply always 1.
            //
            //   corpus 36356    partial skip, then a different element      manual: Z=0
            //   all-match       runs off the end of the string              manual: Z=1
            //   none-match      differs immediately, nothing skipped        manual: Z=0
            //
            // If the real B30 answers 1 / 1 / 1, Z does not encode the outcome here at all and the
            // functional core's whole three-way branch is wrong, not just one arm of it.
            // NOTE the expectations for these two are the MANUAL's, not the corpus's - there are
            // no corpus rows for them. Do not quote them as corpus data.
            Report("Sskip_BY_AllMatch (runs off the end; expectations are the MANUAL's)",
                new byte[] { 253, 174, 196, 0, 0, 32, 0, 205, 65 }, SskipAllMatchRam, 32, 4);

            Report("Sskip_BY_NoneMatch (differs at once; expectations are the MANUAL's)",
                new byte[] { 253, 174, 196, 0, 0, 32, 0, 205, 65 }, SskipNoneMatchRam, 0, 0);

            Assert.Pass("Diagnostic only - read the printed comparison above.");
        }
    }
}
