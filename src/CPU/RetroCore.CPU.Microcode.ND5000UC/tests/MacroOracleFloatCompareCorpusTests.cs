//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.ND500;   // ND500Float - native-float seeding (answer-key format)
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// FLOAT COMPARE cross-check: F1 COMP R2 = 0x38 0xD1. Compare writes NO destination register -
    /// it only sets the main-status Z/S/C flags from (A1 - A2) - so this test validates the FLAG
    /// result against the functional CpuND500 (which implements float, as the float-arith corpus
    /// proved). The dispatch maps every COMP variant (BY/W/F/D) to the SAME entry 161 differing only
    /// by datatype (DispatchMapB30 map[52]=W1 COMP dt0, map[56]=F1 COMP dt1); the integer W1 COMP
    /// (0x34) already cross-validates in MacroOracleCorpusTests. This asks the open question: does
    /// entry 161 with a FLOAT datatype produce the correct float ordering flags (i.e. does it route
    /// the compare-subtract through the AAP), or does it integer-subtract the raw float bit patterns?
    /// The oracle answers it - no assumption encoded. r.Match covers all architectural flags (P is
    /// excluded); a divergence here is a genuine FINDING to adjudicate.
    /// </summary>
    [TestFixture]
    public class MacroOracleFloatCompareCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
        }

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
            // F1 COMP R2 (0x38 0xD1): flags := A1 - A2, no register written.
            c.Add(new Case { Label = "F1 COMP R2 (3=3)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(3); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 COMP R2 (2<5)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(2); s.A[1] = F(5); }) });
            c.Add(new Case { Label = "F1 COMP R2 (7>3)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(7); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 COMP R2 (-4<2)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(-4); s.A[1] = F(2); }) });
            c.Add(new Case { Label = "F1 COMP R2 (-1<0)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(-1); s.A[1] = F(0); }) });
            c.Add(new Case { Label = "F1 COMP R2 (0=0)", Code = new byte[] { 0x38, 0xD1 }, Seed = Seed(s => { s.A[0] = F(0); s.A[1] = F(0); }) });
            return c;
        }

        [Test]
        public void FloatCompareCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== float COMPARE oracle (functional ND-500 vs microword B30, entry 161 dt=F) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-20} Z={r.Micro.Zro} S={r.Micro.Sgn} C={r.Micro.Cry}"
                    : $"[DIVERGE] {cs.Label,-20} -> {r.Diff}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The validation: microword B30 float COMPARE (entry 161, dt=F) sets the SAME ordering
        /// flags as the functional CpuND500 for every case. Established 2026-07-21 that this already
        /// holds with no code change - the compare path is float-aware. This test is the regression
        /// guard for that.
        /// </summary>
        [Test]
        public void FloatCompareCorpus_AllAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' float compare flags must agree on both engines but diverged: {r.Diff}");
            }
        }
    }
}
