//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Static sweep of every EXUC word in the real control-store images, checking our
    /// sneak-cycle rule against the three rules the microprogram guide actually states.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// Our sneak-cycle model was calibrated against two sites (OCB_CLNUP and
    /// SHIFT_ROT@017070). Two sites is not a survey. This sweep asks the whole image
    /// whether any word exercises a rule we did not implement.
    /// <para><b>The rules, quoted from ND-05.022.1</b></para>
    /// Section 7.3.4: "When the sequence instructions NEXT, RETURN or JMPREL are
    /// executed, an extra (sneak) cycle is entered into the pipeline on the I-level prior
    /// to the 'real' instruction. This extra cycle is stopped on the I-level unless the
    /// EXUC facility is used ... Both stack and sequence instructions in the extra cycle
    /// are then ignored."
    /// <para>
    /// Section 7.4 (page 41): "With exception of the sequence commands, the
    /// microinstruction pointed to by the JUMP FIELD will be executed if EXUC is
    /// present." This is what makes <c>AbsAddr</c> the correct sneak target.
    /// </para>
    /// <para>
    /// Section 7.3.5 rule 2: "If EXUC is TRUE in the conditional sequence instruction and
    /// EXUC is TRUE in the EXCYC1, the EXCYC2 is executed at all pipeline levels." That is
    /// a SECOND sneak, which the CPU does not currently implement - this sweep counts how
    /// many words could reach it.
    /// </para>
    /// <para><b>What this test does and does not prove</b></para>
    /// It is a static census of the image, not an execution trace. A word counted here is
    /// one that COULD exercise a rule; whether it is ever reached at runtime is a separate
    /// question. Counts are reported, and only the cases where the guide is unambiguous
    /// are asserted.
    /// </remarks>
    [TestFixture]
    public class ExucSneakRuleSweepTests
    {
        /// <summary>
        /// Resolves an image path in the test output MC directory.
        /// </summary>
        /// <param name="fileName">
        /// Bare image file name, for example <c>MICRO-5800-B30.DATA</c>.
        /// </param>
        /// <returns>
        /// Absolute path to the image in the test output directory.
        /// </returns>
        private static string ImagePath(string fileName)
        {
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", fileName);
        }

        /// <summary>
        /// Counts, over the whole B30 image, every EXUC word by the sequencing shape that
        /// decides whether a sneak cycle exists at all.
        /// </summary>
        /// <remarks>
        /// The interesting bucket is <c>chainedExuc</c>: an EXUC word whose jump-field
        /// target ALSO sets EXUC. Section 7.3.5 rule 2 says a second sneak then runs, and
        /// <c>CpuND5000UC</c> executes at most one. A non-zero count is an unimplemented
        /// case; a zero count means the rule cannot be reached in this image and our
        /// single-sneak model is safe here.
        /// </remarks>
        [Test]
        public void B30_ExucWords_CensusAgainstTheGuidesSneakRules()
        {
            SweepAndReport("MICRO-5800-B30.DATA");
        }

        /// <summary>
        /// Same census over the A30 image, so a conclusion is not drawn from one build.
        /// </summary>
        [Test]
        public void A30_ExucWords_CensusAgainstTheGuidesSneakRules()
        {
            SweepAndReport("MICRO-5800-A30.DATA");
        }

        /// <summary>
        /// Decodes every word of an image and reports the EXUC census.
        /// </summary>
        /// <param name="fileName">
        /// Bare image file name to sweep.
        /// </param>
        private static void SweepAndReport(string fileName)
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath(fileName));

            // Decode once up front; the sweep needs random access to jump-field targets.
            Microword[] words = new Microword[ControlStore.WordCount];
            for (int i = 0; i < ControlStore.WordCount; i++)
            {
                words[i] = new Microword(cs.Hi[i], cs.Lo[i]);
            }

            int exucTotal = 0;

            // Unconditional word whose sequence type is a 1-cycle JMP. Per 7.2 the
            // sequencer's guess was right, so there is NO extra cycle and EXUC has nothing
            // to release. Our CPU already declines to fire here. If this count is high,
            // EXUC is being set on words where it is inert, which would mean our reading
            // of 7.3.4 is too narrow.
            int uncondJmp = 0;

            // Unconditional NEXT/RETURN/JMPREL - 7.3.4 says the sneak exists and EXUC
            // releases it. Our CPU fires. This is the plain, unambiguous case.
            int uncondTwoCycle = 0;

            // Conditional word whose TRUE type is JMP. This is the case where 7.3.5 rule 1
            // ("if EXUC is TRUE in the conditional sequence instruction, EXCYC1 is
            // executed") reads as unconditional, while 7.2 says a taken true JMP completes
            // in one cycle with no extra cycle to execute. The two passages pull in
            // opposite directions on the condition-true path.
            int condTrueIsJmp = 0;

            // Conditional word whose TRUE type is not a JMP - both passages agree a sneak
            // exists on either path.
            int condTrueNotJmp = 0;

            // 7.3.5 rule 2: the jump-field target itself sets EXUC, so a SECOND sneak
            // should run. Not implemented in CpuND5000UC.
            int chainedExuc = 0;

            // Of those chains, the ones whose PARENT is a conditional-sequence word -
            // the only ones 7.3.5 rule 2 actually speaks about.
            int chainedExucConditionalParent = 0;

            // Chains whose jump field points back at the same word.
            int chainedSelfTarget = 0;

            // First few chained sites, for a concrete follow-up rather than a bare count.
            int[] chainedSamples = new int[8];
            int chainedSampleCount = 0;

            for (int addr = 0; addr < ControlStore.WordCount; addr++)
            {
                ref readonly Microword w = ref words[addr];
                if (w.Exuc == 0)
                {
                    continue;
                }
                exucTotal++;

                if (w.CondSeq == 0)
                {
                    if (w.SeqTrueType == Sequencer.TypeJmp)
                    {
                        uncondJmp++;
                    }
                    else
                    {
                        uncondTwoCycle++;
                    }
                }
                else
                {
                    if (w.SeqTrueType == Sequencer.TypeJmp)
                    {
                        condTrueIsJmp++;
                    }
                    else
                    {
                        condTrueNotJmp++;
                    }
                }

                int target = w.AbsAddr & (ControlStore.WordCount - 1);
                if (words[target].Exuc != 0)
                {
                    chainedExuc++;

                    // Rule 2 is stated inside 7.3.5, which is specifically about
                    // CONDITIONAL sequence (the EXCYC1/EXCYC2 pair). A chain whose parent
                    // is unconditional is covered by 7.3.4, which describes exactly ONE
                    // extra cycle and says nothing about a second. So only the
                    // conditional-parent chains can actually demand the unimplemented
                    // second sneak; the rest are chains in name only.
                    if (w.CondSeq != 0)
                    {
                        chainedExucConditionalParent++;
                        if (chainedSampleCount < chainedSamples.Length)
                        {
                            chainedSamples[chainedSampleCount] = addr;
                            chainedSampleCount++;
                        }
                    }

                    // A word whose jump field points at itself is worth calling out: the
                    // sneak target is the word itself, so a naive second sneak would
                    // recurse.
                    if (target == addr)
                    {
                        chainedSelfTarget++;
                    }
                }
            }

            TestContext.Out.WriteLine("=== EXUC sneak-rule census: " + fileName + " ===");
            TestContext.Out.WriteLine("EXUC words total                        : " + exucTotal);
            TestContext.Out.WriteLine("  unconditional, true type = JMP        : " + uncondJmp
                + "   (7.2: no extra cycle exists; EXUC inert; CPU does not fire)");
            TestContext.Out.WriteLine("  unconditional, NEXT/RETURN/JMPREL     : " + uncondTwoCycle
                + "   (7.3.4: sneak exists; CPU fires)");
            TestContext.Out.WriteLine("  conditional,   true type = JMP        : " + condTrueIsJmp
                + "   (7.3.5 rule 1 vs 7.2 disagree on the true path)");
            TestContext.Out.WriteLine("  conditional,   true type != JMP       : " + condTrueNotJmp
                + "   (both passages agree a sneak exists)");
            TestContext.Out.WriteLine("  jump-field target ALSO sets EXUC      : " + chainedExuc
                + "   (chain exists, any parent)");
            TestContext.Out.WriteLine("    of those, parent is conditional     : " + chainedExucConditionalParent
                + "   (7.3.5 rule 2: second sneak; NOT implemented)");
            TestContext.Out.WriteLine("    of those, target is the word itself : " + chainedSelfTarget);

            for (int i = 0; i < chainedSampleCount; i++)
            {
                int a = chainedSamples[i];
                int t = words[a].AbsAddr & (ControlStore.WordCount - 1);
                TestContext.Out.WriteLine("    chained site: CS 0o" + Convert.ToString(a, 8)
                    + " -> 0o" + Convert.ToString(t, 8));
            }

            // The one thing this sweep can assert without interpreting a disputed passage:
            // the census must account for every EXUC word.
            Assert.That(uncondJmp + uncondTwoCycle + condTrueIsJmp + condTrueNotJmp,
                Is.EqualTo(exucTotal),
                "every EXUC word must land in exactly one sequencing bucket");
        }
    }
}
