//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>Tests for the AUN (Econet-over-UDP) packet encode / decode.</summary>
    [TestFixture]
    public class AunPacketTests
    {
        [Test]
        public void EncodeThenDecode_RoundTripsAllFields()
        {
            byte[] payload = { 0x05, 0x00, 0x03, 0x05 };
            Span<byte> buffer = new byte[AunPacket.HeaderSize + payload.Length];

            int len = AunPacket.Encode(buffer, AunPacketType.Unicast, port: 0x99, control: 0x80, sequence: 0x1234ABCD, payload);

            Assert.That(len, Is.EqualTo(AunPacket.HeaderSize + payload.Length));

            bool ok = AunPacket.TryDecode(buffer.Slice(0, len), out AunPacketType type, out byte port,
                out byte control, out uint sequence, out int payloadOffset);

            Assert.That(ok, Is.True);
            Assert.That(type, Is.EqualTo(AunPacketType.Unicast));
            Assert.That(port, Is.EqualTo((byte)0x99));
            Assert.That(control, Is.EqualTo((byte)0x80));
            Assert.That(sequence, Is.EqualTo(0x1234ABCDu), "sequence is little-endian on the wire");
            Assert.That(payloadOffset, Is.EqualTo(AunPacket.HeaderSize));
            Assert.That(buffer.Slice(payloadOffset, payload.Length).ToArray(), Is.EqualTo(payload));
        }

        [Test]
        public void SequenceNumber_IsLittleEndianOnTheWire()
        {
            Span<byte> buffer = new byte[AunPacket.HeaderSize];
            AunPacket.Encode(buffer, AunPacketType.Unicast, 0, 0, 0x000000FE, ReadOnlySpan<byte>.Empty);

            Assert.That(buffer[4], Is.EqualTo((byte)0xFE), "low byte first");
            Assert.That(buffer[5], Is.EqualTo((byte)0x00));
            Assert.That(buffer[6], Is.EqualTo((byte)0x00));
            Assert.That(buffer[7], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void TryDecode_TooShort_ReturnsFalse()
        {
            byte[] tooShort = { 0x02, 0x99, 0x80 };
            bool ok = AunPacket.TryDecode(tooShort, out _, out _, out _, out _, out _);
            Assert.That(ok, Is.False);
        }
    }
}
