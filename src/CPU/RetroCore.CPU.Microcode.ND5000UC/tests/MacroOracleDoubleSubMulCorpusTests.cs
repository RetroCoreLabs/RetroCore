//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.ND500;   // ND500Double - native-double seeding (answer-key format)
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// DOUBLE SUBTRACT and MULTIPLY cross-check, the sibling of MacroOracleDoubleAddCorpusTests:
    ///   D1 - R2 = 0x68 0xD1 -> SUBD (entry 1190, AAP2,SUBBA, microcode 002246), D1 := D1 - D2
    ///   D1 * R2 = 0x74 0xD1 -> MULD (entry 1274, AAP2,MUL,  microcode 002372), D1 := D1 * D2
    ///
    /// <para><b>OPCODE MAP (verified from the functional decoder, not assumed):</b></para>
    /// Sub/mul data type is the opcode's variantNumber against dataTypes = [BY,H,W,F,D]:
    /// sub 0x60-63 -&gt; W, 0x64-67 -&gt; F, 0x68-6B -&gt; D; mul 0x6C-6F -&gt; W, 0x70-73 -&gt; F,
    /// 0x74-77 -&gt; D. So 0x68 = D1 - and 0x74 = D1 *. The dispatch map is corrected to route them to
    /// SUBD (1190) / MULD (1274). BYTE sub/mul are the 2-byte forms, not these single-byte blocks.
    ///
    /// The SUBD/MULD microcode blocks are structurally identical to ADDD (the AAP2,&lt;op&gt; word with a
    /// DOUBLE datatype, then the two-word AAPSYNC readback into the E:A pair), so the same net-effect
    /// double AAP path in CpuND5000UC serves all three. This test VALIDATES that path for B-A subtract
    /// (order matters!) and multiply against the functional CpuND500 double answer key.
    /// </summary>
    [TestFixture]
    public class MacroOracleDoubleSubMulCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
        }

        private static ulong D(long v) => ND500Double.FromInt64(v).Bits;
        private static ulong DF(double v) => ND500Double.FromIeee754Double(v).Bits;

        private static void SetD(MacroOracleState s, int n, ulong nativeBits)
        {
            s.A[n] = (uint)(nativeBits >> 32);  // HIGH 32 (A=high, hardware-evidenced) [half-swap fix 2026-08-04]
            s.E[n] = (uint)nativeBits;          // LOW 32
        }

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            // D1 - R2 (0x68 0xD1): D1 := D1 - D2 (order matters - not commutative).
            c.Add(new Case { Label = "D1 - R2 (10-3=7)", Code = new byte[] { 0x68, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(10)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 - R2 (3-3=0)", Code = new byte[] { 0x68, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(3)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 - R2 (2-5=-3)", Code = new byte[] { 0x68, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(2)); SetD(s, 1, D(5)); }) });
            c.Add(new Case { Label = "D1 - R2 (-4--2=-2)", Code = new byte[] { 0x68, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-4)); SetD(s, 1, D(-2)); }) });
            c.Add(new Case { Label = "D1 - R2 (2.5-1.25=1.25)", Code = new byte[] { 0x68, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(2.5)); SetD(s, 1, DF(1.25)); }) });

            // D1 * R2 (0x74 0xD1): D1 := D1 * D2.
            c.Add(new Case { Label = "D1 * R2 (3*5=15)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(3)); SetD(s, 1, D(5)); }) });
            c.Add(new Case { Label = "D1 * R2 (7*6=42)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(7)); SetD(s, 1, D(6)); }) });
            c.Add(new Case { Label = "D1 * R2 (-4*3=-12)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-4)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 * R2 (x*0=0)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(42)); SetD(s, 1, D(0)); }) });
            c.Add(new Case { Label = "D1 * R2 (2.5*2=5)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(2.5)); SetD(s, 1, DF(2.0)); }) });
            c.Add(new Case { Label = "D1 * R2 (1.5*1.5=2.25)", Code = new byte[] { 0x74, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(1.5)); SetD(s, 1, DF(1.5)); }) });
            return c;
        }

        [Test]
        public void DoubleSubMulCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== double SUB/MUL oracle (functional ND-500 vs microword B30 SUBD 002246 / MULD 002372) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-26} D1=0x{r.Micro.E[0]:X8}{r.Micro.A[0]:X8}"
                    : $"[DIVERGE] {cs.Label,-26} -> {r.Diff}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The validation: microword B30 double SUB (B-A) and MUL write the SAME 64-bit E:A result and
        /// status flags as the functional CpuND500 for every case. Confirms the net-effect double AAP
        /// model handles the non-commutative subtract order and the multiply.
        /// </summary>
        [Test]
        public void DoubleSubMulCorpus_AllAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' double sub/mul must agree on both engines but diverged: {r.Diff}");
            }
        }
    }
}
