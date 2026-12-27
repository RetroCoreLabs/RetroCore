//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Sintran;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// Pins the carved swapper function-code names and argument counts.
    /// </summary>
    /// <remarks>
    /// These come from SWPDECODER (MP:913) via the carve answers, not from memory, and they are
    /// the vocabulary both the ND-500 and the ND-100 sides use when discussing a run. A silent
    /// drift here would rename what a log says happened.
    /// </remarks>
    [TestFixture]
    public sealed class SintranSwapperFunctionTests
    {
        /// <summary>
        /// Every dispatched code carries its carved name.
        /// </summary>
        /// <param name="code">
        /// The <c>SWPFU</c> value.
        /// </param>
        /// <param name="expected">
        /// The name the carve records for it.
        /// </param>
        [TestCase(0, "ESWPFATAL")]
        [TestCase(1, "LNEWSWAP")]
        [TestCase(2, "LSWPAGE")]
        [TestCase(3, "LPRSUSPEND")]
        [TestCase(4, "LALLOPAGE")]
        [TestCase(5, "LDATREADY")]
        [TestCase(6, "LCLTSB")]
        public void Name_matchesTheCarve(int code, string expected)
        {
            Assert.That(SintranSwapperFunction.Name(code), Is.EqualTo(expected));
        }

        /// <summary>
        /// A code above SWFMAX is reported, not rejected - it is what the machine took the fatal
        /// arm on, so the number must survive into the log.
        /// </summary>
        [Test]
        public void Codes_above_SwfMax_are_named_and_keep_their_number()
        {
            // 0o2047 = 1063. C# has no octal literal, so the octal value from the carve is
            // written in decimal with the octal form named in the comment.
            string text = SintranSwapperFunction.Name(1063);
            Assert.That(text, Does.Contain("1063"), "the decimal value must survive into the text");
            Assert.That(text, Does.Contain("fatal"));
        }

        /// <summary>
        /// The argument counts are the carved ones, and the two codes with no recorded count say
        /// so rather than claiming zero.
        /// </summary>
        [Test]
        public void Argument_counts_match_the_carve()
        {
            Assert.That(SintranSwapperFunction.ExpectedArgCount(1), Is.EqualTo(4));
            Assert.That(SintranSwapperFunction.ExpectedArgCount(2), Is.EqualTo(7));
            Assert.That(SintranSwapperFunction.ExpectedArgCount(4), Is.EqualTo(6));
            Assert.That(SintranSwapperFunction.ExpectedArgCount(5), Is.EqualTo(3));
            Assert.That(SintranSwapperFunction.ExpectedArgCount(6), Is.EqualTo(2));
            Assert.That(SintranSwapperFunction.ExpectedArgCount(0), Is.EqualTo(-1),
                        "no count is carved for the fatal arm - -1 says that, 0 would be a claim");
            Assert.That(SintranSwapperFunction.ExpectedArgCount(3), Is.EqualTo(-1));
        }

        /// <summary>
        /// A wrong argument count is FLAGGED and the observed value kept, never corrected.
        /// </summary>
        [Test]
        public void Describe_flags_an_argument_count_that_disagrees()
        {
            string text = SintranSwapperFunction.Describe(4, 2);
            Assert.That(text, Does.Contain("LALLOPAGE"));
            Assert.That(text, Does.Contain("argc 2"), "the OBSERVED count is the measurement");
            Assert.That(text, Does.Contain("carve says 6"));
        }

        /// <summary>
        /// Seeing LPRSUSPEND at all is itself the finding, so it is called out.
        /// </summary>
        [Test]
        public void Describe_calls_out_the_never_used_code()
        {
            Assert.That(SintranSwapperFunction.Describe(3), Does.Contain("NEVER USED"));
        }

        /// <summary>
        /// A matching count adds no noise to the line.
        /// </summary>
        [Test]
        public void Describe_stays_quiet_when_the_count_agrees()
        {
            Assert.That(SintranSwapperFunction.Describe(4, 6), Is.EqualTo("4=LALLOPAGE"));
        }
    }
}
