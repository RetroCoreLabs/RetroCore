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
    /// The largest number and an overflow stay apart when a number goes through a host double, as in the tests.
    /// </summary>
    /// <remarks>
    /// <para>The encoder used to take 2^255 for the largest number, because the decoder rounded the largest number up to 2^255. The decoder cuts the
    /// bits that do not fit now, so 2^255 is always an overflow. The arithmetic unit itself does not go through a host double (<c>FloatAdderTests</c>).</para>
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
        /// The largest number is decoded to a double below 2^255.
        /// </summary>
        [Test]
        public void NdMaximum_DecodesToLessThanTwoToThe255()
        {
            // Maximum: exponent field 511, every one of the 54 mantissa bits set.
            uint most = Float500.Exp | Float500.Mant;
            uint least = 0xFFFFFFFFu;

            double decoded = Float500.PairToDouble(most, least);
            double twoTo255 = System.Math.ScaleB(1.0, 255);

            TestContext.Out.WriteLine($"DIAG: ND max decodes to {decoded:E17}");
            TestContext.Out.WriteLine($"DIAG: 2^255            = {twoTo255:E17}");
            TestContext.Out.WriteLine($"DIAG: equal = {decoded == twoTo255}");

            Assert.That(decoded, Is.EqualTo(System.Math.BitDecrement(twoTo255)));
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

            Assert.That(overflow, Is.True,
                "2^254 + 2^254 is larger than the largest number");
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
