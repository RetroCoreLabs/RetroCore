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
    /// DOUBLE COMPARE cross-check: D1 COMP R2 = 0x3C 0xD1. Compare writes NO destination register - it
    /// only sets the main-status Z/S/C flags from (D1 - D2) - so this validates the FLAG result against
    /// the functional CpuND500. Dispatch already routes every COMP variant (BY/H/W/F/D) to the SAME
    /// entry 161 differing only by datatype; float COMP (0x38) is validated in
    /// MacroOracleFloatCompareCorpusTests, word COMP (0x34) in MacroOracleCorpusTests.
    ///
    /// <para><b>OPCODE MAP (verified from the functional decoder):</b></para>
    /// Comp dataTypes = [BI,BY,H,W,F,D]; 0x34-37 -> variant3 = W, 0x38-3B -> variant4 = F,
    /// 0x3C-3F -> variant5 = D. So 0x3C = D1 COMP.
    ///
    /// <para><b>THE OPEN QUESTION this test adjudicates (no assumption encoded):</b></para>
    /// Entry 161 (COMP @000241) is a SINGLE-word ALU,B-A. For a 64-bit double that compares only ONE
    /// 32-bit half. ND-500 native double packs sign+exp+top-mantissa in the HIGH 32 and the low mantissa
    /// in the LOW 32, so a high-half-only compare is correct WHEN the high halves differ but may wrongly
    /// report EQUAL when two doubles share their high 32 and differ only in the low 32 (the "hiEqLoDiff"
    /// cases below). The oracle answers whether the microword double compare handles that: a divergence
    /// on those cases is a GENUINE FINDING (double COMP needs a two-word path), not an assumed pass.
    /// </summary>
    [TestFixture]
    public class MacroOracleDoubleCompareCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public bool ExpectMatch = true;   // flip to false only for a CONFIRMED-open finding
        }

        private static ulong D(long v) => ND500Double.FromInt64(v).Bits;

        private static void SetD(MacroOracleState s, int n, ulong nativeBits)
        {
            s.A[n] = (uint)(nativeBits >> 32);  // HIGH 32 (A=high, hardware-evidenced) [half-swap fix 2026-08-04]
            s.E[n] = (uint)nativeBits;          // LOW 32
        }

        private static void SetRaw(MacroOracleState s, int n, ulong bits) => SetD(s, n, bits);

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            // RESOLVED (2026-07-23): D COMP now dispatches to COMPD @002147 (entry 1127, AAP2,SUBBA
            // TYP,DF) instead of the integer entry 161 (which compared only the low 32). The
            // compare-only AAP path is realised by the word.Dest gate in CpuND5000UC.cs (the double
            // AAPSYNC register write is suppressed when the delivery word has no D,ALU,REG37 dest,
            // as COMPD's do not - so flags are set without clobbering the register). The functional
            // Comp.cs was corrected to C=0 for float/double (Ronny-adjudicated: the microword's
            // ST,SAVF C=0 is authoritative over the old integer bit-pattern carry). All cases now
            // MATCH: full 64-bit ordering with correct Z/S and C=0.
            c.Add(new Case { Label = "D1 COMP R2 (3=3)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(3)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 COMP R2 (2<5)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(2)); SetD(s, 1, D(5)); }) });
            c.Add(new Case { Label = "D1 COMP R2 (7>3)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(7)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 COMP R2 (-4<2)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-4)); SetD(s, 1, D(2)); }) });
            c.Add(new Case { Label = "D1 COMP R2 (-1<0)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-1)); SetD(s, 1, D(0)); }) });
            c.Add(new Case { Label = "D1 COMP R2 (0=0)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(0)); SetD(s, 1, D(0)); }) });

            // ADVERSARIAL: same high 32, different low 32 (only the low-mantissa word decides) - the
            // case the OLD low-32-only entry 161 would wrongly read EQUAL, now caught by the full
            // 64-bit COMPD. 0x4010000000000000 = 4.0; the low-word delta is kept well above the
            // double-subtract's rounding floor (>>1 ULP) so both engines agree the values differ.
            ulong four = 0x4010000000000000UL;
            c.Add(new Case { Label = "D1 COMP R2 (hiEq,lo>)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetRaw(s, 0, four | 0x00100000UL); SetRaw(s, 1, four); }) });
            c.Add(new Case { Label = "D1 COMP R2 (hiEq,lo<)", Code = new byte[] { 0x3C, 0xD1 }, Seed = Seed(s => { SetRaw(s, 0, four); SetRaw(s, 1, four | 0x00100000UL); }) });
            return c;
        }

        [Test]
        public void DoubleCompareCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== double COMPARE oracle (functional ND-500 vs microword B30, entry 161 dt=D) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-24} Z={r.Micro.Zro} S={r.Micro.Sgn} C={r.Micro.Cry}"
                    : $"[DIVERGE] {cs.Label,-24} -> {r.Diff}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// Regression guard: each case matches its recorded expectation. If the hiEq,lo cases DIVERGE
        /// they are marked here as the confirmed-open double-compare finding (high-word-only compare);
        /// if they MATCH, the microword already handles the full 64-bit ordering. Set by the oracle.
        /// </summary>
        [Test]
        public void DoubleCompareCorpus_MatchesExpectation()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.EqualTo(cs.ExpectMatch),
                    $"'{cs.Label}' expected match={cs.ExpectMatch} but got diff={r.Diff}");
            }
        }
    }
}
