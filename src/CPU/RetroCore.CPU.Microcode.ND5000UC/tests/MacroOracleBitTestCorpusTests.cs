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
    /// BIT-datatype (BI) TEST / COMPARE carry-flag cross-check: the functional CpuND500 and the
    /// microword B30 CpuND5000UC must AGREE that the C (carry) flag is <b>0</b> for BI TEST and BI
    /// COMP.
    ///
    /// <para><b>THE TWO BI INSTRUCTIONS DIFFER (ground truth = real ND-5000 B30 microcode):</b></para>
    /// <list type="bullet">
    /// <item><b>TEST-BI</b> (CS 003242-&gt;003243): <c>ALU,B-A CRY,ONE A,BM10(=256) B,SC5 ST,SAVC</c>.
    /// A=BM10=256, B=SC5 (the isolated bit, 0/1). B-A = SC5-256 ALWAYS borrows, so C=0
    /// <b>unconditionally</b>. The manual 10.11 generic "1 -&gt; C (integer)" does NOT hold for the BI
    /// width - the microcode is authoritative. Functional Test.cs was corrected to clear C for
    /// DataType.BI. Both engines now read C=0 -&gt; MATCH.</item>
    /// <item><b>COMP-BI</b> (CS 003232-&gt;003233-&gt;003234): 003234 <c>ALU,B-A ... A,SC5 B,SC6</c> =
    /// operand_bit - reg_bit; C = no-borrow = the STANDARD compare carry <c>reg_bit &gt;= operand_bit</c>
    /// - DATA-DEPENDENT, NOT a constant. So COMP-BI is left on Comp.cs's existing unsigned
    /// <c>regValue &gt;= operand</c> carry (verified flag-identical with the microword C per-case). The
    /// TEST_BI C=0 adjudication deliberately does NOT extend to COMP-BI. This corpus proves C
    /// genuinely tracks the microcode per-instruction, not a blanket 0.</item>
    /// </list>
    /// <para><b>COMP-BI S flag - RESOLVED 2026-07-24 (was a micro-vs-functional divergence):</b> the
    /// true-comparison sign for BI is the BYTE sign (0x80) of the single-bit diff reg-op, because the
    /// microword COMP_BI @003234 subtracts <c>TYP,BY</c> (a byte). So S = (reg &lt; op) = [0,0,1,0]
    /// across the four combos. Functional Comp.cs used bit 0 (0x01) and wrongly reported S=1 for the
    /// +1 diff (1 vs 0); nd500x's <c>nd500_is_negative(BI)</c> returned false always and missed 0&lt;1.
    /// Both were fixed to the microword's byte sign; all four COMP-BI cases now assert S AND require
    /// full cross-engine match.</para>
    ///
    /// <para><b>OPCODE MAP (verified from the functional decoder / instructions.json):</b></para>
    /// BI TEST = single-byte 0x41 (TEST datatypes BI,BY,H,W,F,D = 0x41..0x46), one operand.
    ///   Operand 0xC1 = local:B, 1-byte displacement -&gt; EA = B (see InstructionFamilyTests.TestBi_*).
    /// BI COMP = two-byte 0xFC18 (COMP base: 0xFC18..1B = BI1..BI4, 0xFC1C..1F = H1..H4 - mirrors
    ///   CompByteHalfBoundaryTests' H1 COMP 0xFC 0x1C 0xD1); operand 0xD1 = register R2 -&gt; R1 - R2.
    /// </summary>
    [TestFixture]
    public class MacroOracleBitTestCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public uint BReg;                                     // base register B (for memory operands)
            public MacroInstructionOracle.MemCell[]? MemSeed;     // matched data-memory seed (both engines)
            // MANUAL-DERIVED expected flags (-1 = do not assert). Each is hard-asserted against BOTH
            // engines (micro AND functional), so a shared bug where the two engines agree on a WRONG
            // value cannot pass. See the per-case // ND-500 Ref Manual citations in BuildCorpus.
            public int ExpectZ = -1;
            public int ExpectC = -1;
            public int ExpectS = -1;
            public int ExpectO = -1;
            // When true, also require the full-state RunBoth cross-engine MATCH (micro == functional
            // across ALL flags/regs). Set false for the one COMP-BI case with a KNOWN, reported
            // micro-vs-functional S divergence (its S is left un-asserted below).
            public bool RequireCrossEngineMatch = true;
        }

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        // Data-memory base address for the BI TEST memory operand (EA = B). Big-endian byte seeded
        // identically into both engines by MacroInstructionOracle.RunBoth.
        private const uint MemBase = 0x6000;

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();

            // ================= BI TEST b.0 (0x41 0xC1 0x00): operand bit 0 tested against zero. =========
            // ND-500 Ref Manual 10.11 (TEST): "result = 0 -> Z; result.signbit XOR Overflow -> S;
            // 1 -> C (integer)". The "1 -> C" is OVERRIDDEN for BI by microcode TEST_BI CS 003243
            // (ALU,B-A A=BM10=256 B=SC5 -> SC5-256 ALWAYS borrows) => C = 0 CONSTANT for both bit
            // values. S: BI is a 1-bit UNSIGNED datatype (bit value 0/1, no sign) -> S = 0; both
            // engines' ST,SAVC yields S=0. O: not listed by 10.11 -> cleared -> O = 0.
            c.Add(new Case
            {
                // bit0 = 1 -> result nonzero -> Z=0; C=0 (CS 003243); S=0; O=0.
                Label = "BI TEST b.0 (bit=1)",
                Code = new byte[] { 0x41, 0xC1, 0x00 },
                Seed = new MacroOracleState(),
                BReg = MemBase,
                MemSeed = new[] { new MacroInstructionOracle.MemCell(MemBase, 1, 0x01) },
                ExpectZ = 0, ExpectC = 0, ExpectS = 0, ExpectO = 0,
            });
            c.Add(new Case
            {
                // bit0 = 0 -> result zero -> Z=1; C=0 (CS 003243, CONSTANT - the whole point); S=0; O=0.
                Label = "BI TEST b.0 (bit=0)",
                Code = new byte[] { 0x41, 0xC1, 0x00 },
                Seed = new MacroOracleState(),
                BReg = MemBase,
                MemSeed = new[] { new MacroInstructionOracle.MemCell(MemBase, 1, 0x00) },
                ExpectZ = 1, ExpectC = 0, ExpectS = 0, ExpectO = 0,
            });

            // ================= BI COMP R1 - R2 (0xFC18 0xD1): register bit compare. ====================
            // ND-500 Ref Manual 10.9 (COMP): "result = 0 -> Z; result.signbit XOR Overflow -> S;
            // C = 1 if NO borrow (reg >= operand unsigned)". Microcode COMP_BI CS 003234
            // (ALU,B-A A=SC5=reg_bit B=SC6=operand_bit -> operand-reg) confirms C = no-borrow of the
            // bit subtraction = (reg_bit >= operand_bit). This makes C DATA-DEPENDENT: 1,1,0,1 across
            // the four combos (NOT the constant 0 of TEST-BI) - the C column is asserted below to
            // DIFFER. Z = (reg_bit == operand_bit). O = 0 (single-bit values never overflow a subtract).
            //
            // S per 10.9 (signbit XOR overflow) where "signbit" is the BYTE sign of reg-op (microcode
            // COMP_BI @003234 subtracts TYP,BY): S=(reg<op)=[0,0,1,0]. All four combos assert S and
            // require cross-engine match (the (1 vs 0) case was the resolved divergence).
            // 0/0: reg==operand -> Z=1; reg>=operand -> C=1; result 0 -> S=0; O=0.
            c.Add(new Case { Label = "BI1 COMP R2 (0 vs 0)", Code = new byte[] { 0xFC, 0x18, 0xD1 }, Seed = Seed(s => { s.X[0] = 0; s.X[1] = 0; }), ExpectZ = 1, ExpectC = 1, ExpectS = 0, ExpectO = 0 });
            // 1/0: reg!=operand -> Z=0; reg>=operand -> C=1; reg=1 is NOT < op=0 -> S=0; O=0.
            // (Was a KNOWN micro-vs-functional S divergence; RESOLVED 2026-07-24: BI COMP sign is
            //  the BYTE sign of reg-op per microcode COMP_BI @003234 TYP,BY, so +1 diff -> S=0.
            //  Functional Comp.cs was fixed 0x01->0x80; all 3 cores now agree S=[0,0,1,0].)
            c.Add(new Case { Label = "BI1 COMP R2 (1 vs 0)", Code = new byte[] { 0xFC, 0x18, 0xD1 }, Seed = Seed(s => { s.X[0] = 1; s.X[1] = 0; }), ExpectZ = 0, ExpectC = 1, ExpectS = 0, ExpectO = 0 });
            // 0/1: reg!=operand -> Z=0; reg<operand -> C=0 (borrow); result negative -> S=1; O=0.
            c.Add(new Case { Label = "BI1 COMP R2 (0 vs 1)", Code = new byte[] { 0xFC, 0x18, 0xD1 }, Seed = Seed(s => { s.X[0] = 0; s.X[1] = 1; }), ExpectZ = 0, ExpectC = 0, ExpectS = 1, ExpectO = 0 });
            // 1/1: reg==operand -> Z=1; reg>=operand -> C=1; result 0 -> S=0; O=0.
            c.Add(new Case { Label = "BI1 COMP R2 (1 vs 1)", Code = new byte[] { 0xFC, 0x18, 0xD1 }, Seed = Seed(s => { s.X[0] = 1; s.X[1] = 1; }), ExpectZ = 1, ExpectC = 1, ExpectS = 0, ExpectO = 0 });

            return c;
        }

        [Test]
        public void BitTestCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== BI TEST/COMP oracle (functional ND-500 vs microword B30, CS 003243 C=0) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed, cs.BReg, cs.MemSeed, null);
                report.AppendLine($"{(r.Match ? "[MATCH ]" : "[DIVERGE]")} {cs.Label,-32} "
                    + $"micro(Z{r.Micro.Zro} S{r.Micro.Sgn} C{r.Micro.Cry} O{r.Micro.Ovfl}) "
                    + $"func(Z{r.Functional.Zro} S{r.Functional.Sgn} C{r.Functional.Cry} O{r.Functional.Ovfl})"
                    + (r.Match ? "" : $" -> {r.Diff}"));
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// HARD-ASSERT the manual-derived expected flags against BOTH engines (a shared bug where the
        /// two engines agree on a WRONG value cannot pass), AND assert cross-engine agreement.
        /// <list type="bullet">
        /// <item>TEST-BI: C = 0 CONSTANT across both bit values (Ref Manual 10.11 "1 -&gt; C" overridden
        /// by microcode TEST_BI CS 003243 SC5-256 always-borrow); Z tracks the bit; S=0; O=0.</item>
        /// <item>COMP-BI: C = (reg_bit &gt;= operand_bit) DATA-DEPENDENT = 1,1,0,1 across the four combos
        /// (Ref Manual 10.9 no-borrow / microcode COMP_BI CS 003234) - the C column DIFFERS, proving C
        /// is not a blanket 0; Z = (reg_bit==operand_bit); S per 10.9; O=0.</item>
        /// </list>
        /// COMP-BI S = BYTE sign of reg-op (microcode COMP_BI @003234 TYP,BY) = (reg&lt;op) = [0,0,1,0];
        /// all four combos assert S and require cross-engine match (the 1-vs-0 divergence is resolved).
        /// </summary>
        [Test]
        public void BitTestCorpus_FunctionalAndMicrowordAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed, cs.BReg, cs.MemSeed, null);

                // (1) Cross-engine: micro must equal functional across ALL flags/regs, except the one
                //     case carrying the reported open S divergence.
                if (cs.RequireCrossEngineMatch)
                {
                    Assert.That(r.Match, Is.True,
                        $"'{cs.Label}' micro vs functional diverged: '{r.Diff}'");
                }

                // (2) Manual-derived HARD asserts - both engines must equal the manual value per flag.
                AssertFlag(cs.Label, "Z", cs.ExpectZ, r.Micro.Zro, r.Functional.Zro);
                AssertFlag(cs.Label, "C", cs.ExpectC, r.Micro.Cry, r.Functional.Cry);
                AssertFlag(cs.Label, "S", cs.ExpectS, r.Micro.Sgn, r.Functional.Sgn);
                AssertFlag(cs.Label, "O", cs.ExpectO, r.Micro.Ovfl, r.Functional.Ovfl);
            }
        }

        /// <summary>
        /// Assert a single manual-derived flag value against BOTH engines (skipped when expected&lt;0).
        /// Asserting the manual value on micro AND functional independently is what defeats a
        /// shared-bug false pass: cross-engine agreement alone would let a wrong-but-identical value
        /// through, so the manual number is the second, independent gate.
        /// </summary>
        private static void AssertFlag(string label, string name, int expected, int micro, int func)
        {
            if (expected < 0)
            {
                return;   // flag deliberately not asserted for this case (e.g. open S divergence)
            }
            Assert.That(micro, Is.EqualTo(expected),
                $"'{label}' microword {name}={micro} must equal manual-derived {name}={expected}");
            Assert.That(func, Is.EqualTo(expected),
                $"'{label}' functional {name}={func} must equal manual-derived {name}={expected}");
        }
    }
}
