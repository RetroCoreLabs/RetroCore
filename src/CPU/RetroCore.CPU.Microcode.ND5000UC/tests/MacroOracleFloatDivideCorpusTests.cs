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
    /// FLOAT DIVIDE cross-check: F1 / R2 = 0x7C 0xD1, A1 := A1 / A2. Exercises the microword DIVF
    /// reciprocal core (024156-024277): exponent subtract, DIVTAB Q32 reciprocal seed, and the
    /// Newton-Raphson refinement built from the newly-modeled AAP unsigned multiplies AAP2,IMULU
    /// (ctrl 86, low 32 bits) and AAP2,IMULUD (ctrl 87, high 32 of the 64-bit product).
    ///
    /// <para><b>STATE (2026-07-26): power-of-two-divisor normalize FIXED; one long-path case open.</b></para>
    /// Modeling the two unsigned multiplies took DIVF from 100% wrong to a bit-exact match on many
    /// cases (12/3, 7/2, 5/5, +/-12 / +/-3, 0/7). A live SC-register trace then pinned the remaining
    /// "exactly half" cases (20/4, 1/8, 9/4, 3/0.125): a power-of-two divisor (divisor mantissa == 0,
    /// reciprocal exactly 2.0) takes the short path DIVFI_U (@024176 router), which builds the result
    /// exponent as dividend_ef - divisor_ef + bias and jumps straight to QUOT_EXP, SKIPPING the
    /// QUOT_UP/QUOT_DOWN normalize the long path uses - but a 0.5-significand divisor ALWAYS needs +1.
    /// The microword listing (A30 == B30) has no such +1; it is an AAP reciprocal-2.0 side-effect the
    /// listing can't express (set the quotient significand integer bit, which QUOT_EXP's Q+SC2 ADD
    /// carries into the exponent). Modeled in CpuND5000UC._divfRecip2Normalize - all four pow2 cases now
    /// MATCH (validated by +48 corpus-wide sweep vectors, zero regressions). STILL OPEN: 100/10, a
    /// NON-pow2 (long Newton) path with a separate mantissa error (gives 8.0). The AAP-multiply
    /// half-delivery (IMULU=low, IMULUD=high) is VALIDATED by the matching cases, not assumed.
    /// </summary>
    [TestFixture]
    public class MacroOracleFloatDivideCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public bool ExpectMatch = true;   // false = KNOWN-OPEN DIVF normalization gap
        }

        private static uint F(int v) => ND500Float.FromInt32(v);
        private static uint FF(float v) => ND500Float.FromIeee754Single(v);

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            // ---- bit-exact today (reciprocal + normalize agree with functional) ----
            c.Add(new Case { Label = "F1 / R2 (12/3=4)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(12); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 / R2 (7/2=3.5)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(7); s.A[1] = F(2); }) });
            c.Add(new Case { Label = "F1 / R2 (5/5=1)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(5); s.A[1] = F(5); }) });
            c.Add(new Case { Label = "F1 / R2 (-12/3=-4)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(-12); s.A[1] = F(3); }) });
            c.Add(new Case { Label = "F1 / R2 (12/-3=-4)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(12); s.A[1] = F(-3); }) });
            c.Add(new Case { Label = "F1 / R2 (0/7=0)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(0); s.A[1] = F(7); }) });

            // ---- FIXED 2026-07-26: DIVF power-of-two-divisor normalize (see _divfRecip2Normalize
            //      in CpuND5000UC). A power-of-two divisor (divisor mantissa == 0, reciprocal exactly
            //      2.0) took the short path DIVFI_U which omitted the mandatory +1 normalize, so the
            //      result came out exactly HALF. Modeling the AAP reciprocal-2.0 side-effect (set the
            //      quotient significand integer bit -> QUOT_EXP carries the +1) fixes all of these. ----
            c.Add(new Case { Label = "F1 / R2 (20/4=5)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(20); s.A[1] = F(4); }) });
            c.Add(new Case { Label = "F1 / R2 (1/8=0.125)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(1); s.A[1] = F(8); }) });
            c.Add(new Case { Label = "F1 / R2 (9/4=2.25)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(9); s.A[1] = F(4); }) });
            c.Add(new Case { Label = "F1 / R2 (3/0.125=24)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(3); s.A[1] = FF(0.125f); }) });

            // ---- FIXED 2026-08-09: the long-Newton-path remainder correction loop. The AAP output
            //      window for the two remainder words @024241/@024242 is the Q19 window (BM23 is an
            //      OCTAL bit number = bit 19): @024241 re-latches SC10 (remainder reference) and
            //      @024242 delivers q-hat*V to D,SC11 while Q keeps q-hat - so QUOT_UP/QUOT_DOWN
            //      finally steers by the true remainder sign. See the IMULU island in CpuND5000UC. ----
            c.Add(new Case { Label = "F1 / R2 (100/10=10)", Code = new byte[] { 0x7C, 0xD1 }, Seed = Seed(s => { s.A[0] = F(100); s.A[1] = F(10); }) });
            return c;
        }

        [Test]
        public void FloatDivideCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== float DIVIDE oracle (functional ND-500 vs microword B30 DIVF reciprocal) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-24} A1=0x{r.Micro.A[0]:X8}"
                    : $"[DIVERGE] {cs.Label,-24} func=0x{r.Functional.A[0]:X8} micro=0x{r.Micro.A[0]:X8}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// Regression guard: each case matches its recorded expectation (the exact cases stay exact;
        /// the known-open normalization cases stay diverged). Flip an ExpectMatch to true when the
        /// DIVF normalize fix lands.
        /// </summary>
        [Test]
        public void FloatDivideCorpus_MatchesExpectation()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.EqualTo(cs.ExpectMatch),
                    $"'{cs.Label}' expected match={cs.ExpectMatch} but got: func=0x{r.Functional.A[0]:X8} micro=0x{r.Micro.A[0]:X8} diff={r.Diff}");
            }
        }
    }
}
