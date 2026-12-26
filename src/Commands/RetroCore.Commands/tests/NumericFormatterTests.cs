//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    /// <summary>
    /// Covers <see cref="NumericFormatter"/> — the session-global radix
    /// stored in <c>ctx.State["cli.radix"]</c> and the format helpers every
    /// integer-rendering command runs through. Pure-function tests; no
    /// command-dispatch involvement.
    /// </summary>
    [TestFixture]
    public sealed class NumericFormatterTests
    {
        // ─── default + state round trip ────────────────────────────────

        [Test]
        public void GetRadix_Defaults_To_Hex_When_Not_Set()
        {
            TestContext ctx = new TestContext();
            Assert.That(NumericFormatter.GetRadix(ctx), Is.EqualTo(NumericRadix.Hex));
        }

        [Test]
        public void SetRadix_Persists_On_Context_State()
        {
            TestContext ctx = new TestContext();
            NumericFormatter.SetRadix(ctx, NumericRadix.Oct);
            Assert.That(NumericFormatter.GetRadix(ctx), Is.EqualTo(NumericRadix.Oct));
            Assert.That(ctx.State[NumericFormatter.StateKey], Is.EqualTo(NumericRadix.Oct));
        }

        // ─── Format(radix, value, width) — every base ──────────────────

        [TestCase(NumericRadix.Hex, 0x42UL, "0x42")]
        [TestCase(NumericRadix.Hex, 0xFFFFUL, "0xFFFF")]
        [TestCase(NumericRadix.Dec, 0x42UL, "66")]
        [TestCase(NumericRadix.Dec, 0UL,    "0")]
        [TestCase(NumericRadix.Oct, 0x42UL, "0o102")]
        [TestCase(NumericRadix.Oct, 0UL,    "0o0")]
        [TestCase(NumericRadix.Bin, 0x42UL, "0b1000010")]
        [TestCase(NumericRadix.Bin, 0UL,    "0b0")]
        public void Format_With_Radix_Renders_Expected(NumericRadix r, ulong v, string expected)
        {
            Assert.That(NumericFormatter.Format(r, v), Is.EqualTo(expected));
        }

        // ─── width padding ─────────────────────────────────────────────

        [TestCase(NumericRadix.Hex, 0x42UL, 4, "0x0042")]
        [TestCase(NumericRadix.Hex, 0x1234UL, 4, "0x1234")]
        [TestCase(NumericRadix.Hex, 0x1234UL, 2, "0x1234", Description = "width is minimum — never truncates")]
        [TestCase(NumericRadix.Oct, 1UL, 4, "0o0001")]
        [TestCase(NumericRadix.Bin, 1UL, 4, "0b0001")]
        [TestCase(NumericRadix.Dec, 7UL, 3, "007")]
        public void Format_With_Width_Pads_With_Zeros(NumericRadix r, ulong v, int width, string expected)
        {
            Assert.That(NumericFormatter.Format(r, v, width), Is.EqualTo(expected));
        }

        // ─── natural-width helpers honour the context's radix ──────────

        [Test]
        public void FormatByte_Uses_Two_Hex_Digits_By_Default()
        {
            TestContext ctx = new TestContext();
            Assert.That(NumericFormatter.FormatByte(ctx, 0x07), Is.EqualTo("0x07"));
        }

        [Test]
        public void FormatWord_Uses_Four_Hex_Digits_By_Default()
        {
            TestContext ctx = new TestContext();
            Assert.That(NumericFormatter.FormatWord(ctx, 0x1234), Is.EqualTo("0x1234"));
        }

        [Test]
        public void FormatDWord_Uses_Eight_Hex_Digits_By_Default()
        {
            TestContext ctx = new TestContext();
            Assert.That(NumericFormatter.FormatDWord(ctx, 0x12345678), Is.EqualTo("0x12345678"));
        }

        [Test]
        public void FormatByte_Honours_Active_Radix()
        {
            TestContext ctx = new TestContext();
            NumericFormatter.SetRadix(ctx, NumericRadix.Bin);
            Assert.That(NumericFormatter.FormatByte(ctx, 0x42), Is.EqualTo("0b01000010"));
        }

        [Test]
        public void FormatWord_Honours_Active_Radix()
        {
            TestContext ctx = new TestContext();
            NumericFormatter.SetRadix(ctx, NumericRadix.Oct);
            // 16-bit value packed in 6 octal digits (≈ ceil(16/3) = 6).
            Assert.That(NumericFormatter.FormatWord(ctx, 0x1234), Is.EqualTo("0o011064"));
        }

        [Test]
        public void FormatDWord_Honours_Active_Radix()
        {
            TestContext ctx = new TestContext();
            NumericFormatter.SetRadix(ctx, NumericRadix.Dec);
            // Decimal radix never pads — natural width = 0 by design.
            Assert.That(NumericFormatter.FormatDWord(ctx, 0x100), Is.EqualTo("256"));
        }

        // ─── Format(ctx, value, width) uses GetRadix lookup ────────────

        [Test]
        public void Format_Ctx_Overload_Uses_State_Radix()
        {
            TestContext ctx = new TestContext();
            NumericFormatter.SetRadix(ctx, NumericRadix.Hex);
            Assert.That(NumericFormatter.Format(ctx, 0xABCDUL, 4), Is.EqualTo("0xABCD"));

            NumericFormatter.SetRadix(ctx, NumericRadix.Bin);
            Assert.That(NumericFormatter.Format(ctx, 0x05UL, 8), Is.EqualTo("0b00000101"));
        }

        // ─── ctx == null defensive ─────────────────────────────────────

        [Test]
        public void GetRadix_With_Null_Context_Returns_Hex()
        {
            Assert.That(NumericFormatter.GetRadix(null!), Is.EqualTo(NumericRadix.Hex));
        }

        [Test]
        public void SetRadix_With_Null_Context_Does_Not_Throw()
        {
            Assert.DoesNotThrow(() => NumericFormatter.SetRadix(null!, NumericRadix.Oct));
        }
    }
}
