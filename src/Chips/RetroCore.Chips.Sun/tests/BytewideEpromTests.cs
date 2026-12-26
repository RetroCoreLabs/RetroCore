//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The boot EPROM on an 8-bit bus: every CPU byte read is one byte cycle and is counted;
    /// debugger peeks and writes are not.
    /// </summary>
    [TestFixture]
    public class BytewideEpromTests
    {
        [Test]
        public void ReadByte_ReturnsTheImageAndCountsOneByteCycle()
        {
            BytewideEprom eprom = new BytewideEprom(0x7000_0000u, new byte[] { 0x01, 0x23, 0x45, 0x67 });

            Assert.That(eprom.ReadByte(0x7000_0001u), Is.EqualTo(0x23));
            Assert.That(eprom.ReadByte(0x7000_0003u), Is.EqualTo(0x67));
            Assert.That(eprom.PendingByteCycles, Is.EqualTo(2));
        }

        [Test]
        public void PeekAndWrite_AreNotByteCyclesAndChangeNothing()
        {
            BytewideEprom eprom = new BytewideEprom(0x7000_0000u, new byte[] { 0x01, 0x23 });

            Assert.That(eprom.PeekByte(0x7000_0000u), Is.EqualTo(0x01));
            eprom.WriteByte(0x7000_0000u, 0xFF);

            Assert.That(eprom.PendingByteCycles, Is.EqualTo(0));
            Assert.That(eprom.PeekByte(0x7000_0000u), Is.EqualTo(0x01), "an EPROM is not written by the CPU");
        }

        [Test]
        public void TakeByteCycles_ReturnsTheCountOnceAndStartsAgain()
        {
            BytewideEprom eprom = new BytewideEprom(0x7000_0000u, new byte[16]);
            for (uint a = 0; a < 4; a++)
            {
                eprom.ReadByte(0x7000_0000u + a);
            }

            Assert.That(eprom.TakeByteCycles(), Is.EqualTo(4));
            Assert.That(eprom.TakeByteCycles(), Is.EqualTo(0));
        }

        [Test]
        public void IsMappedAddress_CoversExactlyTheWindow()
        {
            BytewideEprom eprom = new BytewideEprom(0x7000_0000u, new byte[0x100]);

            Assert.That(eprom.IsMappedAddress(0x6FFF_FFFFu), Is.False);
            Assert.That(eprom.IsMappedAddress(0x7000_0000u), Is.True);
            Assert.That(eprom.IsMappedAddress(0x7000_00FFu), Is.True);
            Assert.That(eprom.IsMappedAddress(0x7000_0100u), Is.False);
        }
    }
}
