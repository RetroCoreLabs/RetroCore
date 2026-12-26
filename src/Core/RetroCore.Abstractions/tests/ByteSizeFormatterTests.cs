//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Text;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the one size formatter every window, report and log line uses.
    /// </summary>
    [TestFixture]
    public class ByteSizeFormatterTests
    {
        [TestCase(0L, "0 B")]
        [TestCase(768L, "768 B")]
        [TestCase(1023L, "1023 B")]
        [TestCase(1024L, "1 KB")]
        [TestCase(1536L, "1.5 KB")]
        [TestCase(8192L, "8 KB")]
        [TestCase(184320L, "180 KB")]
        [TestCase(1048576L, "1 MB")]
        [TestCase(1572864L, "1.5 MB")]
        [TestCase(20971520L, "20 MB")]
        [TestCase(1073741824L, "1 GB")]
        [TestCase(-5L, "-5 B")]
        public void Format_PicksTheLargestUnitAndDropsDecimalsWhenWhole(long bytes, string expected)
        {
            Assert.That(ByteSizeFormatter.Format(bytes), Is.EqualTo(expected));
        }

        [Test]
        public void Format_RoundsToTwoDecimals()
        {
            // 1025 B is 1.0009 KB, which rounds to 1 KB.
            Assert.That(ByteSizeFormatter.Format(1025L), Is.EqualTo("1 KB"));
            // 1 KB + 1/3 KB.
            Assert.That(ByteSizeFormatter.Format(1365L), Is.EqualTo("1.33 KB"));
        }

        [Test]
        public void Format_UnsignedMatchesSignedAndHandlesTheFullRange()
        {
            Assert.That(ByteSizeFormatter.Format(65536UL), Is.EqualTo(ByteSizeFormatter.Format(65536L)));
            Assert.That(ByteSizeFormatter.Format(4294967296UL), Is.EqualTo("4 GB"));
            Assert.That(ByteSizeFormatter.Format(ulong.MaxValue), Does.EndWith(" GB"));
        }
    }
}
