//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    [TestFixture]
    public class NumericTests
    {
        [Test]
        public void TryParseUInt32_HexPrefix0x_Parses()
        {
            Assert.That(Numeric.TryParseUInt32("0xDEADBEEF", out uint value), Is.True);
            Assert.That(value, Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        public void TryParseUInt32_HexPrefixDollar_Parses()
        {
            Assert.That(Numeric.TryParseUInt32("$C000", out uint value), Is.True);
            Assert.That(value, Is.EqualTo(0xC000u));
        }

        [Test]
        public void TryParseUInt32_OctalPrefixO_Parses()
        {
            Assert.That(Numeric.TryParseUInt32("o177", out uint value), Is.True);
            Assert.That(value, Is.EqualTo(127u));
        }

        [Test]
        public void TryParseUInt32_DecimalPrefixD_Parses()
        {
            Assert.That(Numeric.TryParseUInt32("d1234", out uint value), Is.True);
            Assert.That(value, Is.EqualTo(1234u));
        }

        [Test]
        public void TryParseUInt32_Empty_ReturnsFalse()
        {
            Assert.That(Numeric.TryParseUInt32("", out uint value), Is.False);
            Assert.That(value, Is.EqualTo(0u));
        }

        [Test]
        public void TryParseUInt32_Garbage_ReturnsFalse()
        {
            Assert.That(Numeric.TryParseUInt32("zzz", out uint _), Is.False);
        }
    }
}
