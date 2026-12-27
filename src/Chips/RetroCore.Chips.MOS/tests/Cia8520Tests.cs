//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// What the 8520 does and the 6526 does not. Source: Amiga Hardware Reference Manual,
    /// appendix F; the rules marked so are not in the Commodore manuals.
    /// </summary>
    [TestFixture]
    public class Cia8520Tests
    {
        private const uint TALO = 4, TAHI = 5, TODLO = 8, TODMID = 9, TODHI = 0xA, UNUSED = 0xB, ICR = 0xD, CRA = 0xE, CRB = 0xF;
        private MOS6526 _cia = null!;

        [SetUp]
        public void SetUp() => _cia = NewChip(DeviceType.CIA8520);

        private static MOS6526 NewChip(DeviceType device)
        {
            MOS6526 cia = new MOS6526("test", device);
            cia.SetAddressRange(0, 15);
            cia.Reset();
            return cia;
        }

        private void Pulse(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _cia.SetTodInput(false);
                _cia.SetTodInput(true);
            }
        }

        private void SetCounter(uint value)
        {
            _cia.WriteByte(TODHI, (byte)(value >> 16));
            _cia.WriteByte(TODMID, (byte)(value >> 8));
            _cia.WriteByte(TODLO, (byte)value);
        }

        private uint ReadCounter()
        {
            uint high = _cia.ReadByte(TODHI);
            uint middle = _cia.ReadByte(TODMID);
            return (high << 16) | (middle << 8) | _cia.ReadByte(TODLO);
        }

        private bool TakeAlarmFlag()
        {
            _cia.Tick();
            _cia.Tick();
            return (_cia.ReadByte(ICR) & 0x04) != 0;
        }

        [Test]
        public void Counter_IsBinaryAnd24Bits()
        {
            SetCounter(0x0009FF);
            Pulse(1);
            Assert.That(ReadCounter(), Is.EqualTo(0x000A00u));
            SetCounter(0xFFFFFF);
            Pulse(2);
            Assert.That(ReadCounter(), Is.EqualTo(1u));
        }

        [Test]
        public void Counter_MovesWithThePin_NotWithTheClock()
        {
            SetCounter(5);
            for (int i = 0; i < 300_000; i++) _cia.Tick();
            _cia.SetTodInput(true);    // already high: no edge
            _cia.SetTodInput(false);   // falling edge: does not count
            Assert.That(ReadCounter(), Is.EqualTo(5u));
        }

        [Test]
        public void HighByteWrite_Stops_LowByteWrite_Starts()
        {
            SetCounter(0x10);
            _cia.WriteByte(TODHI, 1);
            Pulse(3);
            Assert.That(ReadCounter(), Is.EqualTo(0x010010u));
            _cia.WriteByte(TODLO, 0x20);
            Pulse(3);
            Assert.That(ReadCounter(), Is.EqualTo(0x010023u));
        }

        [Test]
        public void HighByteRead_FreezesReads_UntilTheLowByteIsRead()
        {
            SetCounter(0x0000FF);
            Assert.That(_cia.ReadByte(TODHI), Is.Zero);
            Pulse(1);
            Assert.That(_cia.ReadByte(TODMID), Is.Zero);
            Assert.That(_cia.ReadByte(TODLO), Is.EqualTo(0xFF));
            Assert.That(ReadCounter(), Is.EqualTo(0x100u), "it went on counting meanwhile");
        }

        [Test]
        public void APeek_FreezesNothing()
        {
            SetCounter(0x0000FF);
            _ = _cia.PeekByte(TODHI);
            Pulse(1);
            Assert.That(_cia.ReadByte(TODMID), Is.EqualTo(1));
        }

        [Test]
        public void Alarm_RaisesItsFlag_AndIsNotReadable()
        {
            SetCounter(0x10);
            _cia.WriteByte(CRB, 0x80);
            SetCounter(0x000012);
            _cia.WriteByte(CRB, 0x00);
            Assert.That(ReadCounter(), Is.EqualTo(0x10u));
            Pulse(1);
            Assert.That(TakeAlarmFlag(), Is.False);
            Pulse(1);
            Assert.That(TakeAlarmFlag(), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RollOverFault_ComparesAHalfChangedCount(bool olderPart)
        {
            _cia.TodRollOverFault = olderPart;
            _cia.WriteByte(CRB, 0x80);
            SetCounter(0x002000);
            _cia.WriteByte(CRB, 0x00);
            SetCounter(0x002FFF);
            Assert.That(TakeAlarmFlag(), Is.False);
            Pulse(1);
            Assert.That(TakeAlarmFlag(), Is.EqualTo(olderPart));
        }

        [Test]
        public void RegisterB_And_ControlBit7_AreNotThere()
        {
            _cia.WriteByte(UNUSED, 0x12);
            Assert.That(_cia.ReadByte(UNUSED), Is.EqualTo(0xFF));
            _cia.WriteByte(CRA, 0x88);
            Assert.That(_cia.ReadByte(CRA), Is.EqualTo(0x08));
        }

        [TestCase(DeviceType.CIA8520, true)]
        [TestCase(DeviceType.CIA6526R1, false)]
        public void OneShot_HighByteWrite_StartsTheTimer(DeviceType device, bool starts)
        {
            MOS6526 cia = NewChip(device);
            cia.WriteByte(CRA, 0x08);
            cia.WriteByte(TALO, 20);
            cia.WriteByte(TAHI, 0);
            Assert.That((cia.ReadByte(CRA) & 1) != 0, Is.EqualTo(starts));
            for (int i = 0; i < 30; i++) cia.Tick();
            Assert.That((cia.ReadByte(ICR) & 1) != 0, Is.EqualTo(starts));
            Assert.That(cia.ReadByte(CRA) & 1, Is.Zero, "one-shot stops by itself");
        }
    }
}
