//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The two "the guest touched this port" notices of the 6522 that a board uses when the
    /// access itself, not the value, does something: <see cref="MOS6522VIA.OnPortAWrite"/>
    /// (every write of register 1) and <see cref="MOS6522VIA.OnPortBRead"/> (every real read of
    /// register 0).
    /// </summary>
    /// <remarks>
    /// Why they exist: the 1571 disk drive ROM (310654-05, $978C-$97E6) waits for the byte-ready
    /// latch with <c>BIT $180F / BMI</c> and drops it again with <c>BIT $1C00</c> (a Port B
    /// read) or <c>STA $1C01</c> (a Port A write). Two equal bytes in a row are normal on a disk,
    /// so the notice must come also when the value written did not change.
    /// </remarks>
    [TestFixture]
    public class MOS6522PortAccessNotifyTests
    {
        private const uint RB = 0x0;
        private const uint RA = 0x1;
        private const uint DDRB = 0x2;
        private const uint DDRA = 0x3;

        private int _count;
        private byte _lastData;
        private byte _lastMask;

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-port-notify-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        private void OnWrite(byte data, byte mask)
        {
            _count++;
            _lastData = data;
            _lastMask = mask;
        }

        private void OnRead(byte value)
        {
            _count++;
            _lastData = value;
        }

        [SetUp]
        public void SetUp()
        {
            _count = 0;
            _lastData = 0;
            _lastMask = 0;
        }

        [Test]
        public void PortAWrite_IsReportedForEveryWrite_AlsoWhenTheByteIsTheSame()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xFF);
            via.OnPortAWrite += OnWrite;

            via.WriteByte(RA, 0x55);
            via.WriteByte(RA, 0x55);
            via.WriteByte(RA, 0x55);

            Assert.That(_count, Is.EqualTo(3), "each write of register 1 gives one notice, same byte or not");
            Assert.That(_lastData, Is.EqualTo((byte)0x55));
            Assert.That(_lastMask, Is.EqualTo((byte)0xFF), "the mask is the DDRA");
        }

        [Test]
        public void PortBRead_IsReportedWithTheValueRead_ButNotForAPeek()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0x0F);
            via.WriteByte(RB, 0x05);
            via.SetPortBInput(0xA0);
            via.OnPortBRead += OnRead;

            byte peeked = via.PeekByte(RB);
            Assert.That(_count, Is.EqualTo(0), "a debugger peek is not a guest read");

            byte read = via.ReadByte(RB);
            Assert.That(_count, Is.EqualTo(1));
            Assert.That(read, Is.EqualTo((byte)0xA5), "output bits from ORB, input bits from the pins");
            Assert.That(_lastData, Is.EqualTo(read), "the notice carries the value the read returned");
            Assert.That(peeked, Is.EqualTo(read));
        }
    }
}
