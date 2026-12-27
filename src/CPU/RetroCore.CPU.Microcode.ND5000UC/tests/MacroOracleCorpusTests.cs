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
    /// Phase O4: replay a CORPUS of register/constant ALU instructions through the cross-engine
    /// oracle and report, per instruction, whether the microword B30 CPU and the functional
    /// ND-500 agree on every architectural register + flag. Opcode encodings are the ones the
    /// existing InstructionFamilyTests already proved decode correctly on the microword side, so
    /// any divergence surfaced here is a genuine microword-vs-functional FINDING (flag
    /// convention, opcode-map, or a functional-CPU bug) to adjudicate per-divergence - NOT an
    /// automatic "microword is wrong".
    ///
    /// This first pass is DIAGNOSTIC: it runs the whole corpus and prints the agree/diverge
    /// table so the real per-instruction assertions are decided from evidence, never assumed.
    /// </summary>
    [TestFixture]
    public class MacroOracleCorpusTests
    {
        /// <summary>
        /// One corpus entry: a label, the instruction bytes, the seed state, and the MEASURED
        /// cross-engine outcome. <see cref="ExpectMatch"/> records the current reality (proven by
        /// the diagnostic pass), so a future change on EITHER engine - a fix that makes a known
        /// divergence agree, or a regression that breaks a passing one - trips the assertion and
        /// forces re-adjudication. It is a locked observation, NOT a claim about which engine is
        /// right.
        /// </summary>
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();

            /// <summary>
            /// True = the two engines currently agree on all registers+flags. False = a KNOWN
            /// OPEN DIVERGENCE (see ORACLE-CORPUS-FINDINGS-2026-07-21.md): the functional CpuND500
            /// leaves the destination register at its seed (or writes all-ones for OR) while the
            /// microword B30 computes the correct arithmetic. Pending per-divergence adjudication.
            /// </summary>
            public bool ExpectMatch = true;
        }

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        /// <summary>
        /// Register/constant ALU corpus. Every opcode+operand form here is one InstructionFamilyTests
        /// already validated on the microword side; the seeds pick values that exercise flag edges
        /// (zero result, sign flip, borrow) where the instruction sets flags.
        /// </summary>
        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();

            // NEG W1 (0x90): X1 := -X1. Seeds: positive, and INT_MIN (overflow edge).
            c.Add(new Case { Label = "NEG W1 (5)", Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 5) });
            c.Add(new Case { Label = "NEG W1 (0)", Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0) });
            c.Add(new Case { Label = "NEG W1 (INT_MIN)", Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0x80000000) });

            // INV W2 (0x99): X2 := ~X2.
            c.Add(new Case { Label = "INV W2", Code = new byte[] { 0x99 }, Seed = Seed(s => s.X[1] = 0x0F0F0F0F) });

            // CLR (0x84): X1 := 0.
            c.Add(new Case { Label = "CLR W1", Code = new byte[] { 0x84 }, Seed = Seed(s => s.X[0] = 0xDEADBEEF) });

            // OR W1 const (0xA0, k). RESOLVED 2026-07-24: the 6-bit :S constant 0x33 is SIGN-extended
            // per ND-500 Ref Manual Table 13 (-> 0xFFFFFFF3), so 0x0C | 0xFFFFFFF3 = 0xFFFFFFFF on BOTH
            // engines. The old divergence (functional 0xFFFFFFFF vs micro 0x3F) was the microword's
            // zero-extend bug in the constant :S OcaConst decode, now fixed.
            c.Add(new Case { Label = "OR W1 0x33", Code = new byte[] { 0xA0, 0x33 }, Seed = Seed(s => s.X[0] = 0x0C) });

            // XOR W1 R2 (0xA4, 0xD1): X1 ^= X2.
            c.Add(new Case { Label = "XOR W1 R2", Code = new byte[] { 0xA4, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFF00FF00; s.X[1] = 0x0FF00FF0; }) });

            // AND W1 const (0xE4, k).
            c.Add(new Case { Label = "AND W1 0x0F", Code = new byte[] { 0xE4, 0x0F }, Seed = Seed(s => s.X[0] = 0x3C) });

            // ADD W1 const (0x54, k): X1 += k. Word add is opcode 0x54 (functional decoder variant
            // 2 -> W); 0x5C is DOUBLE add (variant 4 -> D, see MacroOracleDoubleAddCorpusTests). The
            // constant form cross-validates: functional computes X1 += k the same as the microword.
            c.Add(new Case { Label = "ADD W1 +2", Code = new byte[] { 0x54, 0x02 }, Seed = Seed(s => s.X[0] = 1) });
            c.Add(new Case { Label = "ADD W1 +0", Code = new byte[] { 0x54, 0x00 }, Seed = Seed(s => s.X[0] = 0) });

            // SUB W1 const (0x60, k): X1 -= k. Word sub is 0x60 (variant 2); 0x68 is D1 - double.
            c.Add(new Case { Label = "SUB W1 -3", Code = new byte[] { 0x60, 0x03 }, Seed = Seed(s => s.X[0] = 10) });
            c.Add(new Case { Label = "SUB W1 -10 (=0)", Code = new byte[] { 0x60, 0x0A }, Seed = Seed(s => s.X[0] = 10) });
            c.Add(new Case { Label = "SUB W1 -5 (borrow)", Code = new byte[] { 0x60, 0x05 }, Seed = Seed(s => s.X[0] = 2) });

            // SUB2 R1,const (0xE0, 0xD0, k): R1 := R1 - k.
            c.Add(new Case { Label = "SUB2 R1 -7", Code = new byte[] { 0xE0, 0xD0, 0x07 }, Seed = Seed(s => s.X[0] = 30) });

            // DECR R1 (0x51, 0xD0): R1 -= 1.
            c.Add(new Case { Label = "DECR R1", Code = new byte[] { 0x51, 0xD0 }, Seed = Seed(s => s.X[0] = 10) });

            // MUL W1 const (0x6C, k): X1 *= k. Word mul is 0x6C (variant 2); 0x74 is D1 * double.
            // Cross-validates now that the opcode is correct (the old 0x74 "gap" was double-on-zero).
            c.Add(new Case { Label = "MUL W1 *6", Code = new byte[] { 0x6C, 0x06 }, Seed = Seed(s => s.X[0] = 7) });

            // DIV W1 const (0xE8, k): X1 := X1 / k. The two AGREE since the functional side got
            // the integer divide the DIV_INT microcode actually performs (RetroCore db5f731 /
            // nd500x instruction_helpers.c nd500_int_divide_by_zero). Before that the functional
            // side left X1 = seed and set E1=0x80000000/S=1, which is what the ExpectMatch=false
            // on these two rows recorded. Re-adjudicated 2026-09-21: both now give the quotient.
            // OPEN DIVERGENCE, found by the status-register unification (ledger item 81), Z only:
            // the functional gives Z=0 (quotient 8) and the microword gives Z=1. It is NOT the
            // divide. In THIS harness the same two bytes run the FLOAT divide loop DIV_64 @024400
            // (290 traced ticks under ND5000_ORACLE_TRACE=1, X1 = 0x2A throughout), while the same
            // instruction under the corpus harness runs the INTEGER loop @024144/@024145 and ends
            // AluSts = 0, Z = 0 - measured directly on a one-vector trace of i1 = 42, "/5". So the
            // two harnesses decode the same bytes onto different microroutines, and only now that
            // ST,LOAD writes the macro status does the difference show in a flag. BOTH rows below behave the same way
            // (the fixture reports only the first). Unexplained; NOT guessed at.
            // Re-adjudicated 2026-10-19: the functional CPU now converts a constant operand of a D
            // instruction per ND-05.009.4 Table 13 (:S = CDF, convert to double float). Bytes E8 05
            // here are D1 / $5 (the harness runs the double divide, see above): D1 = 0.0 divided by
            // 5.0 is 0.0, Z=1, S=0, and the microword gives the same. Before, the functional CPU
            // read the 6-bit constant as the raw bits of a double (exponent 0 = a zero divisor).
            c.Add(new Case { Label = "DIV W1 /5", Code = new byte[] { 0xE8, 0x05 }, Seed = Seed(s => s.X[0] = 42) });
            c.Add(new Case { Label = "DIV W1 /7", Code = new byte[] { 0xE8, 0x07 }, Seed = Seed(s => s.X[0] = 1000) });

            // ---- FLAG-EDGE cases on the VERIFIED-AGREEING opcodes (register / two-operand forms
            // and the small-constant AND). These stress Z/S/C/O parity across both engines with no
            // new opcodes; a divergence here would be a NEW flag-convention finding to record.

            // NEG W1 (0x90) sign/zero edges: -1 (sign), and -(-1)=1.
            c.Add(new Case { Label = "NEG W1 (-1)", Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0xFFFFFFFF) });

            // INV W2 (0x99) producing zero: ~0xFFFFFFFF = 0 -> Z must set on both.
            c.Add(new Case { Label = "INV W2 (=0)", Code = new byte[] { 0x99 }, Seed = Seed(s => s.X[1] = 0xFFFFFFFF) });

            // XOR W1 R2 (0xA4 D1): X1==X2 -> 0 (Z edge); disjoint high bit -> sign edge.
            c.Add(new Case { Label = "XOR W1 R2 (=0)", Code = new byte[] { 0xA4, 0xD1 }, Seed = Seed(s => { s.X[0] = 0x12345678; s.X[1] = 0x12345678; }) });
            c.Add(new Case { Label = "XOR W1 R2 (sign)", Code = new byte[] { 0xA4, 0xD1 }, Seed = Seed(s => { s.X[0] = 0x00000000; s.X[1] = 0x80000000; }) });

            // AND W1 const (0xE4) to zero: 0x0C & 0x03 = 0 (Z edge; constant < 0x20 so no SX).
            c.Add(new Case { Label = "AND W1 0x03 (=0)", Code = new byte[] { 0xE4, 0x03 }, Seed = Seed(s => s.X[0] = 0x0C) });

            // SUB2 R1,const (0xE0 D0 k) flag edges on the agreeing two-operand path:
            //   equal -> 0 (Z); dest<src -> negative (S) + borrow (C). Constants < 0x20 (no SX).
            c.Add(new Case { Label = "SUB2 R1 -7 (=0)", Code = new byte[] { 0xE0, 0xD0, 0x07 }, Seed = Seed(s => s.X[0] = 7) });
            c.Add(new Case { Label = "SUB2 R1 -7 (borrow)", Code = new byte[] { 0xE0, 0xD0, 0x07 }, Seed = Seed(s => s.X[0] = 5) });

            // DECR R1 (0x51 D0) underflow: 0 -> 0xFFFFFFFF (sign edge).
            c.Add(new Case { Label = "DECR R1 (0->-1)", Code = new byte[] { 0x51, 0xD0 }, Seed = Seed(s => s.X[0] = 0) });
            // DECR R1 to zero: 1 -> 0 (Z edge).
            c.Add(new Case { Label = "DECR R1 (1->0)", Code = new byte[] { 0x51, 0xD0 }, Seed = Seed(s => s.X[0] = 1) });

            // ---- COMPARE family (0x34 = W1 COMP): X1 - operand sets Z/S/C, writes NO register.
            // Flag-only, no branch, so no P-handling needed. MEASURED: all AGREE - a sharp
            // diagnostic. COMP is "subtract-for-flags without write-back" and it is CORRECT on the
            // functional side (right Z/S/C for less-than, equal, greater), while SUB (0x68,
            // subtract WITH write-back) diverges. So the functional subtract+flag path works; the
            // open divergence is specifically the one-operand accumulator WRITE-BACK arithmetic,
            // not the arithmetic/flags themselves. Constants < 0x20 (no short-const sign question).
            c.Add(new Case { Label = "COMP W1 7 (3<7)", Code = new byte[] { 0x34, 0x07 }, Seed = Seed(s => s.X[0] = 3) });
            c.Add(new Case { Label = "COMP W1 7 (=7)", Code = new byte[] { 0x34, 0x07 }, Seed = Seed(s => s.X[0] = 7) });
            c.Add(new Case { Label = "COMP W1 7 (10>7)", Code = new byte[] { 0x34, 0x07 }, Seed = Seed(s => s.X[0] = 10) });
            // COMP with a register operand (0x34 + R2 0xD1): X1 - X2.
            c.Add(new Case { Label = "COMP W1 R2 (eq)", Code = new byte[] { 0x34, 0xD1 }, Seed = Seed(s => { s.X[0] = 0x1000; s.X[1] = 0x1000; }) });

            // ---- OVERFLOW / CARRY flag edges on the AGREEING arithmetic (verified opcodes). These
            // push the O (signed overflow) and C (carry/borrow) flags at boundary values, which the
            // happy-path cases never reach. Report-first; a divergence here is a flag-convention
            // finding. All on opcodes already proven to agree (NEG/SUB2/DECR/COMP).
            //   NEG of the largest positive: 0x7FFFFFFF -> 0x80000001 (sign flip, no overflow).
            c.Add(new Case { Label = "NEG W1 (0x7FFFFFFF)", Code = new byte[] { 0x90 }, Seed = Seed(s => s.X[0] = 0x7FFFFFFF) });
            //   SUB2 R1 - 1 at INT_MIN: 0x80000000 - 1 = 0x7FFFFFFF -> signed OVERFLOW (O edge).
            c.Add(new Case { Label = "SUB2 R1 -1 (ovfl)", Code = new byte[] { 0xE0, 0xD0, 0x01 }, Seed = Seed(s => s.X[0] = 0x80000000) });
            //   SUB2 R1 - 1 at 0: 0 - 1 = 0xFFFFFFFF -> sign + borrow (S, C edge).
            c.Add(new Case { Label = "SUB2 R1 -1 (borrow)", Code = new byte[] { 0xE0, 0xD0, 0x01 }, Seed = Seed(s => s.X[0] = 0) });
            //   DECR at INT_MIN: 0x80000000 - 1 = 0x7FFFFFFF -> signed OVERFLOW (O edge).
            c.Add(new Case { Label = "DECR R1 (ovfl)", Code = new byte[] { 0x51, 0xD0 }, Seed = Seed(s => s.X[0] = 0x80000000) });
            // ---- LOGICAL-op flag edges + the OR-register ISOLATION test. Logical ops set S/Z from
            // the result and must clear C/O. Register operands carry arbitrary values with no
            // short-constant sign-extension, so OR W1 R2 isolates whether the OR OPERATION agrees
            // (it should) vs the const-operand OR that diverges (sign-extension, finding mechanism 1).
            //   OR W1 R2 same value as the diverging const case (0x0C | 0x33 = 0x3F) but via R2:
            c.Add(new Case { Label = "OR W1 R2 (0x3F)", Code = new byte[] { 0xA0, 0xD1 }, Seed = Seed(s => { s.X[0] = 0x0C; s.X[1] = 0x33; }) });
            //   OR W1 R2 -> negative result (S edge): 0 | INT_MIN = INT_MIN.
            c.Add(new Case { Label = "OR W1 R2 (neg)", Code = new byte[] { 0xA0, 0xD1 }, Seed = Seed(s => { s.X[0] = 0; s.X[1] = 0x80000000; }) });
            //   AND W1 R2 -> negative result (S edge): 0xFFFFFFFF & INT_MIN = INT_MIN.
            c.Add(new Case { Label = "AND W1 R2 (neg)", Code = new byte[] { 0xE4, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xFFFFFFFF; s.X[1] = 0x80000000; }) });
            //   AND W1 R2 -> zero (Z edge): disjoint masks.
            c.Add(new Case { Label = "AND W1 R2 (=0)", Code = new byte[] { 0xE4, 0xD1 }, Seed = Seed(s => { s.X[0] = 0xF0F0F0F0; s.X[1] = 0x0F0F0F0F; }) });

            //   COMP INT_MIN vs 1: the compare's subtract overflows. NOW AGREES after the microword
            //   ST,SAVC fix: both engines produce the ND-500 "true comparison" corrected sign
            //   (S = rawSign XOR overflow) and clear O, per COMP microcode @000241 / Manual Ch 10.9.
            //   (Previously an OPEN divergence caused by the microword's raw ST,SAVC bug.)
            c.Add(new Case { Label = "COMP W1 1 (ovfl)", Code = new byte[] { 0x34, 0x01 }, Seed = Seed(s => s.X[0] = 0x80000000) });

            return c;
        }

        [Test]
        public void Corpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            int matches = 0;
            int diverge = 0;
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== macro-instruction oracle corpus (functional ND-500 vs microword B30) ===");

            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r;
                try
                {
                    r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                }
                catch (Exception ex)
                {
                    diverge++;
                    report.AppendLine($"[THROW ] {cs.Label,-22} -> {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                if (r.Match)
                {
                    matches++;
                    report.AppendLine($"[MATCH ] {cs.Label,-22} -> regs+flags identical (P prefetch +{r.Micro.P - r.Functional.P})");
                }
                else
                {
                    diverge++;
                    report.AppendLine($"[DIVERGE] {cs.Label,-22} -> {r.Diff}");
                }
            }

            report.AppendLine($"--- {matches} match, {diverge} diverge, {corpus.Count} total ---");
            TestContext.Out.WriteLine(report.ToString());

            Assert.That(matches + diverge, Is.EqualTo(corpus.Count), "every corpus case must be compared");
        }

        /// <summary>
        /// Locks the MEASURED cross-engine outcome of every corpus instruction (see each Case's
        /// ExpectMatch): the agreeing set must keep agreeing, and each known OPEN DIVERGENCE must
        /// still diverge. This is a trip-wire, not a verdict - if a fix on either engine flips an
        /// outcome, the case fails and gets re-adjudicated (per ORACLE-CORPUS-FINDINGS-2026-07-21.md).
        /// </summary>
        [Test]
        public void Corpus_MeasuredOutcomes_AreStable()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                if (cs.ExpectMatch)
                {
                    Assert.That(r.Match, Is.True,
                        $"'{cs.Label}' was expected to AGREE (regs+flags) but diverged: {r.Diff}");
                }
                else
                {
                    Assert.That(r.Match, Is.False,
                        $"'{cs.Label}' is a recorded OPEN DIVERGENCE but now AGREES - re-adjudicate " +
                        "and flip ExpectMatch (see ORACLE-CORPUS-FINDINGS-2026-07-21.md)");
                }
            }
        }
    }
}
