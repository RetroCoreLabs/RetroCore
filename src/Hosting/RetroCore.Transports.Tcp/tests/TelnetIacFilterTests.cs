//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Table-driven contract tests for <see cref="TelnetIacFilter"/>.
    /// </summary>
    [TestFixture]
    public sealed class TelnetIacFilterTests
    {
        [Test]
        public void Plain_BytesPassThrough_Unchanged()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] src = new byte[] { (byte)'H', (byte)'i', (byte)'!' };
            byte[] dst = new byte[8];
            int n = filter.Filter(src, dst);
            Assert.That(n, Is.EqualTo(3));
            Assert.That(dst[0], Is.EqualTo((byte)'H'));
            Assert.That(dst[1], Is.EqualTo((byte)'i'));
            Assert.That(dst[2], Is.EqualTo((byte)'!'));
        }

        [Test]
        public void EscapedIac_FF_FF_EmitsSingle_FF()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] src = new byte[] { 0x41, 0xFF, 0xFF, 0x42 };
            byte[] dst = new byte[8];
            int n = filter.Filter(src, dst);
            Assert.That(n, Is.EqualTo(3));
            Assert.That(dst[0], Is.EqualTo(0x41));
            Assert.That(dst[1], Is.EqualTo(0xFF));
            Assert.That(dst[2], Is.EqualTo(0x42));
        }

        [Test]
        public void Negotiation_IAC_DO_OPT_ConsumesAllThreeBytes()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            // DO ECHO (3 bytes) wrapped in payload
            byte[] src = new byte[] { 0x41, 0xFF, 0xFD, 0x01, 0x42 };
            byte[] dst = new byte[8];
            int n = filter.Filter(src, dst);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(dst[0], Is.EqualTo(0x41));
            Assert.That(dst[1], Is.EqualTo(0x42));
        }

        [Test]
        public void Subnegotiation_IAC_SB_to_IAC_SE_Consumed()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            // payload IAC SB TERMINAL-TYPE IS "ANSI" IAC SE payload
            byte[] src = new byte[]
            {
                0x41,
                0xFF, 0xFA, 0x18, 0x00, (byte)'A', (byte)'N', (byte)'S', (byte)'I', 0xFF, 0xF0,
                0x42,
            };
            byte[] dst = new byte[16];
            int n = filter.Filter(src, dst);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(dst[0], Is.EqualTo(0x41));
            Assert.That(dst[1], Is.EqualTo(0x42));
        }

        [Test]
        public void SplitAcrossCalls_NegotiationParsesCorrectly()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] dst = new byte[8];

            int n1 = filter.Filter(new byte[] { 0x41, 0xFF }, dst);
            Assert.That(n1, Is.EqualTo(1));
            Assert.That(dst[0], Is.EqualTo(0x41));

            int n2 = filter.Filter(new byte[] { 0xFD }, dst);
            Assert.That(n2, Is.EqualTo(0));

            int n3 = filter.Filter(new byte[] { 0x01, 0x42 }, dst);
            Assert.That(n3, Is.EqualTo(1));
            Assert.That(dst[0], Is.EqualTo(0x42));
        }

        [Test]
        public void SplitAcrossCalls_EscapedIac_EmitsSingleFf()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] dst = new byte[8];

            int n1 = filter.Filter(new byte[] { 0xFF }, dst);
            Assert.That(n1, Is.EqualTo(0));

            int n2 = filter.Filter(new byte[] { 0xFF, 0x55 }, dst);
            Assert.That(n2, Is.EqualTo(2));
            Assert.That(dst[0], Is.EqualTo(0xFF));
            Assert.That(dst[1], Is.EqualTo(0x55));
        }

        [Test]
        public void SingleByteCommand_IAC_NOP_Consumed()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] src = new byte[] { 0x41, 0xFF, 0xF1, 0x42 };
            byte[] dst = new byte[8];
            int n = filter.Filter(src, dst);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(dst[0], Is.EqualTo(0x41));
            Assert.That(dst[1], Is.EqualTo(0x42));
        }

        [Test]
        public void Reset_ClearsHalfConsumedSequence()
        {
            TelnetIacFilter filter = new TelnetIacFilter();
            byte[] dst = new byte[8];
            filter.Filter(new byte[] { 0xFF }, dst);
            filter.Reset();
            int n = filter.Filter(new byte[] { 0xFD, 0x42 }, dst);
            // After Reset we're in Pass; 0xFD/0xFE/etc aren't IAC, so they pass through.
            Assert.That(n, Is.EqualTo(2));
            Assert.That(dst[0], Is.EqualTo(0xFD));
            Assert.That(dst[1], Is.EqualTo(0x42));
        }
    }
}
