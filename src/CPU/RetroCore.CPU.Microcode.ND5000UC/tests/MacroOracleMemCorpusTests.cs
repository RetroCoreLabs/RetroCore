//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Cell = RetroCore.CPU.Microcode.ND5000UC.Tests.MacroInstructionOracle.MemCell;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Phase O4 (memory family): replay MEMORY-operand instructions through the cross-engine
    /// oracle. Base register B is seeded on both engines, matched big-endian memory is seeded,
    /// and the result memory cell is read back and compared - so store/move/increment-in-place,
    /// whose result lives in memory, are cross-checked too. Opcode/operand forms are the ones
    /// InstructionFamilyTests already proved on the microword side. Report-first, then locked.
    /// </summary>
    [TestFixture]
    public class MacroOracleMemCorpusTests
    {
        private const uint B = 0x6000;          // base register value used by all cases
        private const uint Cell1 = B + 16;      // local :S d=4  -> EA = B + 4*4
        private const uint Cell2 = B + 32;      // local :S d=8  -> EA = B + 8*4

        private sealed class MemCase
        {
            public string Label = "";
            public byte[] Code = System.Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public Cell[] MemSeed = System.Array.Empty<Cell>();
            public Cell[] MemCheck = System.Array.Empty<Cell>();
            public bool ExpectMatch = true;
        }

        private static List<MemCase> BuildCorpus()
        {
            List<MemCase> c = new List<MemCase>();

            // W STZ B.4 (0x4A, 0x44): mem[B+16] := 0.
            c.Add(new MemCase
            {
                Label = "STZ B.4",
                Code = new byte[] { 0x4A, 0x44 },
                MemSeed = new[] { new Cell(Cell1, 4, 0x12345678) },
                MemCheck = new[] { new Cell(Cell1, 4, 0) },
            });

            // W INCR B.4 (0x4F, 0x44): mem[B+16] += 1  (read-modify-write).
            c.Add(new MemCase
            {
                Label = "INCR B.4",
                Code = new byte[] { 0x4F, 0x44 },
                MemSeed = new[] { new Cell(Cell1, 4, 41) },
                MemCheck = new[] { new Cell(Cell1, 4, 42) },
            });

            // W1 =: B.4 (0x20, 0x44): reverse store register -> memory.
            c.Add(new MemCase
            {
                Label = "W1 =: B.4",
                Code = new byte[] { 0x20, 0x44 },
                Seed = Reg(s => s.X[0] = 0xABCD1234),
                MemSeed = new[] { new Cell(Cell1, 4, 0) },
                MemCheck = new[] { new Cell(Cell1, 4, 0xABCD1234) },
            });

            // W MOVE B.4, B.8 (0x1A, 0x44, 0x48): mem[B+32] := mem[B+16].
            c.Add(new MemCase
            {
                Label = "MOVE B.4,B.8",
                Code = new byte[] { 0x1A, 0x44, 0x48 },
                MemSeed = new[] { new Cell(Cell1, 4, 0x5EAF00D5), new Cell(Cell2, 4, 0) },
                MemCheck = new[] { new Cell(Cell2, 4, 0x5EAF00D5) },
            });

            // W TEST B.4 (0x44, 0x44): sets Z from the memory operand value; writes no register and
            // does not modify the operand. Flag-only cross-check (MemCheck confirms the operand is
            // untouched). Zero operand -> Z=1; nonzero -> Z=0.
            c.Add(new MemCase
            {
                Label = "TEST B.4 (=0)",
                Code = new byte[] { 0x44, 0x44 },
                MemSeed = new[] { new Cell(Cell1, 4, 0) },
                MemCheck = new[] { new Cell(Cell1, 4, 0) },
            });
            c.Add(new MemCase
            {
                Label = "TEST B.4 (!=0)",
                Code = new byte[] { 0x44, 0x44 },
                MemSeed = new[] { new Cell(Cell1, 4, 0x12345678) },
                MemCheck = new[] { new Cell(Cell1, 4, 0x12345678) },
            });

            return c;
        }

        private static MacroOracleState Reg(System.Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        [Test]
        public void MemCorpus_CrossCheck_ReportAll()
        {
            List<MemCase> corpus = BuildCorpus();
            int matches = 0, diverge = 0;
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== memory-operand oracle corpus (functional ND-500 vs microword B30) ===");

            foreach (MemCase cs in corpus)
            {
                MacroInstructionOracle.Result r;
                try
                {
                    r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed, B, cs.MemSeed, cs.MemCheck);
                }
                catch (System.Exception ex)
                {
                    diverge++;
                    report.AppendLine($"[THROW ] {cs.Label,-16} -> {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                if (r.Match)
                {
                    matches++;
                    report.AppendLine($"[MATCH ] {cs.Label,-16} -> regs+flags+mem identical");
                }
                else
                {
                    diverge++;
                    report.AppendLine($"[DIVERGE] {cs.Label,-16} -> {r.Diff}");
                }
            }
            report.AppendLine($"--- {matches} match, {diverge} diverge, {corpus.Count} total ---");
            TestContext.Out.WriteLine(report.ToString());
            Assert.That(matches + diverge, Is.EqualTo(corpus.Count), "every memory case must be compared");
        }

        /// <summary>
        /// Locks the measured outcome of every memory-operand case (all currently AGREE on
        /// registers, flags, AND the result memory cell). A regression on either engine trips this.
        /// </summary>
        [Test]
        public void MemCorpus_MeasuredOutcomes_AreStable()
        {
            List<MemCase> corpus = BuildCorpus();
            foreach (MemCase cs in corpus)
            {
                MacroInstructionOracle.Result r =
                    MacroInstructionOracle.RunBoth(cs.Code, cs.Seed, B, cs.MemSeed, cs.MemCheck);
                if (cs.ExpectMatch)
                {
                    Assert.That(r.Match, Is.True,
                        $"'{cs.Label}' was expected to AGREE (regs+flags+mem) but diverged: {r.Diff}");
                }
                else
                {
                    Assert.That(r.Match, Is.False, $"'{cs.Label}' is a recorded divergence but now agrees");
                }
            }
        }
    }
}
