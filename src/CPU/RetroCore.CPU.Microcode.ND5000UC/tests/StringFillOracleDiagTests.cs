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
    /// DIAGNOSTIC: asks the real B30 what <c>SFILLN</c> writes at each element width.
    /// </summary>
    /// <remarks>
    /// <para><b>The corpus rows for H and W are copies of the BY row</b></para>
    /// <c>Sfilln_BY_Fill4At2</c>, <c>Sfilln_H_Fill4At2</c> and <c>Sfilln_W_Fill4At2</c> assemble
    /// three DIFFERENT instructions - byte, halfword and word fills - and carry BYTE-IDENTICAL
    /// expected final memory:
    /// <code>
    ///   all three:  0x2100 0x2101 unchanged (0xDE), 0x2102..0x2105 = 0x42, 0x2106 0x2107 = 0xDE
    /// </code>
    /// Four elements of width 1, 2 and 4 cannot all touch the same four bytes. The BY row is the
    /// one that is right, and it PASSES; H and W inherited its expectation and fail. So this is a
    /// corpus GENERATION defect - the generator varied the instruction and not the expectation -
    /// and it needs no oracle to see.
    ///
    /// <para><b>What still does need the oracle</b></para>
    /// Two things the corpus cannot answer, because the only row that passes is the one width where
    /// they are indistinguishable:
    ///  - is the start index in ELEMENTS or in BYTES? At BY width those are the same number.
    ///  - is the fill value written element-wide, so an H fill of 0x0042 lays down 0x00 0x42?
    /// Our functional core answers "elements" and "element-wide" - it left 0xDE at 0x2102 and wrote
    /// 0x00 at 0x2104, which is the high byte of halfword 0x0042 at element index 2. That is
    /// self-consistent, and self-consistent is not the same as right.
    ///
    /// <para><b>This test PRINTS, it does not assert.</b></para>
    /// The oracle compares both engines on the same vector and folds any memory mismatch into its
    /// diff, so an empty diff means the two agree and the corpus is the outlier.
    /// </remarks>
    [TestFixture]
    public class StringFillOracleDiagTests
    {
        /// <summary>
        /// Descriptor at 0x2000: 8 elements, buffer at 0x2100. Buffer pre-filled with 0xDE.
        /// </summary>
        private static readonly int[][] FillRam =
        {
            new[] { 8192, 0 }, new[] { 8193, 0 }, new[] { 8194, 0 }, new[] { 8195, 8 },
            new[] { 8196, 0 }, new[] { 8197, 0 }, new[] { 8198, 33 }, new[] { 8199, 0 },
            new[] { 8448, 222 }, new[] { 8449, 222 }, new[] { 8450, 222 }, new[] { 8451, 222 },
            new[] { 8452, 222 }, new[] { 8453, 222 }, new[] { 8454, 222 }, new[] { 8455, 222 },
        };

        /// <summary>
        /// Turns a byte-wise RAM seed into the oracle's memory-cell list.
        /// </summary>
        /// <param name="ram">
        /// Address/value pairs, one byte each.
        /// </param>
        /// <returns>
        /// One single-byte cell per entry.
        /// </returns>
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
        /// The whole buffer, checked byte by byte on both engines after the fill.
        /// </summary>
        /// <returns>
        /// One single-byte check cell for each of 0x2100..0x2107.
        /// </returns>
        private static MacroInstructionOracle.MemCell[] BufferChecks()
        {
            MacroInstructionOracle.MemCell[] cells = new MacroInstructionOracle.MemCell[8];
            for (int i = 0; i < 8; i++)
            {
                // The VALUE is irrelevant for a check cell - the oracle reads both engines and
                // compares them to each other, not to this. Checking the WHOLE buffer rather than
                // the bytes we expect to move is deliberate: a fill at the wrong offset shows up
                // only in the bytes nobody thought to look at.
                cells[i] = new MacroInstructionOracle.MemCell((uint)(8448 + i), 1, 0);
            }
            return cells;
        }

        /// <summary>
        /// Runs one SFILLN width through both engines and prints the buffer each produced.
        /// </summary>
        /// <param name="title">
        /// Vector name, for the report.
        /// </param>
        /// <param name="code">
        /// The instruction bytes, exactly as the corpus stores them.
        /// </param>
        private static void Report(string title, byte[] code)
        {
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            seed.X[0] = 66;   // I1 = the fill value, 0x42
            seed.X[1] = 2;    // I2 = the start index

            TestContext.Out.WriteLine($"----- {title} -----");
            TestContext.Out.WriteLine("  corpus expects (ALL THREE WIDTHS, which is the defect): "
                + "DE DE 42 42 42 42 DE DE");

            MacroInstructionOracle.Result r;
            try
            {
                r = MacroInstructionOracle.RunBoth(code, seed, 8192, Cells(FillRam), BufferChecks());
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine($"  DID NOT COMPLETE: {ex.GetType().Name}: {ex.Message}");
                TestContext.Out.WriteLine("  => nothing can be read from this vector.");
                return;
            }

            TestContext.Out.WriteLine($"  MICROWORD I2={r.Micro.X[1]}   FUNCTIONAL I2={r.Functional.X[1]}");
            TestContext.Out.WriteLine(string.IsNullOrEmpty(r.Diff)
                ? "  ENGINES AGREE (registers, flags and all eight buffer bytes) - so if this width "
                  + "fails the corpus, the CORPUS is the outlier."
                : "  ENGINES DISAGREE:\n" + r.Diff);
        }

        /// <summary>
        /// Asks the real B30 what SFILLN writes at byte, halfword and word width.
        /// </summary>
        [Test]
        public void StringFill_WhatTheRealMicrocodeWrites()
        {
            // The three corpus vectors, byte for byte. Only the width field differs.
            Report("Sfilln BY (corpus row PASSES today)",
                new byte[] { 253, 152, 196, 0, 0, 32, 0, 4 });

            Report("Sfilln H  (corpus row FAILS today)",
                new byte[] { 253, 156, 196, 0, 0, 32, 0, 4 });

            Report("Sfilln W  (corpus row FAILS today)",
                new byte[] { 253, 160, 196, 0, 0, 32, 0, 4 });

            Assert.Pass("Diagnostic only - read the printed comparison above.");
        }
    }
}
