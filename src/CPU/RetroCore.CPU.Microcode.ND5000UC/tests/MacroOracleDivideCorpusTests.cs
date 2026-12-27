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
    /// INTEGER WORD DIVIDE (opcode 0x78, "Wn /") — register-register form Wn / Rm.
    ///
    /// <para><b>ENCODING (resolved 2026-07-23):</b></para>
    /// The functional decoder (Emulated.HW instructions.json) and the golden vectors
    /// (RetroCore.CPU.ND500.Tests\TestData\JsonTests\Comprehensive\ARITHMETIC__div_.json) BOTH encode
    /// WORD divide as single-byte opcode <c>0x0078</c> (Divide.cs docstring "Wn / Hex 0x0078",
    /// instructions.json opcode 0x0078 = "/" variantNumber 2 = dataTypes[BY,H,W,F,D][2] = W).
    /// Byte divide is 0xFC4C (variant 0), half 0xFC50 (variant 1), float 0x007C (variant 3),
    /// DOUBLE 0x00E8 (variant 4). The microcode has one routine per width:
    /// DIVBY @002416 (=entry 1294), DIVHW @002423, DIVW @002430 (=entry 1304),
    /// DIVF @002501 (=entry 1345), DIVD @002516 (=entry 1358).
    ///
    /// The register-register operand byte 0xD1 selects source register R2 (=X2), matching the
    /// convention used by MacroOracleIntArithCorpusTests (W1 + R2 = 0x54 0xD1).
    ///
    /// The quotient goes to the register (X1); the REMAINDER is discarded (verified finding —
    /// integer DIVIDE keeps no remainder; MODULO is a separate instruction). This test pins the
    /// microword B30 quotient against known-correct signed arithmetic, and cross-checks against the
    /// functional CpuND500 answer key.
    /// </summary>
    [TestFixture]
    public class MacroOracleDivideCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public uint ExpectX1;   // known-correct signed 32-bit quotient in X1 (destination)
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

            // W1 / R2 (0x78 0xD1): X1 := X1 / X2 (signed word divide, quotient to X1)
            c.Add(new Case { Label = "W1 / R2 (1000/7=142)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 1000; s.X[1] = 7; }), ExpectX1 = 142 });
            c.Add(new Case { Label = "W1 / R2 (42/6=7)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 42; s.X[1] = 6; }), ExpectX1 = 7 });
            c.Add(new Case { Label = "W1 / R2 (-12/3=-4)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFF4; s.X[1] = 3; }), ExpectX1 = 0xFFFFFFFC });
            c.Add(new Case { Label = "W1 / R2 (12/-3=-4)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 12; s.X[1] = 0xFFFFFFFD; }), ExpectX1 = 0xFFFFFFFC });
            c.Add(new Case { Label = "W1 / R2 (-12/-3=4)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFF4; s.X[1] = 0xFFFFFFFD; }), ExpectX1 = 4 });
            c.Add(new Case { Label = "W1 / R2 (7/1000=0)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 7; s.X[1] = 1000; }), ExpectX1 = 0 });
            c.Add(new Case { Label = "W1 / R2 (1000000/1000=1000)", Code = new byte[] { 0x78, 0xD1 }, Seed = Seed(s => { s.X[0] = 1000000; s.X[1] = 1000; }), ExpectX1 = 1000 });

            return c;
        }

        [Test]
        public void DivideCorpus_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== word divide (0x78) micro vs functional vs known-correct ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                bool microOk = r.Micro.X[0] == cs.ExpectX1;
                report.AppendLine(
                    $"[{(microOk ? "MICRO-OK " : "MICRO-BAD")}] {cs.Label,-32} micro=0x{r.Micro.X[0]:X8} expect=0x{cs.ExpectX1:X8} func=0x{r.Functional.X[0]:X8} diff='{r.Diff}'");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        [Test]
        public void DivideCorpus_MicroResultsAreArithmeticallyCorrect()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Micro.X[0], Is.EqualTo(cs.ExpectX1),
                    $"'{cs.Label}' microword X1 must equal the known-correct quotient");
                // Both engines are now correct: the microword B30 (DIVW routine) and the functional
                // CpuND500 must fully agree (all registers + Z/S/C/O flags, P excluded).
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' micro vs functional divergence: {r.Diff}");
            }
        }
    }
}
