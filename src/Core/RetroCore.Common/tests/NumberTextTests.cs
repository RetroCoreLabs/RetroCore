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
        [TestCase("124", false, 124ul)]
        [TestCase("124", true, 124ul)]
        [TestCase("0x1F", false, 0x1Ful)]
        [TestCase("0X1b", true, 0x1Bul)]
        [TestCase("1234B", false, 668ul)]
        [TestCase("1234b", true, 668ul)]
        [TestCase("D124", false, 124ul)]
        [TestCase("d0124", true, 124ul)]
        [TestCase("0377", true, 255ul)]
        [TestCase("0377", false, 377ul)]
        [TestCase("0", true, 0ul)]
        [TestCase("  0377 ", true, 255ul)]
        [TestCase("1777777777777777777777B", false, ulong.MaxValue)]
        [TestCase("0xFFFFFFFFFFFFFFFF", false, ulong.MaxValue)]
        public void TryParse_ReadsEachForm(string text, bool countsInEights, ulong expected)
        {
            Assert.That(NumberText.TryParse(text, countsInEights, out ulong value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
        }

        [TestCase("", true)]
        [TestCase("B", true)]
        [TestCase("D", true)]
        [TestCase("0x", true)]
        [TestCase("0xZZ", true)]
        [TestCase("189B", true)]
        [TestCase("089", true)]
        [TestCase("D1F", true)]
        [TestCase("-1", false)]
        [TestCase("12 34", false)]
        [TestCase("2000000000000000000000B", false)]
        [TestCase("18446744073709551616", false)]
        public void TryParse_RefusesWhatIsNotANumber(string text, bool countsInEights)
        {
            Assert.That(NumberText.TryParse(text, countsInEights, out _), Is.False);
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
            Assert.That(NumberText.TryParse(text, true, out ulong back), Is.True);
            Assert.That(back, Is.EqualTo(value));
        }
    }
}
