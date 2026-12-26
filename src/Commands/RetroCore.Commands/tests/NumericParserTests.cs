//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Parsing;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    [TestFixture]
    public sealed class NumericParserTests
    {
        [Test]
        public void Parses_Decimal()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("42", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(42));
        }

        [Test]
        public void Parses_Hex_With_0x_Prefix()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("0x1A", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(0x1A));
        }

        [Test]
        public void Parses_Hex_With_Dollar_Prefix()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("$FF", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(0xFF));
        }

        [Test]
        public void Parses_Octal_With_0o_Prefix()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("0o777", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(511));
        }

        [Test]
        public void Parses_Binary_With_0b_Prefix()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("0b1010", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(10));
        }

        [Test]
        public void Parses_Negative()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("-17", out long v, out _), Is.True);
            Assert.That(v, Is.EqualTo(-17));
        }

        [Test]
        public void Rejects_Invalid_Digits()
        {
            Assert.That(DefaultNumericParser.Instance.TryParseInt64("0xZZ", out _, out string? err), Is.False);
            Assert.That(err, Is.Not.Null);
        }
    }
}
