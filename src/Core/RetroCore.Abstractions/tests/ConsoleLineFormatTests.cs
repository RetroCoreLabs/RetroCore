//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;

using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins how a terminal of a line format shows machine bytes and sends typed ones.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleLineFormatTests
    {
        /// <summary>
        /// SunOS's login prompt, sent as 7E1, reads as plain text on a 7E1 terminal.
        /// </summary>
        [Test]
        public void SevenEven_ToTerminal_DropsTheParityBit()
        {
            // 'italy login:' as the Sun sent it (2026-12-10): a, y, g and n carry the parity bit.
            byte[] sent = { 0x69, 0x74, 0xE1, 0x6C, 0xF9, 0x20, 0x6C, 0x6F, 0xE7, 0x69, 0xEE, 0x3A };
            char[] shown = new char[sent.Length];
            for (int i = 0; i < sent.Length; i++) shown[i] = (char)ConsoleLineFormat.SevenEven.ToTerminal(sent[i]);
            Assert.That(new string(shown), Is.EqualTo("italy login:"));
        }

        /// <summary>
        /// A typed character gets even parity in bit 7 on a 7E1 line: the inverse of the prompt above.
        /// </summary>
        [Test]
        public void SevenEven_FromTerminal_AddsEvenParity()
        {
            Assert.That(ConsoleLineFormat.SevenEven.FromTerminal((byte)'a'), Is.EqualTo(0xE1));
            Assert.That(ConsoleLineFormat.SevenEven.FromTerminal((byte)'n'), Is.EqualTo(0xEE));
            Assert.That(ConsoleLineFormat.SevenEven.FromTerminal((byte)'i'), Is.EqualTo(0x69));
            Assert.That(ConsoleLineFormat.SevenEven.FromTerminal(0x0D), Is.EqualTo(0x8D));
        }

        /// <summary>
        /// Odd, mark and space parity set bit 7 as their names say.
        /// </summary>
        [Test]
        public void OtherParities_FromTerminal()
        {
            Assert.That(new ConsoleLineFormat(7, ConsoleParity.Odd).FromTerminal((byte)'a'), Is.EqualTo(0x61));
            Assert.That(new ConsoleLineFormat(7, ConsoleParity.Odd).FromTerminal((byte)'i'), Is.EqualTo(0xE9));
            Assert.That(new ConsoleLineFormat(7, ConsoleParity.Mark).FromTerminal((byte)'i'), Is.EqualTo(0xE9));
            Assert.That(new ConsoleLineFormat(7, ConsoleParity.Space).FromTerminal(0xE9), Is.EqualTo(0x69));
        }

        /// <summary>
        /// 8N1, and a default value, pass every byte unchanged both ways.
        /// </summary>
        [Test]
        public void EightNone_PassesBytesUnchanged()
        {
            ConsoleLineFormat unset = default;
            for (int b = 0; b < 256; b++)
            {
                Assert.That(ConsoleLineFormat.EightNone.ToTerminal((byte)b), Is.EqualTo(b));
                Assert.That(ConsoleLineFormat.EightNone.FromTerminal((byte)b), Is.EqualTo(b));
                Assert.That(unset.ToTerminal((byte)b), Is.EqualTo(b));
            }
        }

        /// <summary>
        /// Formats read from text and print back.
        /// </summary>
        [Test]
        public void TryParse_ReadsTheUsualForms()
        {
            Assert.That(ConsoleLineFormat.TryParse("7E1", out ConsoleLineFormat f), Is.True);
            Assert.That(f, Is.EqualTo(ConsoleLineFormat.SevenEven));
            Assert.That(f.ToString(), Is.EqualTo("7E1"));
            Assert.That(ConsoleLineFormat.TryParse("8n", out f), Is.True);
            Assert.That(f, Is.EqualTo(ConsoleLineFormat.EightNone));
            Assert.That(ConsoleLineFormat.TryParse("9E1", out _), Is.False);
            Assert.That(ConsoleLineFormat.TryParse("7X1", out _), Is.False);
            Assert.That(ConsoleLineFormat.TryParse("", out _), Is.False);
        }

        /// <summary>
        /// A port without a format of its own reads as 8N1.
        /// </summary>
        [Test]
        public void Of_PortWithoutFormat_IsEightNone()
        {
            Assert.That(ConsoleLineFormats.Of(null), Is.EqualTo(ConsoleLineFormat.EightNone));
        }
    }
}
