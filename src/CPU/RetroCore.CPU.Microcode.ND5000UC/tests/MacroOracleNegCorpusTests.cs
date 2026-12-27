//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// NEG (negate register in place) cross-check: functional CpuND500 vs microword B30.
    /// ND-500 Ref Manual 10.12: integer NEG = two's complement (-Rn -> Rn); BY/H clear the upper
    /// register; "Integer overflow iff the greatest negative integer is negated. Carry is zero
    /// except when integer zero is negated." Float NEG = flip the sign bit. Status: negated==0 -> Z,
    /// result signbit -> S, carry -> C, overflow -> O.
    ///
    /// <para>OPCODES (from Neg.cs / instructions.json): BYn NEG=0xFE08+(n-1), Hn NEG=0xFE0C+(n-1),
    /// Wn NEG=0x0090+(n-1), Fn NEG=0x0094+(n-1). Register operates IN PLACE.</para>
    ///
    /// This is a REPORT-first test (prints micro-vs-func per case) so the exact NEG divergence the
    /// sweep flags (ARITHMETIC_neg match3 diverge2) can be adjudicated vs the manual/microcode.
    /// </summary>
    [TestFixture]
    public class MacroOracleNegCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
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
            // Integer W NEG (0x90) - the manual's carry/overflow rules live here.
            c.Add(new Case { Label = "W1 NEG 0",        Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0u) });
            c.Add(new Case { Label = "W1 NEG 5",        Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 5u) });
            c.Add(new Case { Label = "W1 NEG -1",       Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0xFFFFFFFFu) });
            c.Add(new Case { Label = "W1 NEG INT_MIN",  Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0x80000000u) });
            // Integer BY NEG (0xFE08) - byte width; overflow at 0x80, upper bits cleared.
            c.Add(new Case { Label = "BY1 NEG 0",       Code = new byte[] { 0xFE, 0x08 }, Seed = Seed(s => s.X[0] = 0u) });
            c.Add(new Case { Label = "BY1 NEG 1",       Code = new byte[] { 0xFE, 0x08 }, Seed = Seed(s => s.X[0] = 1u) });
            c.Add(new Case { Label = "BY1 NEG 0x80",    Code = new byte[] { 0xFE, 0x08 }, Seed = Seed(s => s.X[0] = 0x80u) });
            // Integer H NEG (0xFE0C).
            c.Add(new Case { Label = "H1 NEG 0",        Code = new byte[] { 0xFE, 0x0C }, Seed = Seed(s => s.X[0] = 0u) });
            c.Add(new Case { Label = "H1 NEG 0x8000",   Code = new byte[] { 0xFE, 0x0C }, Seed = Seed(s => s.X[0] = 0x8000u) });
            // Float NEG (0x94) - flip sign bit; NEG of +0.0 -> -0.0 (0x80000000), S=1.
            c.Add(new Case { Label = "F1 NEG 0.0",      Code = new byte[] { 0x94 }, Seed = Seed(s => s.A[0] = 0u) });
            c.Add(new Case { Label = "F1 NEG raw",      Code = new byte[] { 0x94 }, Seed = Seed(s => s.A[0] = 0x40000000u) });
            return c;
        }

        [Test]
        public void NegCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== NEG oracle (functional ND-500 vs microword B30) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-16} micro(X1={r.Micro.X[0]:X8} Z{r.Micro.Zro} S{r.Micro.Sgn} C{r.Micro.Cry} O{r.Micro.Ovfl})"
                    : $"[DIVERGE] {cs.Label,-16} micro(X1={r.Micro.X[0]:X8} A1={r.Micro.A[0]:X8} Z{r.Micro.Zro} S{r.Micro.Sgn} C{r.Micro.Cry} O{r.Micro.Ovfl}) "
                      + $"func(X1={r.Functional.X[0]:X8} A1={r.Functional.A[0]:X8} Z{r.Functional.Zro} S{r.Functional.Sgn} C{r.Functional.Cry} O{r.Functional.Ovfl}) -> {r.Diff}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// INTEGER NEG: hard-assert the manual-derived (Ref 10.12) result + Z/S/C/O against BOTH
        /// engines AND require cross-engine match. Covers the WORD path (incl. INT_MIN overflow) plus
        /// BY/H neg. The SUB-WORD overflow cases (BY 0x80 / H 0x8000) exercise the ST,SAVA
        /// WIDTH-CORRECT overflow fix: the microword ST,SAVA now saves the datatype-width overflow
        /// (MOvflWidth), so NEG of the greatest-negative BYTE/HALF sets O=1, matching the manual and
        /// the functional CpuND500 (previously the microword saved 32-bit overflow -> O=0).
        /// </summary>
        [TestCase("W1 NEG 0",       new byte[] { 0x90 },       0x00000000u, 1, 0, 1, 0)]  // -0=0: Z1 C1(neg zero) S0 O0
        [TestCase("W1 NEG 5",       new byte[] { 0x90 },       0xFFFFFFFBu, 0, 1, 0, 0)]  // -5: S1
        [TestCase("W1 NEG INT_MIN", new byte[] { 0x90 },       0x80000000u, 0, 1, 0, 1)]  // greatest -ve: O1 (32-bit)
        [TestCase("BY1 NEG 0",      new byte[] { 0xFE, 0x08 }, 0x00000000u, 1, 0, 1, 0)]
        [TestCase("BY1 NEG 1",      new byte[] { 0xFE, 0x08 }, 0x000000FFu, 0, 1, 0, 0)]  // -1 byte = 0xFF
        [TestCase("BY1 NEG 0x80",   new byte[] { 0xFE, 0x08 }, 0x00000080u, 0, 1, 0, 1)]  // greatest -ve BYTE: O1 (width-correct)
        [TestCase("H1 NEG 0x8000",  new byte[] { 0xFE, 0x0C }, 0x00008000u, 0, 1, 0, 1)]  // greatest -ve HALF: O1 (width-correct)
        public void NegInteger_ManualDerived(string label, byte[] code, uint expReg,
            int expZ, int expS, int expC, int expO)
        {
            // Seed I1 with the value implied by the label's arithmetic (parsed here to keep the
            // TestCase rows terse and readable).
            uint seedVal = label.EndsWith("NEG 0") ? 0u
                         : label.Contains("NEG 5") ? 5u
                         : label.Contains("INT_MIN") ? 0x80000000u
                         : label.Contains("NEG 1") ? 1u
                         : label.Contains("0x8000") ? 0x8000u   // check 0x8000 BEFORE 0x80 (substring)
                         : label.Contains("0x80") ? 0x80u : 0u;
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = seedVal;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed);
            Assert.That(r.Match, Is.True, $"'{label}' micro vs functional diverged: {r.Diff}");
            // Manual-derived hard asserts on BOTH engines (defeats a shared bug).
            Assert.That(r.Micro.X[0], Is.EqualTo(expReg), $"'{label}' micro I1");
            Assert.That(r.Functional.X[0], Is.EqualTo(expReg), $"'{label}' func I1");
            Assert.That(r.Micro.Zro, Is.EqualTo(expZ), $"'{label}' micro Z");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expS), $"'{label}' micro S");
            Assert.That(r.Micro.Cry, Is.EqualTo(expC), $"'{label}' micro C");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(expO), $"'{label}' micro O");
            Assert.That(r.Functional.Ovfl, Is.EqualTo(expO), $"'{label}' func O");
        }

        // OPEN (2026-07-24): F1 NEG 0.0 - functional makes -0.0 (0x80000000, S=1) per manual 10.12
        // "invert sign bit"; microword writes +0.0 (0, S=0). The microcode NEG_F @003244
        // (ALUF,XOR A,BM37=0x80000000 B,SC5) should XOR-in the sign bit -> 0x80000000 for a zero
        // input, so the microword emitting 0 is a SUSPECTED emulator bug in the NEG_F zero path
        // (NOT adjudicated as real +0.0 behavior). Left unasserted pending investigation - see
        // project_nd5000_validation_roadmap. Nonzero float NEG (F1 NEG raw) already matches.
    }
}
