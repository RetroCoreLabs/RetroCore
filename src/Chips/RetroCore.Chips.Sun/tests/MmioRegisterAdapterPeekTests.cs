//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The Sun-4m register windows: a debugger peek changes nothing, and a CPU word write makes no read.
    /// </summary>
    /// <remarks>
    /// Before PeekRegister existed, PeekByte fell through to ReadByte, so chip.read and chip.dump
    /// cleared the AFSR, the timer's L bit and SYS_RESETSTAT; and every WriteByte read the
    /// register first to get a baseline, so a store fired the same read side effects.
    /// </remarks>
    [TestFixture]
    public sealed class MmioRegisterAdapterPeekTests
    {
        private const uint Base = 0x1000_0000u;

        [Test]
        public void IommuAfsr_PeekLeavesItSet_ARealReadClearsIt()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            Sun4mIommuBusAdapter adapter = new Sun4mIommuBusAdapter(iommu, Base, 0x2004u);
            iommu.AsyncFaultStatus = 0x8080_0000u;

            Assert.That(PeekWord(adapter, Base + 0x1000u), Is.EqualTo(0x8080_0000u), "peek sees the value");
            Assert.That(iommu.AsyncFaultStatus, Is.EqualTo(0x8080_0000u), "peek must not clear it");

            Assert.That(ReadWord(adapter, Base + 0x1000u), Is.EqualTo(0x8080_0000u), "a real read returns it");
            Assert.That(iommu.AsyncFaultStatus, Is.EqualTo(0u), "a real read clears it (4.0.6.5)");
        }

        [Test]
        public void IommuMemoryFaultStatus_PeekFailsLoudly_AndNeverAsksTheMachine()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            Sun4mIommuBusAdapter adapter = new Sun4mIommuBusAdapter(iommu, Base, 0x2004u);
            int asked = 0;
            iommu.LastMemoryRequest = () =>
            {
                asked++;
                return new Sun4mIommu.MemoryRequest(Sun4mIommu.MemoryRequestType.Read64, true, true, false, false, 0u);
            };

            Assert.Throws<NotSupportedException>(() => adapter.PeekByte(Base + 0x1020u));
            Assert.Throws<NotSupportedException>(() => adapter.PeekByte(Base + 0x1024u));
            Assert.That(asked, Is.EqualTo(0));
        }

        [Test]
        public void IommuMemoryFaultStatus_AWordWrite_MakesNoRead()
        {
            // The PROM's mfsr! stores the value it read back. A read here would ask the machine for
            // the last request outside a load, which it cannot answer.
            Sun4mIommu iommu = new Sun4mIommu();
            Sun4mIommuBusAdapter adapter = new Sun4mIommuBusAdapter(iommu, Base, 0x2004u);
            int asked = 0;
            uint written = 0;
            iommu.LastMemoryRequest = () =>
            {
                asked++;
                return new Sun4mIommu.MemoryRequest(Sun4mIommu.MemoryRequestType.Read64, true, true, false, false, 0u);
            };
            iommu.MemoryFaultWritten = (offset, value) => written = value;

            WriteWord(adapter, Base + 0x1020u, 0x0180_0810u);

            Assert.That(asked, Is.EqualTo(0), "no read of the register");
            Assert.That(written, Is.EqualTo(0x0180_0810u));
        }

        [Test]
        public void TimerLimit_PeekLeavesLSet_ARealReadClearsIt()
        {
            SlavioTimer timer = new SlavioTimer();
            SlavioTimerBusAdapter adapter = new SlavioTimerBusAdapter(timer, channel: 1, Base);
            timer.WriteChannelRegister(channel: 1, offset: 0, value: 0x1000u);
            timer.WriteChannelRegister(channel: 1, offset: 12, value: 1u);
            timer.Tick(nanoseconds: 0x2000 * 500);

            Assert.That(PeekWord(adapter, Base) & SlavioTimer.TimerReached, Is.EqualTo(SlavioTimer.TimerReached));
            Assert.That(PeekWord(adapter, Base) & SlavioTimer.TimerReached, Is.EqualTo(SlavioTimer.TimerReached), "peek must not clear L");

            Assert.That(ReadWord(adapter, Base) & SlavioTimer.TimerReached, Is.EqualTo(SlavioTimer.TimerReached), "a real read returns L");
            Assert.That(PeekWord(adapter, Base) & SlavioTimer.TimerReached, Is.EqualTo(0u), "a real read clears L");
        }

        [Test]
        public void SysCtrl_PeekLeavesResetStatusSet()
        {
            SlavioMisc misc = new SlavioMisc();
            SlavioMiscSysCtrlBusAdapter adapter = new SlavioMiscSysCtrlBusAdapter(misc, Base);
            misc.WriteSysCtrl(0x01);                      // SYS_RESET sets SYS_RESETSTAT

            Assert.That(PeekWord(adapter, Base) & 0x02u, Is.EqualTo(0x02u));
            Assert.That(PeekWord(adapter, Base) & 0x02u, Is.EqualTo(0x02u), "peek must not clear it");
            Assert.That(ReadWord(adapter, Base) & 0x02u, Is.EqualTo(0x02u));
            Assert.That(PeekWord(adapter, Base) & 0x02u, Is.EqualTo(0u), "a real read clears it");
        }

        [Test]
        public void PartialWrite_KeepsTheBytesItDidNotWrite()
        {
            // One byte of the IOMMU base register, then an access to another word flushes it.
            Sun4mIommu iommu = new Sun4mIommu();
            Sun4mIommuBusAdapter adapter = new Sun4mIommuBusAdapter(iommu, Base, 0x2004u);
            WriteWord(adapter, Base + 4u, 0x0123_4400u);

            adapter.WriteByte(Base + 6u, 0x88);
            adapter.WriteByte(Base + 0u, 0x00);       // a different word: the partial write goes out

            Assert.That(iommu.BaseRegister, Is.EqualTo(0x0123_8800u & 0x07FF_FC00u));
        }

        [Test]
        public void AWordTheRegisterRefuses_LeavesNoBytesBehind()
        {
            // A register that throws on a word must not leave the adapter holding its four bytes:
            // the next write to that word would then go out on its first byte, mixed with them.
            RefusingRegister adapter = new RefusingRegister(Base);
            Assert.Throws<NotSupportedException>(() => WriteWord(adapter, Base, 0x8000_0000u));

            WriteWord(adapter, Base, 0x0000_0001u);

            Assert.That(adapter.Writes, Is.EqualTo(1), "only the second word reaches the register");
            Assert.That(adapter.Last, Is.EqualTo(0x0000_0001u), "with its own four bytes");
        }

        private static uint PeekWord(MmioRegisterAdapter adapter, uint address)
            => ((uint)adapter.PeekByte(address) << 24) | ((uint)adapter.PeekByte(address + 1) << 16)
             | ((uint)adapter.PeekByte(address + 2) << 8) | adapter.PeekByte(address + 3);

        private static uint ReadWord(MmioRegisterAdapter adapter, uint address)
            => ((uint)adapter.ReadByte(address) << 24) | ((uint)adapter.ReadByte(address + 1) << 16)
             | ((uint)adapter.ReadByte(address + 2) << 8) | adapter.ReadByte(address + 3);

        private static void WriteWord(MmioRegisterAdapter adapter, uint address, uint value)
        {
            adapter.WriteByte(address, (byte)(value >> 24));
            adapter.WriteByte(address + 1, (byte)(value >> 16));
            adapter.WriteByte(address + 2, (byte)(value >> 8));
            adapter.WriteByte(address + 3, (byte)value);
        }

        // One register at offset 0 that refuses any word with bit 31 set.
        private sealed class RefusingRegister : MmioRegisterAdapter
        {
            public int Writes;
            public uint Last;

            public RefusingRegister(uint baseAddress)
                : base(baseAddress, 4u)
            {
            }

            protected override uint ReadRegister(uint wordOffset) => Last;

            protected override uint PeekRegister(uint wordOffset) => Last;

            protected override void WriteRegister(uint wordOffset, uint value)
            {
                if ((value & 0x8000_0000u) != 0)
                {
                    throw new NotSupportedException("refused");
                }
                Writes++;
                Last = value;
            }
        }
    }
}
