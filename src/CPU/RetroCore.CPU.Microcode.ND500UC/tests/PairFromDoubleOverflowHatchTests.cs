//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Establishes, by measurement, what the <c>eField == 512 &amp;&amp; mant54 == 0</c>
    /// overflow-suppression hatch in <c>Float500.PairFromDouble</c> actually covers.
    /// </summary>
    /// <remarks>
    /// <para>The hatch returns maximum magnitude WITHOUT setting <c>overflow</c>, on the stated
    /// ground that this value signature "can only mean" the largest ND double rounded up a binade
    /// inside our 53-bit host intermediate. These tests check whether that "can only" holds.</para>
    /// <para>It does not hold, and <c>GenuineOverflow_TwoToThe254_PlusItself_LandsOnTheHatchSignature</c>
    /// FAILS ON PURPOSE to say so - see <b>ND5000UC BUGS.md B36</b>. Global RULE #0c allows only two
    /// outcomes for a real defect: fixed at the root, or named in BUGS.md and left failing. The root
    /// fix is in the DECODE, which rounds the ND maximum up to a value the machine cannot represent;
    /// that change moves the golden gates, so it is not one to make unilaterally.</para>
    /// <para>The other tests print their measurements and pass. They exist so the finding rests on
    /// measurement rather than on arithmetic done in a comment.</para>
    /// </remarks>
    [TestFixture]
    public sealed class PairFromDoubleOverflowHatchTests
    {
        /// <summary>
        /// Builds an ND double pair for <c>0.5 * 2^actualExp</c> with a zero mantissa, i.e.
        /// <c>2^(actualExp-1)</c>.
        /// </summary>
        /// <param name="actualExp">
        /// The unbiased exponent.
        /// </param>
        /// <param name="most">
        /// The MOST word.
        /// </param>
        /// <param name="least">
        /// The LEAST word.
        /// </param>
        private static void Pair(int actualExp, out uint most, out uint least)
        {
            most = (uint)(actualExp + 256) << 22;
            least = 0;
        }

        /// <summary>
        /// The ND maximum really does decode to exactly 2^255 - the artefact the hatch exists for.
        /// </summary>
        [Test]
        public void NdMaximum_DecodesToExactlyTwoToThe255_WhichIsOutsideTheNdRange()
        {
            // Maximum: exponent field 511, every one of the 54 mantissa bits set.
            uint most = Float500.Exp | Float500.Mant;
            uint least = 0xFFFFFFFFu;

            double decoded = Float500.PairToDouble(most, least);
            double twoTo255 = System.Math.ScaleB(1.0, 255);

            TestContext.Out.WriteLine($"DIAG: ND max decodes to {decoded:E17}");
            TestContext.Out.WriteLine($"DIAG: 2^255            = {twoTo255:E17}");
            TestContext.Out.WriteLine($"DIAG: equal = {decoded == twoTo255}");

            Assert.That(decoded, Is.EqualTo(twoTo255),
                "the 54th mantissa bit is lost in a 53-bit host double, so the largest ND value "
                + "rounds UP to a value the machine cannot represent - this is the artefact");
        }

        /// <summary>
        /// The measurement that matters: a GENUINE ND overflow that lands on the same signature.
        /// Both operands are representable ND doubles and their exact sum is 2^255, which is larger
        /// than the ND maximum.
        /// </summary>
        [Test]
        public void GenuineOverflow_TwoToThe254_PlusItself_LandsOnTheHatchSignature()
        {
            // 2^254 is representable: exponent field 511 with a zero mantissa is 0.5 * 2^255.
            Pair(255, out uint most, out uint least);
            double operand = Float500.PairToDouble(most, least);
            double twoTo254 = System.Math.ScaleB(1.0, 254);

            TestContext.Out.WriteLine($"DIAG: operand decodes to {operand:E17}, 2^254 = {twoTo254:E17}");
            Assert.That(operand, Is.EqualTo(twoTo254), "the operand is exactly 2^254 and is representable");

            double sum = operand + operand;                 // exactly 2^255 in host arithmetic
            Float500.PairFromDouble(sum, out uint sumMost, out uint sumLeast,
                out bool overflow, out bool underflow);

            TestContext.Out.WriteLine(
                $"DIAG: 2^254 + 2^254 -> most=0x{sumMost:X8} least=0x{sumLeast:X8} "
                + $"overflow={overflow} underflow={underflow}");
            TestContext.Out.WriteLine(
                "DIAG: this sum EXCEEDS the ND maximum (1 - 2^-54) * 2^255, so a machine doing it "
                + "would overflow.");

            TestContext.Out.WriteLine(
                overflow
                    ? "DIAG: overflow REPORTED - the hatch does not cover this case"
                    : "DIAG: overflow SUPPRESSED - the hatch's \"can only mean\" does not hold");

            Assert.That(sumMost, Is.EqualTo(Float500.Exp | Float500.Mant),
                "either way the value saturates to maximum magnitude");

            // ── THIS ASSERTION FAILS TODAY, ON PURPOSE. ND5000UC BUGS.md B36. ──
            // Measured 2026-09-28: overflow comes back FALSE. Both operands are representable ND
            // doubles, their exact sum is 2^255, and the ND maximum is (1 - 2^-54) * 2^255, so a
            // machine performing this add overflows. The hatch suppresses it because the sum lands
            // on the same value signature as the decode artefact, and at the encoder the two are
            // genuinely indistinguishable - the comment there admits provenance is not knowable.
            //
            // Consequence: COND,MFO never branches and the sticky S1 FO bit never sets for this
            // class of overflow.
            //
            // It is RED rather than quietly passing because global RULE #0c allows exactly two
            // outcomes - fixed at the root, or named in BUGS.md and left failing. The root fix is
            // in the DECODE, which rounds the ND maximum UP to a value the machine cannot
            // represent; making it round toward zero instead would remove the need for the hatch
            // entirely. That changes how every ND double with more than 53 mantissa bits decodes
            // and moves the golden gates, so it is Ronny's call, not mine.
            Assert.That(overflow, Is.True,
                "2^254 + 2^254 exceeds the ND maximum and must report overflow; the hatch in "
                + "PairFromDouble suppresses it. See ND5000UC BUGS.md B36 - red on purpose until "
                + "the decode is fixed.");
        }

        /// <summary>
        /// The same signature again by multiplication, so the finding does not rest on one
        /// operation.
        /// </summary>
        [Test]
        public void GenuineOverflow_TwoToThe254_TimesTwo_LandsOnTheHatchSignature()
        {
            Pair(255, out uint most, out uint least);
            double product = Float500.PairToDouble(most, least) * 2.0;

            Float500.PairFromDouble(product, out uint pMost, out uint pLeast,
                out bool overflow, out bool underflow);

            TestContext.Out.WriteLine(
                $"DIAG: 2^254 * 2.0 -> most=0x{pMost:X8} least=0x{pLeast:X8} "
                + $"overflow={overflow} underflow={underflow}");
            Assert.That(pMost, Is.EqualTo(Float500.Exp | Float500.Mant), "saturates to maximum magnitude");
        }

        /// <summary>
        /// A value further out still reports overflow, so the hatch is narrow rather than a blanket
        /// suppression.
        /// </summary>
        [Test]
        public void WellBeyondRange_StillReportsOverflow()
        {
            double huge = System.Math.ScaleB(1.0, 260);
            Float500.PairFromDouble(huge, out uint most, out uint least,
                out bool overflow, out bool underflow);

            TestContext.Out.WriteLine(
                $"DIAG: 2^260 -> most=0x{most:X8} least=0x{least:X8} "
                + $"overflow={overflow} underflow={underflow}");
            Assert.That(overflow, Is.True, "a magnitude well past the range must still report overflow");
        }
    }
}
