//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Measures the conformance corpus against what the ND-500 Reference Manual
    /// says each instruction can trap on, and holds the result to a ratchet.
    /// </summary>
    /// <remarks>
    /// The corpus is large (40062 cases) but was almost silent about traps: only
    /// 360 cases asserted a trap of any kind, under 1%. That is how a whole class
    /// of defect stayed invisible - an instruction can raise the WRONG condition
    /// bit, or none at all, and every one of its thousands of value cases still
    /// passes, because none of them ever provoked the condition.
    ///
    /// <see cref="TrapConditionSpec"/> is ND's own documentation turned into data.
    /// This test asks the only question that matters for coverage: for each
    /// condition ND documents for an instruction, is there a case in the corpus
    /// that expects it? Anything answered "no" is a hole, listed by name.
    ///
    /// The ADDRESSING family (ATF/ATR/ATW plus PRT and PGF) is reported but not
    /// gated. It is documented for 119 of the 144 instructions and provoking it
    /// needs MMU state, not just operand values, so it belongs to a different
    /// kind of test than the single-instruction corpus.
    /// </remarks>
    [TestFixture]
    [Category("Validation")]
    public class TestND500_TrapCoverage
    {
        /// <summary>
        /// Ratchet: the number of (instruction, condition) pairs the corpus covers.
        /// </summary>
        /// <remarks>
        /// Measured, not chosen. Raise it whenever coverage genuinely improves; a
        /// drop means a generator stopped producing trap cases it used to produce,
        /// which is exactly the regression this file exists to catch. A ratchet is
        /// used rather than "must be 100%" because most holes need a microcode
        /// ruling first (see the ambiguous-token note in ComprehensiveTestExporter),
        /// and a permanently red test teaches people to ignore it.
        /// </remarks>
        /// <remarks>
        /// First measurement, 2026-08-08: 194 documented (instruction, condition)
        /// pairs, of which 37 were covered (20 through the trap channel, 17 through
        /// an expected ST value only) and 157 were holes.
        ///
        /// The first cut of this test counted only the trap channel and reported 20
        /// covered / 174 holes. That was wrong in a way worth recording: it called
        /// "neg the greatest negative integer" uncovered, when the corpus has
        /// asserted O(9) for it all along through the expected ST value. Generating
        /// fresh cases off that report would have duplicated tests that already
        /// existed. An ignorable condition that is not enabled in OTE never
        /// dispatches a trap at all, so the status channel is not a lesser form of
        /// coverage - for those conditions it is the ONLY form available.
        ///
        /// Raised to 42 the same day by generating the documented integer-overflow
        /// case for ADD2, MUL2, DIV2, DIV3 and "/". All 16 new cases passed against
        /// nd500x on the first run (corpus 40062 -> 40078, still 100%), so those
        /// five instructions were raising O(9) correctly all along - nothing had
        /// ever asked them to.
        ///
        /// Raised to 46 with the stack-overflow group - ENTS, ENTM, INIT and GETB.
        /// GETB's cases are the first the corpus has ever contained: all four of its
        /// opcodes are the REGISTERS W1..W4, but they carry variantNumber 0, so the
        /// framework generated every one of them as BY, the assembler refused
        /// "BY1 GETB $2", and the exporter dropped them without a word.
        ///
        /// Raised to 47 with IFSTGO's illegal bit numbers - the conditional-jump
        /// rule "&lt;bit No.&gt; has the range 0 to 29 inclusive". 30 and 31 are both
        /// generated, because 29 being the last legal value is what separates a
        /// correct check from an off-by-one one.
        /// </remarks>
        private const int CoveredPairsBaseline = 47;

        [Test]
        public void Corpus_Covers_Documented_Trap_Conditions()
        {
            ComprehensiveTestOrchestrator orchestrator;
            List<ComprehensiveTestScenario> scenarios = ComprehensiveTestExporter.GenerateAllScenarios(out orchestrator);
            Assert.That(scenarios.Count, Is.GreaterThan(0), "No scenarios generated - the corpus is empty");

            // mnemonic -> the set of condition bits any of its cases assert.
            // Dictionary of HashSet rather than a list per mnemonic: the same
            // condition is asserted by hundreds of cases (290 for DZ alone) and
            // only DISTINCT conditions matter here.
            var assertedByMnemonic = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            // Same shape, but only the cases that go through the TRAP channel, so
            // the report can separate the two ways a condition gets pinned.
            var viaTrapByMnemonic = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            int trapCases = 0;
            int pinnedCases = 0;
            int flagOnlyCases = 0;

            for (int i = 0; i < scenarios.Count; i++)
            {
                ComprehensiveTestScenario s = scenarios[i];
                string mnemonic = s.Mnemonic ?? string.Empty;

                // CHANNEL 1 - the trap channel: ExpectedTrap plus exact bits.
                ulong bits = ComprehensiveTestExporter.DeriveTrapBits(s);
                if (s.ExpectedTrap != TrapType.None)
                {
                    trapCases++;
                    if (bits != 0)
                        pinnedCases++;
                }

                // CHANNEL 2 - the STATUS channel. An ignorable condition that is
                // not enabled in OTE never dispatches a trap; it only sets its ST1
                // bit. Cases like "neg the greatest negative integer" therefore pin
                // O(9) through the expected ST value with ExpectedTrap = None, and
                // they are real coverage. Counting only the trap channel called
                // those instructions uncovered and would have had us generate
                // duplicate cases for conditions the corpus already tests.
                //
                // Masked to bits 9..31: below 9 are the ordinary result flags
                // (Z=5, C=6, S=7 and friends), which every arithmetic case sets and
                // which say nothing about trap conditions.
                const uint St1ConditionMask = 0xFFFFFE00u;
                uint statusBits = s.ExpectedFlags & St1ConditionMask;
                uint st;
                if (s.ExpectedRegisters != null && s.ExpectedRegisters.TryGetValue("st", out st))
                    statusBits |= st & St1ConditionMask;
                if (statusBits != 0 && s.ExpectedTrap == TrapType.None)
                    flagOnlyCases++;

                if (bits == 0 && statusBits == 0)
                    continue;

                HashSet<int> set;
                if (!assertedByMnemonic.TryGetValue(mnemonic, out set))
                {
                    set = new HashSet<int>();
                    assertedByMnemonic[mnemonic] = set;
                }
                for (int b = 0; b < 64; b++)
                {
                    if (((bits >> b) & 1UL) != 0UL)
                        set.Add(b);
                }
                for (int b = 9; b < 32; b++)
                {
                    if (((statusBits >> b) & 1u) != 0u)
                        set.Add(b);
                }

                if (bits != 0)
                {
                    HashSet<int> tset;
                    if (!viaTrapByMnemonic.TryGetValue(mnemonic, out tset))
                    {
                        tset = new HashSet<int>();
                        viaTrapByMnemonic[mnemonic] = tset;
                    }
                    for (int b = 0; b < 64; b++)
                    {
                        if (((bits >> b) & 1UL) != 0UL)
                            tset.Add(b);
                    }
                }
            }

            // Walk the manual spec and score every documented condition.
            int documentedPairs = 0;
            int coveredPairs = 0;
            int coveredViaTrap = 0;
            int addressingPairs = 0;
            var holesByCondition = new Dictionary<string, int>(StringComparer.Ordinal);
            var holeLines = new List<string>();
            var instructionsNotInCorpus = new List<string>();

            foreach (KeyValuePair<string, TrapConditionSpec.TrapConditionEntry> kvp in TrapConditionSpec.ByMnemonic)
            {
                TrapConditionSpec.TrapConditionEntry entry = kvp.Value;
                HashSet<int> asserted;
                bool haveAny = assertedByMnemonic.TryGetValue(entry.Mnemonic, out asserted);
                HashSet<int> viaTrap;
                bool haveTrap = viaTrapByMnemonic.TryGetValue(entry.Mnemonic, out viaTrap);

                var missing = new List<string>();
                for (int c = 0; c < entry.Conditions.Length; c++)
                {
                    TrapConditionSpec.DocumentedCondition cond = entry.Conditions[c];
                    if (cond.Bit < 0)
                    {
                        // ADDRESSING family - reported, not gated (see class remarks)
                        addressingPairs++;
                        continue;
                    }

                    documentedPairs++;
                    if (haveAny && asserted.Contains(cond.Bit))
                    {
                        coveredPairs++;
                        if (haveTrap && viaTrap.Contains(cond.Bit))
                            coveredViaTrap++;
                    }
                    else
                    {
                        missing.Add(cond.Name + "(" + cond.Bit + ")");
                        int n;
                        holesByCondition.TryGetValue(cond.Name, out n);
                        holesByCondition[cond.Name] = n + 1;
                    }
                }

                if (missing.Count > 0)
                {
                    holeLines.Add(string.Format("  {0,-10} {1,-12} missing {2}",
                        entry.Mnemonic, entry.Function, string.Join(", ", missing.ToArray())));
                    if (!haveAny)
                        instructionsNotInCorpus.Add(entry.Mnemonic);
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("=== ND500 Conformance Corpus: trap coverage vs the manual ===");
            sb.AppendLine();
            sb.AppendLine(string.Format("scenarios generated            : {0}", scenarios.Count));
            sb.AppendLine(string.Format("cases asserting ANY trap       : {0}", trapCases));
            sb.AppendLine(string.Format("cases pinning EXACT trap bits  : {0}", pinnedCases));
            sb.AppendLine(string.Format("cases pinning a condition via ST only : {0}", flagOnlyCases));
            sb.AppendLine(string.Format("instructions documented by ND  : {0}", TrapConditionSpec.ByMnemonic.Count));
            sb.AppendLine();
            sb.AppendLine(string.Format("documented (instr, condition)  : {0}", documentedPairs));
            sb.AppendLine(string.Format("  covered by at least one case : {0}", coveredPairs));
            sb.AppendLine(string.Format("    of those, via a real trap  : {0}", coveredViaTrap));
            sb.AppendLine(string.Format("    status-bit assertion only  : {0}", coveredPairs - coveredViaTrap));
            sb.AppendLine(string.Format("  HOLES                        : {0}", documentedPairs - coveredPairs));
            sb.AppendLine(string.Format("ADDRESSING family (not gated)  : {0}", addressingPairs));
            sb.AppendLine();

            sb.AppendLine("holes by condition:");
            foreach (KeyValuePair<string, int> kvp in holesByCondition)
                sb.AppendLine(string.Format("  {0,-6} {1}", kvp.Key, kvp.Value));
            sb.AppendLine();

            sb.AppendLine(string.Format("instructions with NO pinned trap case at all: {0}", instructionsNotInCorpus.Count));
            sb.AppendLine();

            sb.AppendLine("per-instruction holes:");
            for (int i = 0; i < holeLines.Count; i++)
                sb.AppendLine(holeLines[i]);

            Console.WriteLine(sb.ToString());

            Assert.That(coveredPairs, Is.GreaterThanOrEqualTo(CoveredPairsBaseline),
                string.Format(
                    "Trap coverage went DOWN: {0} documented (instruction, condition) pairs are covered, " +
                    "baseline is {1}. A generator has stopped producing trap cases it used to produce. " +
                    "See the report above for which conditions lost coverage.",
                    coveredPairs, CoveredPairsBaseline));
        }
    }
}
