//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The DMA2 Ethernet channel against the NCR89C100 DMA2 chapter of the SBus I/O Chipset
    /// Data Manual (pages 3-13 to 3-22).
    /// </summary>
    [TestFixture]
    public class Dma2EthernetChannelTests
    {
        private const uint Base = 0x7840_0010;
        private const uint Csr = Base + 0x0;
        private const uint TstCsr = Base + 0x4;
        private const uint EBase = Base + 0xC;

        private byte[] _memory = Array.Empty<byte>();
        private uint _failAt;
        private int _reads;
        private int _writes;

        [SetUp]
        public void SetUp()
        {
            _memory = new byte[0x1_0000];
            _failAt = 0xFFFF_FFFF;
            _reads = 0;
            _writes = 0;
        }

        [Test]
        public void Reset_DeviceIdIs1010_BaseAddressIs0xFF()
        {
            // Pages 3-18 and 3-22.
            Dma2EthernetChannel e = Make();
            Assert.That(ReadCsr(e), Is.EqualTo(Dma2EthernetChannel.E_DEV_ID));
            Assert.That(e.ReadByte(EBase), Is.EqualTo(0xFF));
        }

        [Test]
        public void ByteStoreToECsr_IsRefused_AndSetsSlaveErr()
        {
            // Page 3-11: a byte or half-word access to an on-chip register gets an error
            // acknowledge; page 3-18: E_SLAVE_ERR is set on a slave access size error and reset
            // by a write of 1. The LX PROM's E_CSR test does exactly this (0x700043A0).
            Dma2EthernetChannel e = Make();
            SystemBus.SystemBus bus = OnBus(e, out int[] refusals);

            bus.WritePhysical32(Csr, 0, 0);
            bus.WritePhysical(Csr, 0, 0x80);

            Assert.That(refusals[0], Is.EqualTo(1), "the machine is told");
            Assert.That(e.EnetResetAsserted, Is.False, "the refused byte (E_RESET) did not reach the register");
            Assert.That(bus.ReadPhysical32(Csr, 0), Is.EqualTo(Dma2EthernetChannel.E_DEV_ID | Dma2EthernetChannel.E_SLAVE_ERR));

            bus.WritePhysical32(Csr, 0, Dma2EthernetChannel.E_SLAVE_ERR);
            Assert.That(bus.ReadPhysical32(Csr, 0), Is.EqualTo(Dma2EthernetChannel.E_DEV_ID));
        }

        [Test]
        public void HalfWordReadOfETstCsr_IsRefused_AndSetsSlaveErr()
        {
            Dma2EthernetChannel e = Make();
            SystemBus.SystemBus bus = OnBus(e, out int[] refusals);

            bus.ReadPhysical16(TstCsr, 0);

            Assert.That(refusals[0], Is.EqualTo(1));
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_SLAVE_ERR, Is.EqualTo(Dma2EthernetChannel.E_SLAVE_ERR));
        }

        [Test]
        public void WordStoreToEBaseAddr_IsTaken()
        {
            // The LX PROM writes E_BASE_ADDR with a word store of 0xFF000000 (measured).
            Dma2EthernetChannel e = Make();
            SystemBus.SystemBus bus = OnBus(e, out int[] refusals);

            bus.WritePhysical32(EBase, 0, 0x1200_0000);

            Assert.That(e.BaseAddress, Is.EqualTo(0x12));
            Assert.That(refusals[0], Is.EqualTo(0));
        }

        [Test]
        public void Write_StaysInTheCache_UntilADrain()
        {
            // Page 3-14: data from the ENET is packed into the E-cache and marked dirty.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetWrite16(0x100, 0x1234);
            e.EnetWrite16(0x102, 0x5678);
            e.EndEnetHold();
            Assert.That(_memory[0x100], Is.EqualTo(0), "not drained yet");

            WriteCsrLow(e, 0x00);
            WriteCsrMid(e, (byte)(Dma2EthernetChannel.E_DRAIN >> 8));
            Assert.That(_memory[0x100], Is.EqualTo(0x12));
            Assert.That(_memory[0x103], Is.EqualTo(0x78));
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_DRAIN, Is.EqualTo(0), "E_DRAIN clears itself");
        }

        [Test]
        public void SingleHalfWordHold_IsADescriptorWrite_AndDrains()
        {
            // Condition 2.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetWrite16(0x202, 0xABCD);
            Assert.That(_memory[0x202], Is.EqualTo(0));
            e.EndEnetHold();
            Assert.That(_memory[0x202], Is.EqualTo(0xAB));
            Assert.That(_memory[0x203], Is.EqualTo(0xCD));
        }

        [Test]
        public void DescriptorDrain_IsOffWithDsblWrDrn()
        {
            Dma2EthernetChannel e = Make();
            WriteCsrMid(e, (byte)(Dma2EthernetChannel.E_DSBL_WR_DRN >> 8));
            e.BeginEnetHold();
            e.EnetWrite16(0x202, 0xABCD);
            e.EndEnetHold();
            Assert.That(_memory[0x202], Is.EqualTo(0));
        }

        [Test]
        public void WritingTheLastByteOfALine_DrainsThatLine()
        {
            // Condition 1: the last byte is 0xF with 4-word lines.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetWrite16(0x30C, 0x1111);
            Assert.That(_memory[0x30C], Is.EqualTo(0));
            e.EnetWrite16(0x30E, 0x2222);
            Assert.That(_memory[0x30C], Is.EqualTo(0x11));
            Assert.That(_memory[0x30F], Is.EqualTo(0x22));
            e.EndEnetHold();
        }

        [Test]
        public void WriteMiss_WithBothLinesDirty_DrainsBoth()
        {
            // Condition 8.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetWrite16(0x400, 0x0101);
            e.EnetWrite16(0x410, 0x0202);
            Assert.That(_memory[0x400], Is.EqualTo(0));
            e.EnetWrite16(0x420, 0x0303);
            e.EndEnetHold();
            Assert.That(_memory[0x400], Is.EqualTo(0x01));
            Assert.That(_memory[0x410], Is.EqualTo(0x02));
            Assert.That(_memory[0x420], Is.EqualTo(0), "the new write is in the cache");
        }

        [Test]
        public void ByteStoreToLanceRap_IsRefused_AndSetsSlaveErr_AHalfWordStoreIsTaken()
        {
            // Page 3-11: "a byte or word access to a ENET register" gets an error acknowledge.
            // The LX PROM's "LANCE Address Port Tests" (0x70005718) make a byte store to RAP
            // (0x78C00002) and then read E_CSR = A0000040.
            Dma2EthernetChannel e = Make();
            FakeRegisters lance = new FakeRegisters(0x78C0_0000);
            SystemBus.SystemBus bus = OnBus(e, out int[] refusals);
            bus.GetSpaceMapper(0).InstallDevice(e.WrapEnetRegisters(lance), "LANCE through DMA2");

            bus.WritePhysical(0x78C0_0002, 0, 0x01);

            Assert.That(refusals[0], Is.EqualTo(1));
            Assert.That(lance.LastWrite, Is.EqualTo(0), "the refused byte did not reach the LANCE");
            Assert.That(bus.ReadPhysical32(Csr, 0), Is.EqualTo(Dma2EthernetChannel.E_DEV_ID | Dma2EthernetChannel.E_SLAVE_ERR));

            bus.WritePhysical16(0x78C0_0002, 0, 0x0001);
            Assert.That(refusals[0], Is.EqualTo(1), "a half-word store is taken");
            Assert.That(lance.LastWrite, Is.EqualTo(0x01));
        }

        [Test]
        public void SlaveRead_OfTheLance_Drains()
        {
            // Condition 3.
            Dma2EthernetChannel e = Make();
            FakeRegisters lance = new FakeRegisters(0x78C0_0000);
            var window = e.WrapEnetRegisters(lance);
            Fill(e, 0x500, 0x4242);
            window.ReadByte(0x78C0_0000);
            Assert.That(_memory[0x500], Is.EqualTo(0x42));
        }

        [Test]
        public void SlaveRead_NoDrainWithDsblRdDrn()
        {
            Dma2EthernetChannel e = Make();
            WriteCsrMid(e, (byte)(Dma2EthernetChannel.E_DSBL_RD_DRN >> 8));
            var window = e.WrapEnetRegisters(new FakeRegisters(0x78C0_0000));
            Fill(e, 0x500, 0x4242);
            window.ReadByte(0x78C0_0000);
            Assert.That(_memory[0x500], Is.EqualTo(0));
        }

        [Test]
        public void SlaveWrite_DrainsAndInvalidates()
        {
            // Condition 4 and invalidate condition 2.
            Dma2EthernetChannel e = Make();
            FakeRegisters lance = new FakeRegisters(0x78C0_0000);
            var window = e.WrapEnetRegisters(lance);
            Fill(e, 0x500, 0x4242);
            window.WriteByte(0x78C0_0002, 0x55);
            Assert.That(_memory[0x500], Is.EqualTo(0x42));
            Assert.That(lance.LastWrite, Is.EqualTo(0x55));
        }

        [Test]
        public void Read_FillsALine_AndConsumesTheBytes()
        {
            // Page 3-15: a miss fills the LRU line; a hit marks the bytes no longer valid.
            Dma2EthernetChannel e = Make();
            _memory[0x600] = 0xDE;
            _memory[0x601] = 0xAD;
            _memory[0x602] = 0xBE;
            _memory[0x603] = 0xEF;
            e.BeginEnetHold();
            Assert.That(e.EnetRead16(0x600), Is.EqualTo(0xDEAD));
            int afterFill = _reads;
            Assert.That(afterFill, Is.EqualTo(16), "one 4-word line");
            _memory[0x602] = 0x00;
            Assert.That(e.EnetRead16(0x602), Is.EqualTo(0xBEEF), "a hit comes from the cache");
            Assert.That(_reads, Is.EqualTo(afterFill));
            e.EndEnetHold();
        }

        [Test]
        public void Read_SameAddressTwice_IsPolling_AndInvalidates()
        {
            Dma2EthernetChannel e = Make();
            _memory[0x700] = 0x80;
            e.BeginEnetHold();
            e.EnetRead16(0x704);
            e.EndEnetHold();
            _memory[0x704] = 0x99;
            e.BeginEnetHold();
            Assert.That(e.EnetRead16(0x704), Is.EqualTo(0x9900), "the second read of 0x704 goes to memory");
            e.EndEnetHold();
        }

        // SunOS 4.1.4 sets E_DSBL_WR_INVAL. Its first packet after ifconfig: the LANCE had looked at
        // the empty descriptor, the driver filled it and wrote "transmit now", and the LANCE read the
        // new flags with the old address and length, both 0.
        [TestCase(false)]
        [TestCase(true)]
        public void Read_SameAddressTwice_IsPolling_AlsoWithACpuWriteToTheLanceBetween(bool inTheOtherLine)
        {
            Dma2EthernetChannel e = Make();
            FakeRegisters lance = new FakeRegisters(0x78C0_0000);
            var window = e.WrapEnetRegisters(lance);
            e.WriteByte(Csr + 1, (byte)(Dma2EthernetChannel.E_DSBL_WR_INVAL >> 16));
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_DSBL_WR_INVAL, Is.Not.Zero);

            e.BeginEnetHold();
            // A read elsewhere first puts the descriptor into the other of the two lines.
            if (inTheOtherLine) e.EnetRead16(0x200);
            Assert.That(e.EnetRead16(0x11A), Is.Zero);
            e.EndEnetHold();
            _memory[0x118] = 0x37;
            _memory[0x11A] = 0x83;
            _memory[0x11C] = 0xFF;
            window.WriteByte(0x78C0_0001, 0x48);

            e.BeginEnetHold();
            Assert.That(e.EnetRead16(0x11A), Is.EqualTo(0x8300));
            Assert.That(e.EnetRead16(0x118), Is.EqualTo(0x3700), "page 3-15: polling makes every byte invalid");
            Assert.That(e.EnetRead16(0x11C), Is.EqualTo(0xFF00));
            e.EndEnetHold();
        }

        [Test]
        public void ReadAfterWrite_DrainsFirst()
        {
            // Condition 9.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetWrite16(0x800, 0x7777);
            e.EnetWrite16(0x802, 0x7777);
            e.EndEnetHold();
            e.BeginEnetHold();
            Assert.That(e.EnetRead16(0x800), Is.EqualTo(0x7777));
            e.EndEnetHold();
            Assert.That(_memory[0x800], Is.EqualTo(0x77));
        }

        [Test]
        public void ReadAhead_AtLineByte6_FillsTheNextLine()
        {
            // Page 3-15.
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetRead16(0x906);
            e.EndEnetHold();
            Assert.That(_reads, Is.EqualTo(32), "the line and the next one");
        }

        [Test]
        public void ReadAhead_NotAcrossA4KPage()
        {
            Dma2EthernetChannel e = Make();
            e.BeginEnetHold();
            e.EnetRead16(0xFF6);
            e.EndEnetHold();
            Assert.That(_reads, Is.EqualTo(16));
        }

        [Test]
        public void FillError_SetsErrPend_AndInterruptsWhenEnabled()
        {
            // Page 3-15 "Memory Errors".
            Dma2EthernetChannel e = Make();
            bool irq = false;
            e.OnInterruptChanged += a => irq = a;
            WriteCsrLow(e, (byte)Dma2EthernetChannel.E_INT_EN);
            _failAt = 0xFF00_0A00;
            e.BeginEnetHold();
            Assert.Throws<InvalidOperationException>(() => e.EnetRead16(0xA00));
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_ERR_PEND, Is.Not.EqualTo(0));
            Assert.That(irq, Is.True);
        }

        // Page 3-15, "Memory Errors": e_rdy is withheld for the word that failed and for every one after
        // it, until E_ERR_PEND is cleared.
        [Test]
        public void MemoryError_WithholdsReady_UntilItIsCleared()
        {
            Dma2EthernetChannel e = Make();
            int withheld = 0;
            e.ReadyWithheld = () => withheld++;
            _failAt = 0xFF00_0A00;
            e.BeginEnetHold();
            e.EnetRead16(0xA00);
            Assert.That(withheld, Is.EqualTo(1));
            _failAt = 0xFFFF_FFFF;
            int reads = _reads;
            e.EnetRead16(0xA20);
            e.EnetWrite16(0xA40, 0x1234);
            e.EndEnetHold();
            Assert.That(withheld, Is.EqualTo(3));
            Assert.That(_reads, Is.EqualTo(reads), "no SBus access while the error is pending");
            WriteCsrLow(e, (byte)Dma2EthernetChannel.E_INVALIDATE);
            e.BeginEnetHold();
            e.EnetRead16(0xA20);
            Assert.That(withheld, Is.EqualTo(3));
            Assert.That(_reads, Is.GreaterThan(reads));
        }

        [Test]
        public void Invalidate_ClearsErrPend()
        {
            // Page 3-19.
            Dma2EthernetChannel e = Make();
            _failAt = 0xFF00_0A00;
            e.BeginEnetHold();
            Assert.Throws<InvalidOperationException>(() => e.EnetRead16(0xA00));
            e.EndEnetHold();
            WriteCsrLow(e, (byte)Dma2EthernetChannel.E_INVALIDATE);
            Assert.That(ReadCsr(e) & (Dma2EthernetChannel.E_ERR_PEND | Dma2EthernetChannel.E_INVALIDATE), Is.EqualTo(0));
        }

        [Test]
        public void ErrPend_StopsDraining()
        {
            // Page 3-15: none of the conditions drains while E_ERR_PEND is set.
            Dma2EthernetChannel e = Make();
            Fill(e, 0xB00, 0x1234);
            _failAt = 0xFF00_0B01;
            WriteCsrMid(e, (byte)(Dma2EthernetChannel.E_DRAIN >> 8));
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_ERR_PEND, Is.Not.EqualTo(0));
            Assert.That(_memory[0xB00], Is.EqualTo(0x12), "bytes before the failure went out");
            _failAt = 0xFFFF_FFFF;
            int writes = _writes;
            WriteCsrMid(e, (byte)(Dma2EthernetChannel.E_DRAIN >> 8));
            Assert.That(_writes, Is.EqualTo(writes));
        }

        [Test]
        public void EnetInterrupt_IsGatedByIntEn()
        {
            Dma2EthernetChannel e = Make();
            bool irq = false;
            e.OnInterruptChanged += a => irq = a;
            e.SetEnetInterrupt(true);
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_INT_PEND, Is.Not.EqualTo(0));
            Assert.That(irq, Is.False);
            WriteCsrLow(e, (byte)Dma2EthernetChannel.E_INT_EN);
            Assert.That(irq, Is.True);
        }

        [Test]
        public void EReset_HoldsTheLanceInReset_UntilWrittenZero()
        {
            // Page 3-19.
            Dma2EthernetChannel e = Make();
            bool reset = false;
            e.OnEnetResetChanged += a => reset = a;
            FakeRegisters lance = new FakeRegisters(0x78C0_0000);
            var window = e.WrapEnetRegisters(lance);
            WriteCsrLow(e, (byte)Dma2EthernetChannel.E_RESET);
            Assert.That(reset, Is.True);
            Assert.That(ReadCsr(e) & Dma2EthernetChannel.E_RESET, Is.Not.EqualTo(0));
            window.WriteByte(0x78C0_0002, 0x55);
            Assert.That(lance.LastWrite, Is.EqualTo(0), "no data reaches the LANCE in reset");
            WriteCsrLow(e, 0);
            Assert.That(reset, Is.False);
        }

        [Test]
        public void BaseAddress_DrivesBits31To24()
        {
            Dma2EthernetChannel e = Make();
            uint seen = 0;
            e.DvmaRead = (uint dvma, out byte value) =>
            {
                seen = dvma;
                value = 0;
                return true;
            };
            e.WriteByte(EBase, 0x12);
            e.BeginEnetHold();
            e.EnetRead16(0x34_5670);
            Assert.That(seen & 0xFFFF_FFF0, Is.EqualTo(0x1234_5670));
        }

        [Test]
        public void BaseAddress_AWordStoreOf0xFF000000_SetsItAndTheZeroBytesAreTaken()
        {
            // The LX PROM writes E_BASE_ADDR with one word store; measured, 0xFF lands at +0xC.
            Dma2EthernetChannel e = Make();
            e.WriteByte(EBase + 0x0, 0xFF);
            e.WriteByte(EBase + 0x1, 0x00);
            e.WriteByte(EBase + 0x2, 0x00);
            e.WriteByte(EBase + 0x3, 0x00);
            Assert.That(e.BaseAddress, Is.EqualTo(0xFF));
        }

        [Test]
        public void BaseAddress_BytesD_To_F_AreNotDescribed_SoNonZeroOrAReadFailsLoudly()
        {
            Dma2EthernetChannel e = Make();
            Assert.Throws<NotSupportedException>(() => e.WriteByte(EBase + 0x1, 0x01));
            Assert.Throws<NotSupportedException>(() => e.ReadByte(EBase + 0x3));
        }

        private static SystemBus.SystemBus OnBus(Dma2EthernetChannel e, out int[] refusals)
        {
            SystemBus.SystemBus bus = new SystemBus.SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("SBus");
            bus.GetSpaceMapper(0).InstallDevice(e, e.Name);
            int[] count = new int[1];
            bus.GetSpace(0)!.WrongWidthHandler = (address, space, widthBytes, isRead) => count[0]++;
            refusals = count;
            return bus;
        }

        private Dma2EthernetChannel Make()
        {
            Dma2EthernetChannel e = new Dma2EthernetChannel(Base);
            e.DvmaRead = Read;
            e.DvmaWrite = Write;
            return e;
        }

        private static void Fill(Dma2EthernetChannel e, uint address, ushort value)
        {
            // Two half-words, so the hold is not a descriptor write.
            e.BeginEnetHold();
            e.EnetWrite16(address, value);
            e.EnetWrite16(address + 2, value);
            e.EndEnetHold();
        }

        private bool Read(uint dvma, out byte value)
        {
            _reads++;
            value = 0;
            if (dvma == _failAt)
            {
                return false;
            }
            value = _memory[dvma & 0xFFFF];
            return true;
        }

        private bool Write(uint dvma, byte value)
        {
            _writes++;
            if (dvma == _failAt)
            {
                return false;
            }
            _memory[dvma & 0xFFFF] = value;
            return true;
        }

        private static uint ReadCsr(Dma2EthernetChannel e)
        {
            return (uint)((e.ReadByte(Csr) << 24) | (e.ReadByte(Csr + 1) << 16) | (e.ReadByte(Csr + 2) << 8) | e.ReadByte(Csr + 3));
        }

        private static void WriteCsrLow(Dma2EthernetChannel e, byte value) => e.WriteByte(Csr + 3, value);

        private static void WriteCsrMid(Dma2EthernetChannel e, byte value)
        {
            // The byte at +2 holds E_CSR bits 15:8.
            e.WriteByte(Csr + 2, value);
        }

        private sealed class FakeRegisters : RetroCore.Abstractions.Chips.IMemoryDevice
        {

            public byte PeekByte(uint address) => ReadByte(address);
            private readonly uint _start;

            public FakeRegisters(uint start)
            {
                _start = start;
            }

            public byte LastWrite { get; private set; }

            public string Name => "fake LANCE";

            public string ChipType => "fake";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;

            public uint EndAddress => _start + 3;

            public uint Size => 4;

            public ushort MemoryType { get; set; }

            public void Reset()
            {
            }

            public bool IsMappedAddress(uint address) => address >= _start && address <= _start + 3;

            public byte ReadByte(uint address) => 0;

            public void WriteByte(uint address, byte value) => LastWrite = value;
        }
    }
}
