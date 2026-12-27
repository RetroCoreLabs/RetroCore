//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.ND500;   // ND500Float - the shared native-float reference (answer-key format)
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// FLOAT (single-precision) arithmetic cross-check: replays register-register float
    /// ADD/SUB/MUL through BOTH engines and asserts they agree on every architectural
    /// register+flag. This exercises the newly-modeled AAP floating-point coprocessor
    /// (<see cref="Aap"/>, the <c>AAP2,ADD/SUBBA/MUL</c> primitives + <c>AAPSYNC</c> readout +
    /// <c>ST,SAVF</c>) reached through the corrected dispatch entries:
    ///   Fn +  = 0x58..0x5B -> ADDF 002167,   Fn -  = 0x64..0x67 -> SUBF 002230,
    ///   Fn *  = 0x70..0x73 -> MULF 002355.
    /// Both the dispatch (variant 3 -> DataType.F, verified against the functional
    /// DetermineDataType) and the AAP arithmetic (identical ND-500 native-float codec and
    /// IEEE-single intermediate as the functional CpuND500 Add.cs) are chosen to be a TRUE
    /// bit-match, so any divergence here is a real regression - not an expected gap.
    ///
    /// Operands are seeded as ND-500 NATIVE float bits (via <see cref="ND500Float"/>), the same
    /// representation both engines' A registers hold. The register operand R2 (0xD1) resolves to
    /// the A-bank on a float instruction, so "F1 + R2" adds A1 + A2 into A1.
    /// </summary>
    [TestFixture]
    public class MacroOracleFloatCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
        }

        // ND-500 native single-precision bits for an integer-valued float (exactly representable).
        private static uint F(int v) => ND500Float.FromInt32(v);

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();

            // ---- Fn + (float add), register-register: A1 := A1 + A2 ----
            c.Add(new Case { Label = "F1 + R2 (2+3)", Code = new byte[] { 0x58, 0xD1 }, Seed = Seed(s => { s.A[0] = F(2); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 + R2 (5+-5=0)", Code = new byte[] { 0x58, 0xD1 }, Seed = Seed(s => { s.A[0] = F(5); s.A[1] = F(-5); }) });
            c.Add(new Case { Label = "F1 + R2 (0+0)", Code = new byte[] { 0x58, 0xD1 }, Seed = Seed(s => { s.A[0] = F(0); s.A[1] = F(0); }) });
            c.Add(new Case { Label = "F1 + R2 (-7+2)", Code = new byte[] { 0x58, 0xD1 }, Seed = Seed(s => { s.A[0] = F(-7); s.A[1] = F(2); }) });
            c.Add(new Case { Label = "F2 + R1 (100+23)", Code = new byte[] { 0x59, 0xD0 }, Seed = Seed(s => { s.A[1] = F(100); s.A[0] = F(23); }) });

            // ---- Fn - (float sub, B-A order): A1 := A1 - A2 ----
            c.Add(new Case { Label = "F1 - R2 (10-3)", Code = new byte[] { 0x64, 0xD1 }, Seed = Seed(s => { s.A[0] = F(10); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 - R2 (3-3=0)", Code = new byte[] { 0x64, 0xD1 }, Seed = Seed(s => { s.A[0] = F(3); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 - R2 (2-5=-3)", Code = new byte[] { 0x64, 0xD1 }, Seed = Seed(s => { s.A[0] = F(2); s.A[1] = F(5); }) });

            // ---- Fn * (float mul): A1 := A1 * A2 ----
            c.Add(new Case { Label = "F1 * R2 (7*6)", Code = new byte[] { 0x70, 0xD1 }, Seed = Seed(s => { s.A[0] = F(7); s.A[1] = F(6); }) });
            c.Add(new Case { Label = "F1 * R2 (-4*3)", Code = new byte[] { 0x70, 0xD1 }, Seed = Seed(s => { s.A[0] = F(-4); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 * R2 (x*0=0)", Code = new byte[] { 0x70, 0xD1 }, Seed = Seed(s => { s.A[0] = F(42); s.A[1] = F(0); }) });

            return c;
        }

        [Test]
        public void FloatCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== float arithmetic oracle (functional ND-500 vs microword B30 AAP) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-20} A1=0x{r.Micro.A[0]:X8}"
                    : $"[DIVERGE] {cs.Label,-20} -> {r.Diff}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        [Test]
        public void FloatCorpus_AllAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' float op must agree on both engines but diverged: {r.Diff}");
            }
        }
    }
}
