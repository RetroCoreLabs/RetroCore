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
    /// DOUBLE ADD cross-check: D1 + R2 = 0x5C 0xD1, D1 := D1 + D2. This is the first exercise of the
    /// microword DOUBLE (64-bit) AAP path (ADDD 002204-207): the AAP2,ADD word with a DOUBLE datatype
    /// computes the 64-bit native-double sum, which is then read back over the two AAPSYNC words into
    /// the A:E register pair (A = HIGH 32, E = LOW 32, per functional ReadDoubleRegister = (A&lt;&lt;32)|E).
    ///
    /// <para><b>OPCODE MAP (verified from the functional decoder, not assumed):</b></para>
    /// Add's data type is selected by the opcode's variantNumber against dataTypes = [BY,H,W,F,D]:
    /// 0x54-57 -&gt; variant 2 = W (word), 0x58-5B -&gt; variant 3 = F (float), 0x5C-5F -&gt; variant 4 = D
    /// (double). So 0x5C = D1 +. The dispatch map is corrected to map 0x5C-5F to ADDD (entry 1156).
    ///
    /// <para><b>MODELING NOTE (marked, per the honesty rule):</b></para>
    /// The double AAP operand feed uses the UNDOCUMENTED ORA,ALTEN bus routing (ORCON.A == 3) across
    /// two words, and the result reads back over two AAPSYNC words. The exact half-by-half ALTEN bus
    /// plumbing is NOT decodable from the microcode listing, so the engine models the NET EFFECT:
    /// it sources the two full 64-bit register operands directly and delivers the 64-bit result to the
    /// E:A pair. This test is the VALIDATION of that net-effect model against the functional CpuND500
    /// double answer key - a divergence is a genuine finding, not an assumed pass.
    /// </summary>
    [TestFixture]
    public class MacroOracleDoubleAddCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
        }

        private static ulong D(long v) => ND500Double.FromInt64(v).Bits;
        private static ulong DF(double v) => ND500Double.FromIeee754Double(v).Bits;

        // Seed a double value V into register pair n (0-based): A[n] = HIGH 32, E[n] = LOW 32.
        // A = HIGH matches the hardware-evidenced functional ReadDoubleRegister = (A<<32)|E
        // (1988-libc: 10.0 -> A = 0x41100000). Both engines now use A=HIGH. [half-swap fix 2026-08-04]
        private static void SetD(MacroOracleState s, int n, ulong nativeBits)
        {
            s.A[n] = (uint)(nativeBits >> 32);  // HIGH 32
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
            // D1 + R2 (0x5C 0xD1): D1 := D1 + D2, where D1 = (E1:A1), D2 = (E2:A2).
            c.Add(new Case { Label = "D1 + R2 (3+5=8)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(3)); SetD(s, 1, D(5)); }) });
            c.Add(new Case { Label = "D1 + R2 (10+20=30)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(10)); SetD(s, 1, D(20)); }) });
            c.Add(new Case { Label = "D1 + R2 (-4+2=-2)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-4)); SetD(s, 1, D(2)); }) });
            c.Add(new Case { Label = "D1 + R2 (0+0=0)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(0)); SetD(s, 1, D(0)); }) });
            c.Add(new Case { Label = "D1 + R2 (100+-100=0)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(100)); SetD(s, 1, D(-100)); }) });
            c.Add(new Case { Label = "D1 + R2 (2.5+1.25=3.75)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(2.5)); SetD(s, 1, DF(1.25)); }) });
            c.Add(new Case { Label = "D1 + R2 (-7+-3=-10)", Code = new byte[] { 0x5C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-7)); SetD(s, 1, D(-3)); }) });
            return c;
        }

        [Test]
        public void DoubleAddCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== double ADD oracle (functional ND-500 vs microword B30 ADDD 002204) ===");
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
        /// The validation: the microword B30 double ADD writes the SAME 64-bit E:A result and status
        /// flags as the functional CpuND500 for every case. Confirms the net-effect double AAP model.
        /// </summary>
        [Test]
        public void DoubleAddCorpus_AllAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' double add must agree on both engines but diverged: {r.Diff}");
            }
        }
    }
}
