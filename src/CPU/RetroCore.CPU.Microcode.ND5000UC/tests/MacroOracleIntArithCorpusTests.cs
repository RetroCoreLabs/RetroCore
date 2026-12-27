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
    /// INTEGER (word) arithmetic validation in the REGISTER-REGISTER form:
    ///   W1 + R2 = 0x54 0xD1 -> ADD  (entry 183, plain ALU A+B)
    ///   W1 - R2 = 0x60 0xD1 -> SUB  (entry 184, plain ALU B-A)
    ///   W1 * R2 = 0x6C 0xD1 -> MULW (entry 1221, AAP2,IMUL integer product)
    ///
    /// <para><b>OPCODE MAP CORRECTION (2026-07-21):</b></para>
    /// Word add is 0x54 (functional decoder variantNumber 2 -> dataTypes[BY,H,W,F,D][2] = W), NOT
    /// 0x5C. The 0x5C block is DOUBLE add (variant 4 -> D) and now dispatches to ADDD (entry 1156);
    /// it is cross-checked in MacroOracleDoubleAddCorpusTests. This file previously used 0x5C for
    /// "word" add, which only worked because the dispatch map was mislabeled - corrected here.
    ///
    /// <para><b>Why this is a DIRECT-VALUE test, not a functional cross-check.</b></para>
    /// These opcodes are a KNOWN gap in the functional CpuND500 answer key: for the word in-place
    /// arithmetic forms (both the immediate form - see MacroOracleCorpusTests "ADD/SUB/MUL W1 const"
    /// OPEN DIVERGENCEs - AND, as this file established 2026-07-21, the register form) the functional
    /// interpreter leaves the destination register UNCHANGED. Running these through the oracle shows
    /// the diff (functional!=micro) reading e.g. <c>X1=00000002!=00000005</c> for 2+3: the MICROWORD
    /// B30 computes the correct 5, the FUNCTIONAL side is the one that does nothing. So the functional
    /// CPU cannot serve as the answer key for these instructions (the oracle docstring's explicit
    /// warning: a divergence is NOT automatically "microword is wrong" - here the microword is right).
    /// This gap is specific to these register in-place forms: the microword computes the correct
    /// value while the functional side does nothing, so the direct-value assertion (not the oracle)
    /// is the arbiter here. (Small positive operands make the datatype width immaterial to the value.)
    ///
    /// We therefore validate the microword datapath against KNOWN-CORRECT arithmetic values directly
    /// (2+3=5, 10-3=7, 7*6=42, ...), which is unambiguous. The functional value is captured in the
    /// report for documentation only. Flags (Z/S/C/O) are reported but NOT asserted here: the exact
    /// main-status semantics of the in-place word forms are not yet independently pinned, and this
    /// test refuses to encode a guess about them (per the honesty rule). Flag validation lands when
    /// the functional oracle implements these opcodes, or via a dedicated flag-semantics reference.
    /// </summary>
    [TestFixture]
    public class MacroOracleIntArithCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public uint ExpectX1;   // known-correct arithmetic result in X1 (the destination)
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

            // ---- W1 + R2 (0x54 0xD1): X1 := X1 + X2 ----
            c.Add(new Case { Label = "W1 + R2 (2+3)", Code = new byte[] { 0x54, 0xD1 }, Seed = Seed(s => { s.X[0] = 2; s.X[1] = 3; }), ExpectX1 = 5 });
            c.Add(new Case { Label = "W1 + R2 (5+-5=0)", Code = new byte[] { 0x54, 0xD1 }, Seed = Seed(s => { s.X[0] = 5; s.X[1] = 0xFFFFFFFB; }), ExpectX1 = 0 });
            c.Add(new Case { Label = "W1 + R2 (-7+2)", Code = new byte[] { 0x54, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFF9; s.X[1] = 2; }), ExpectX1 = 0xFFFFFFFB });
            c.Add(new Case { Label = "W1 + R2 (carry)", Code = new byte[] { 0x54, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFFF; s.X[1] = 1; }), ExpectX1 = 0 });
            c.Add(new Case { Label = "W1 + R2 (ovfl)", Code = new byte[] { 0x54, 0xD1 }, Seed = Seed(s => { s.X[0] = 0x7FFFFFFF; s.X[1] = 1; }), ExpectX1 = 0x80000000 });

            // ---- W1 - R2 (0x60 0xD1): X1 := X1 - X2 (word sub; 0x68 is D1 - double) ----
            c.Add(new Case { Label = "W1 - R2 (10-3)", Code = new byte[] { 0x60, 0xD1 }, Seed = Seed(s => { s.X[0] = 10; s.X[1] = 3; }), ExpectX1 = 7 });
            c.Add(new Case { Label = "W1 - R2 (3-3=0)", Code = new byte[] { 0x60, 0xD1 }, Seed = Seed(s => { s.X[0] = 3; s.X[1] = 3; }), ExpectX1 = 0 });
            c.Add(new Case { Label = "W1 - R2 (2-5 borrow)", Code = new byte[] { 0x60, 0xD1 }, Seed = Seed(s => { s.X[0] = 2; s.X[1] = 5; }), ExpectX1 = 0xFFFFFFFD });

            // ---- W1 * R2 (0x6C 0xD1): X1 := X1 * X2 (MULW, AAP2,IMUL; 0x74 is D1 * double) ----
            c.Add(new Case { Label = "W1 * R2 (7*6)", Code = new byte[] { 0x6C, 0xD1 }, Seed = Seed(s => { s.X[0] = 7; s.X[1] = 6; }), ExpectX1 = 42 });
            c.Add(new Case { Label = "W1 * R2 (-4*3)", Code = new byte[] { 0x6C, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFFC; s.X[1] = 3; }), ExpectX1 = 0xFFFFFFF4 });
            c.Add(new Case { Label = "W1 * R2 (x*0=0)", Code = new byte[] { 0x6C, 0xD1 }, Seed = Seed(s => { s.X[0] = 42; s.X[1] = 0; }), ExpectX1 = 0 });

            return c;
        }

        [Test]
        public void IntArithCorpus_MicroCorrectness_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== integer register-register arithmetic: microword B30 result vs functional (answer-key GAP) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                bool microOk = r.Micro.X[0] == cs.ExpectX1;
                report.AppendLine(
                    $"[{(microOk ? "MICRO-OK" : "MICRO-BAD")}] {cs.Label,-22} micro=0x{r.Micro.X[0]:X8} expect=0x{cs.ExpectX1:X8} functional=0x{r.Functional.X[0]:X8}");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The real validation: the microword B30 computes the correct signed 32-bit result for
        /// register-register ADD/SUB/MUL. This does NOT compare against the functional CPU (which
        /// does not implement these in-place forms - see class remarks); it pins the microword
        /// datapath against arithmetic ground truth.
        /// </summary>
        [Test]
        public void IntArithCorpus_MicroResultsAreArithmeticallyCorrect()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Micro.X[0], Is.EqualTo(cs.ExpectX1),
                    $"'{cs.Label}' microword X1 must equal the known-correct result");
            }
        }
    }
}
