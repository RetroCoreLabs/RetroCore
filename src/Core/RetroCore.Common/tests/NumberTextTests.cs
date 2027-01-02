//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>The three number bases of the debugger: how each is typed, and how each is shown.</summary>
    [TestFixture]
    public class NumberTextTests
    {
        [TestCase("124", 124ul)]
        [TestCase("124", 124ul)]
        [TestCase("0x1F", 0x1Ful)]
        [TestCase("0X1b", 0x1Bul)]
        [TestCase("1234B", 668ul)]
        [TestCase("1234b", 668ul)]
        [TestCase("D124", 124ul)]
        [TestCase("d0124", 124ul)]
        [TestCase("124D", 124ul)]
        [TestCase("0124d", 124ul)]
        [TestCase("0x1D", 0x1Dul)]
        [TestCase("0377", 255ul)]
        [TestCase("0", 0ul)]
        [TestCase("  0377 ", 255ul)]
        [TestCase("1777777777777777777777B", ulong.MaxValue)]
        [TestCase("0xFFFFFFFFFFFFFFFF", ulong.MaxValue)]
        public void TryParse_ReadsEachForm(string text, ulong expected)
        {
            Assert.That(NumberText.TryParse(text, out ulong value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
        }

        [TestCase("")]
        [TestCase("B")]
        [TestCase("D")]
        [TestCase("0x")]
        [TestCase("0xZZ")]
        [TestCase("189B")]
        [TestCase("089")]
        [TestCase("D1F")]
        [TestCase("1FD")]
        [TestCase("D124D")]
        [TestCase("-1")]
        [TestCase("12 34")]
        [TestCase("2000000000000000000000B")]
        [TestCase("18446744073709551616")]
        public void TryParse_RefusesWhatIsNotANumber(string text)
        {
            Assert.That(NumberText.TryParse(text, out _), Is.False);
        }

        // Ronny, 2026-12-29: a bare number follows radix; a zero in front is eight-based on every machine.
        [TestCase("100", Numeric.NumericPresentation.Hex, 0x100ul)]
        [TestCase("100000", Numeric.NumericPresentation.Hex, 0x100000ul)]
        [TestCase("1B", Numeric.NumericPresentation.Hex, 0x1Bul)]
        [TestCase("D020", Numeric.NumericPresentation.CmbHex, 0xD020ul)]
        [TestCase("0400", Numeric.NumericPresentation.Hex, 256ul)]
        [TestCase("0400", Numeric.NumericPresentation.Decimal, 256ul)]
        [TestCase("0400", Numeric.NumericPresentation.Octal, 256ul)]
        [TestCase("0", Numeric.NumericPresentation.Hex, 0ul)]
        [TestCase("100", Numeric.NumericPresentation.Octal, 64ul)]
        [TestCase("177777", Numeric.NumericPresentation.Octal, 0xFFFFul)]
        [TestCase("100", Numeric.NumericPresentation.Decimal, 100ul)]
        [TestCase("177777", Numeric.NumericPresentation.Decimal, 177777ul)]
        [TestCase("1234B", Numeric.NumericPresentation.Decimal, 668ul)]
        [TestCase("1234B", Numeric.NumericPresentation.Octal, 668ul)]
        [TestCase("D124", Numeric.NumericPresentation.Octal, 124ul)]
        [TestCase("d124", Numeric.NumericPresentation.Hex, 124ul)]
        [TestCase("124D", Numeric.NumericPresentation.Octal, 124ul)]
        [TestCase("124D", Numeric.NumericPresentation.Decimal, 124ul)]
        [TestCase("124D", Numeric.NumericPresentation.Hex, 0x124Dul)]
        [TestCase("$1F", Numeric.NumericPresentation.Octal, 0x1Ful)]
        [TestCase("0x1F", Numeric.NumericPresentation.Octal, 0x1Ful)]
        [TestCase("o17", Numeric.NumericPresentation.Hex, 15ul)]
        [TestCase("0o17", Numeric.NumericPresentation.Hex, 15ul)]
        [TestCase("0b101", Numeric.NumericPresentation.Hex, 5ul)]
        [TestCase("0xFFFFFFFFFFFFFFFF", Numeric.NumericPresentation.Decimal, ulong.MaxValue)]
        public void TryParseTyped_FollowsRadix_AndAZeroInFrontIsOctal(string text, Numeric.NumericPresentation radix, ulong expected)
        {
            Assert.That(ParseTyped(text, radix, out ulong value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
        }

        [TestCase("", Numeric.NumericPresentation.Hex)]
        [TestCase("01B", Numeric.NumericPresentation.Hex)]
        [TestCase("0D20", Numeric.NumericPresentation.Hex)]
        [TestCase("089", Numeric.NumericPresentation.Decimal)]
        [TestCase("8", Numeric.NumericPresentation.Octal)]
        [TestCase("1F", Numeric.NumericPresentation.Decimal)]
        [TestCase("zz", Numeric.NumericPresentation.Hex)]
        [TestCase("$", Numeric.NumericPresentation.Hex)]
        public void TryParseTyped_RefusesWhatIsNotANumber(string text, Numeric.NumericPresentation radix)
        {
            Assert.That(ParseTyped(text, radix, out _), Is.False);
        }

        private static bool ParseTyped(string text, Numeric.NumericPresentation radix, out ulong value)
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            Numeric.currentNumericPresentation = radix;
            try
            {
                return NumberText.TryParseTyped(text, out value);
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
        }

        [TestCase(0x1Ful, NumberBase.Hex, 16, "0x1F")]
        [TestCase(31ul, NumberBase.Decimal, 16, "31")]
        [TestCase(31ul, NumberBase.Octal, 16, "000037B")]
        [TestCase(0xFFFFul, NumberBase.Octal, 16, "177777B")]
        [TestCase(0x61ul, NumberBase.Octal, 8, "141B")]
        [TestCase(31ul, NumberBase.Octal, 0, "37B")]
        [TestCase(0ul, NumberBase.Octal, 0, "0B")]
        [TestCase(ulong.MaxValue, NumberBase.Octal, 64, "1777777777777777777777B")]
        public void Format_WritesEachForm_AndTryParseReadsItBack(ulong value, NumberBase shown, int bits, string expected)
        {
            string text = NumberText.Format(value, shown, bits);

            Assert.That(text, Is.EqualTo(expected));
            Assert.That(NumberText.TryParse(text, out ulong back), Is.True);
            Assert.That(back, Is.EqualTo(value));
        }
    }
}
