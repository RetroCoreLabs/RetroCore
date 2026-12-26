//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.S370Channel.Tests
{
    /// <summary>CAW, CCW and CSW layouts from GA22-7000-4 pages 209-211 and 227-228.</summary>
    [TestFixture]
    public sealed class S370ChannelWordsTests
    {
        [Test]
        public void CCW_fields_come_from_the_bit_positions_in_the_manual()
        {
            // Read (02) 80 bytes to 0x012345, chain command + SLI, flags byte 0x60, bits 40-47 junk.
            S370Ccw ccw = new S370Ccw(0x02012345_60AB0050ul);
            Assert.That(ccw.Command, Is.EqualTo(0x02));
            Assert.That(ccw.DataAddress, Is.EqualTo(0x012345u));
            Assert.That(ccw.Has(S370Ccw.ChainCommand), Is.True);
            Assert.That(ccw.Has(S370Ccw.SuppressLength), Is.True);
            Assert.That(ccw.Has(S370Ccw.ChainData), Is.False);
            Assert.That(ccw.Count, Is.EqualTo((ushort)80));
            Assert.That(ccw.IsTransferInChannel, Is.False);
        }

        [Test]
        public void TIC_is_any_command_code_ending_in_1000()
        {
            Assert.That(new S370Ccw(0x08000100_00000000ul).IsTransferInChannel, Is.True);
            Assert.That(new S370Ccw(0xF8000100_00000000ul).IsTransferInChannel, Is.True);
            Assert.That(new S370Ccw(0x09000100_00000000ul).IsTransferInChannel, Is.False);
        }

        [TestCase(0x30000100u, 3, 0x000100u, true)]
        [TestCase(0x31000100u, 3, 0x000100u, false)]   // bit 7 set
        [TestCase(0x00000104u, 0, 0x000104u, false)]   // not a doubleword boundary
        public void CAW_key_address_and_validity(uint word, int key, uint address, bool valid)
        {
            S370Caw caw = new S370Caw(word);
            Assert.That(caw.Key, Is.EqualTo(key));
            Assert.That(caw.CcwAddress, Is.EqualTo(address));
            Assert.That(caw.IsValid, Is.EqualTo(valid));
        }

        [Test]
        public void CSW_puts_each_field_in_its_place()
        {
            ulong csw = S370Csw.Build(5, 1, 0x000208, S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd,
                S370ChannelStatus.IncorrectLength, 0x0010);
            Assert.That(csw, Is.EqualTo(0x51000208_0C400010ul));
        }
    }
}
