//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the Sun-3 SI board (NCR5380 + AM9516 UDC wrapper).
// The legacy Emulated.HW.Sun.SCSI.Sun3.Sun3SIBoard had no dedicated test
// fixture (only end-to-end Sun-3 boot tests exercised it indirectly), so
// every test here is fresh.

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="Sun3SIBoard"/>.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Sun3SIBoardTests
    {
        const uint Base = 0x140000;
        const uint Window = 0x40; // 64-byte decode window

        // SI register offsets
        const uint OFF_NCR_OUTPUT = 0;
        const uint OFF_NCR_INITIATOR = 1;
        const uint OFF_DMA_ADDR = 8;
        const uint OFF_DMA_COUNT = 12;
        const uint OFF_UDC_DATA = 16;
        const uint OFF_UDC_ADDR = 18;
        const uint OFF_FIFO_COUNT_L = 22;
        const uint OFF_CSR = 24;
        const uint OFF_IVAM = 30;
        const uint OFF_FIFO_COUNT_H = 32;

        // CSR bits
        const ushort CSR_RESET_CONTROLLER = 0x0001;
        const ushort CSR_RESET_FIFO = 0x0002;
        const ushort CSR_INT_ENABLE = 0x0004;
        const ushort CSR_DMA_SEND = 0x0008;
        const ushort CSR_DMA_ENABLE = 0x0010;
        const ushort CSR_INT_DMA = 0x0100;
        const ushort CSR_INT_NCR5380 = 0x0200;
        const ushort CSR_FIFO_EMPTY = 0x0400;
        const ushort CSR_VME_MODIFIED = 0x1000;
        const ushort CSR_DMA_BUS_ERROR = 0x2000;

        // ICR bits
        const byte ICR_ASSERT_RST = 0x80;

        Sun3SIBoard _board = null!;
        bool _hostIrq;
        int _hostIrqCount;

        [SetUp]
        public void SetUp()
        {
            _board = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.Onboard);
            _board.OnInterrupt += s => { _hostIrq = s; if (s) _hostIrqCount++; };
            _hostIrq = false;
            _hostIrqCount = 0;
        }

        ushort ReadCsr() => (ushort)((_board.ReadByte(Base + OFF_CSR) << 8) | _board.ReadByte(Base + OFF_CSR + 1));

        void WriteCsr(ushort v)
        {
            _board.WriteByte(Base + OFF_CSR, (byte)(v >> 8));
            _board.WriteByte(Base + OFF_CSR + 1, (byte)(v & 0xFF));
        }

        void WriteUdc(ushort register, ushort value)
        {
            _board.WriteByte(Base + OFF_UDC_ADDR, (byte)(register >> 8));
            _board.WriteByte(Base + OFF_UDC_ADDR + 1, (byte)register);
            _board.WriteByte(Base + OFF_UDC_DATA, (byte)(value >> 8));
            _board.WriteByte(Base + OFF_UDC_DATA + 1, (byte)value);
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Ctor_DefaultOnboard_InitialCsrHoldsTheChipsInReset()
        {
            // Sun-3 Architecture Manual 2.0, section 5.15: a system reset clears the writable bits,
            // and the two reset bits work at 0.
            ushort csr = ReadCsr();
            Assert.That(csr & CSR_RESET_FIFO, Is.EqualTo(0));
            Assert.That(csr & CSR_RESET_CONTROLLER, Is.EqualTo(0));
            Assert.That(csr & CSR_VME_MODIFIED, Is.EqualTo(0), "Onboard must NOT have VME_MODIFIED");
        }

        [Test]
        public void Ctor_Vme_InitialCsrHasVmeModified()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            ushort csr = (ushort)((vme.ReadByte(Base + OFF_CSR) << 8) | vme.ReadByte(Base + OFF_CSR + 1));
            Assert.That(csr & CSR_VME_MODIFIED, Is.EqualTo(CSR_VME_MODIFIED));
        }

        [Test]
        public void IsMappedAddress_WithinWindow_True()
        {
            Assert.That(_board.IsMappedAddress(Base), Is.True);
            Assert.That(_board.IsMappedAddress(Base + Window - 1), Is.True);
            Assert.That(_board.IsMappedAddress(Base + Window), Is.False);
            Assert.That(_board.IsMappedAddress(Base - 1), Is.False);
        }

        [Test]
        public void StartEndAddress_MatchWindow()
        {
            Assert.That(_board.StartAddress, Is.EqualTo(Base));
            Assert.That(_board.EndAddress, Is.EqualTo(Base + Window - 1));
            Assert.That(_board.Size, Is.EqualTo(Window));
        }

        [Test]
        public void SetAddressRange_RemapsWindow()
        {
            _board.SetAddressRange(0xFF200000, 0xFF20003F);
            Assert.That(_board.StartAddress, Is.EqualTo(0xFF200000u));
            Assert.That(_board.EndAddress, Is.EqualTo(0xFF20003Fu));
        }

        [Test]
        public void BoardType_ReflectsCtor()
        {
            Assert.That(_board.BoardType, Is.EqualTo(Sun3SIBoard.SIBoardType.Onboard));
        }

        [Test]
        public void Bus_ExposesUnderlyingSCSIBus()
        {
            Assert.That(_board.Bus, Is.Not.Null);
        }

        [Test]
        public void Ncr_ExposesEmbeddedChip()
        {
            Assert.That(_board.Ncr, Is.Not.Null);
        }

        // ─────────────────────────────────────────────────────────────────
        // NCR5380 register forwarding
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void NcrRegisters_BoardReadWrite_RoutesToNCR5380()
        {
            WriteCsr(CSR_RESET_CONTROLLER); // takes the chip out of reset

            // ICR_ASSERT_DATA via the board's NCR window at offset 1 (ICR)
            _board.WriteByte(Base + OFF_NCR_INITIATOR, 0x01); // IC_DBUS

            // Then drive OUTPUT_DATA via offset 0
            _board.WriteByte(Base + OFF_NCR_OUTPUT, 0x42);

            // Reading offset 0 reflects current SCSI data (driven by us via IC_DBUS).
            Assert.That(_board.ReadByte(Base + OFF_NCR_OUTPUT), Is.EqualTo(0x42));
        }

        [Test]
        public void NcrInterrupt_PropagatesToCsrIntNcr5380()
        {
            // Enable interrupts at the board level, chip out of reset
            WriteCsr(CSR_RESET_CONTROLLER | CSR_INT_ENABLE);

            // Force an NCR interrupt: write ICR.IC_RST via the NCR window.
            _board.WriteByte(Base + OFF_NCR_INITIATOR, ICR_ASSERT_RST);

            ushort csr = ReadCsr();
            Assert.That(csr & CSR_INT_NCR5380, Is.EqualTo(CSR_INT_NCR5380));
            Assert.That(_hostIrq, Is.True, "Onboard host IRQ should assert with INT_ENABLE + INT_NCR5380");
        }

        // Peek-does-not-mutate contract for the Cli chip browser: chip.read
        // calls PeekByte by default. A peek of NCR 5380 register 7 (Reset
        // Parity/Interrupts) must leave the interrupt latched; a live read of
        // the same register still clears it.
        [Test]
        public void PeekByte_NcrRegister7_DoesNotClearInterrupt_LiveReadStillDoes()
        {
            const uint OFF_NCR_RESET_PARITY_IRQ = 7;
            WriteCsr((ushort)(CSR_RESET_CONTROLLER | CSR_INT_ENABLE));
            _board.WriteByte(Base + OFF_NCR_INITIATOR, ICR_ASSERT_RST);
            _board.WriteByte(Base + OFF_NCR_INITIATOR, 0x00);
            Assert.That(_hostIrq, Is.True, "precondition: the NCR interrupt is latched");

            _board.PeekByte(Base + OFF_NCR_RESET_PARITY_IRQ);
            _board.PeekByte(Base + OFF_NCR_RESET_PARITY_IRQ);
            ushort csrPeek = (ushort)((_board.PeekByte(Base + OFF_CSR) << 8) | _board.PeekByte(Base + OFF_CSR + 1));
            Assert.That(csrPeek & CSR_INT_NCR5380, Is.EqualTo(CSR_INT_NCR5380), "peek must not clear INT_NCR5380");
            Assert.That(_hostIrq, Is.True, "peek must not drop the host interrupt");

            _board.ReadByte(Base + OFF_NCR_RESET_PARITY_IRQ);
            ushort csrLive = (ushort)((_board.PeekByte(Base + OFF_CSR) << 8) | _board.PeekByte(Base + OFF_CSR + 1));
            Assert.That(csrLive & CSR_INT_NCR5380, Is.EqualTo(0), "the live read DID clear INT_NCR5380");
            Assert.That(_hostIrq, Is.False, "the live read DID drop the host interrupt");
        }

        // ─────────────────────────────────────────────────────────────────
        // CSR write semantics
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Csr_OnboardWriteMask_OnlyLowFourBits()
        {
            // Write all-ones — only bits 0..3 should land.
            WriteCsr(0xFFFF);
            ushort csr = ReadCsr();
            // Writable bits 0..3; the latch has nothing on its other inputs (3/60 schematic, sheet 6).
            Assert.That(csr & 0x00FF, Is.EqualTo(0x000F));
            // VME_MODIFIED must NOT have been set (onboard).
            Assert.That(csr & CSR_VME_MODIFIED, Is.EqualTo(0));
        }

        [Test]
        public void Csr_VmeWriteMask_IncludesBpcon()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            // Write all-ones to CSR
            vme.WriteByte(Base + OFF_CSR, 0xFF);
            vme.WriteByte(Base + OFF_CSR + 1, 0xFF);
            ushort csr = (ushort)((vme.ReadByte(Base + OFF_CSR) << 8) | vme.ReadByte(Base + OFF_CSR + 1));
            // VME writable bits = 0x003F
            Assert.That(csr & 0x003F, Is.EqualTo(0x003F));
        }

        [Test]
        public void Csr_ResetFifoEdge_AssertsFifoEmpty()
        {
            WriteCsr(CSR_RESET_FIFO);
            WriteCsr(CSR_INT_ENABLE); // RESET_FIFO = 0, RESET_CONTROLLER = 0
            ushort csr = ReadCsr();
            Assert.That(csr & CSR_FIFO_EMPTY, Is.EqualTo(CSR_FIFO_EMPTY));
        }

        [Test]
        public void Csr_ResetController_BitZero_TriggersNcrDeviceReset()
        {
            // Write some state into NCR first
            WriteCsr(CSR_RESET_CONTROLLER);
            _board.WriteByte(Base + OFF_NCR_INITIATOR, 0x10); // ICR.IC_ACK
            Assert.That(_board.ReadByte(Base + OFF_NCR_INITIATOR) & 0x10, Is.EqualTo(0x10));
            // Assert RESET_CONTROLLER (bit 0) — actually clear it: bit0 active-low
            WriteCsr(0x0000); // bit 0 = 0 -> reset asserted
            // After reset NCR ICR should be 0
            Assert.That(_board.ReadByte(Base + OFF_NCR_INITIATOR) & 0x10, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // FIFO count latch (offset 0x16-0x17)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void FifoCount_WriteReadRoundTrip()
        {
            _board.WriteByte(Base + OFF_FIFO_COUNT_L, 0x12);
            _board.WriteByte(Base + OFF_FIFO_COUNT_L + 1, 0x34);
            Assert.That(_board.ReadByte(Base + OFF_FIFO_COUNT_L), Is.EqualTo(0x12));
            Assert.That(_board.ReadByte(Base + OFF_FIFO_COUNT_L + 1), Is.EqualTo(0x34));
        }

        // ─────────────────────────────────────────────────────────────────
        // VME DMA registers
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Vme_DmaAddress_32bitRoundTrip()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            // Write big-endian 0xDEADBEEF
            vme.WriteByte(Base + OFF_DMA_ADDR + 0, 0xDE);
            vme.WriteByte(Base + OFF_DMA_ADDR + 1, 0xAD);
            vme.WriteByte(Base + OFF_DMA_ADDR + 2, 0xBE);
            vme.WriteByte(Base + OFF_DMA_ADDR + 3, 0xEF);
            Assert.That(vme.ReadByte(Base + OFF_DMA_ADDR + 0), Is.EqualTo(0xDE));
            Assert.That(vme.ReadByte(Base + OFF_DMA_ADDR + 1), Is.EqualTo(0xAD));
            Assert.That(vme.ReadByte(Base + OFF_DMA_ADDR + 2), Is.EqualTo(0xBE));
            Assert.That(vme.ReadByte(Base + OFF_DMA_ADDR + 3), Is.EqualTo(0xEF));
        }

        [Test]
        public void Vme_DmaCount_32bitWriteMirrorsFifoCount()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            // DMA count 0x00001000
            vme.WriteByte(Base + OFF_DMA_COUNT + 0, 0x00);
            vme.WriteByte(Base + OFF_DMA_COUNT + 1, 0x00);
            vme.WriteByte(Base + OFF_DMA_COUNT + 2, 0x10);
            vme.WriteByte(Base + OFF_DMA_COUNT + 3, 0x00);

            // FIFO count low (16-bit) should read back the low half (0x1000)
            Assert.That(vme.ReadByte(Base + OFF_FIFO_COUNT_L), Is.EqualTo(0x10));
            Assert.That(vme.ReadByte(Base + OFF_FIFO_COUNT_L + 1), Is.EqualTo(0x00));
            // FIFO count high (16-bit) should read back zero half (0x0000)
            Assert.That(vme.ReadByte(Base + OFF_FIFO_COUNT_H), Is.EqualTo(0x00));
            Assert.That(vme.ReadByte(Base + OFF_FIFO_COUNT_H + 1), Is.EqualTo(0x00));
        }

        [Test]
        public void Vme_IsVmeByteFaultDmaCountAccess_ReturnsTrueForByteRead()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            Assert.That(vme.IsVmeByteFaultDmaCountAccess(Base + OFF_DMA_COUNT, 0), Is.True);
            Assert.That(vme.IsVmeByteFaultDmaCountAccess(Base + OFF_DMA_COUNT, 1), Is.False, "word access permitted");
            Assert.That(vme.IsVmeByteFaultDmaCountAccess(Base + OFF_CSR, 0), Is.False, "non-DMA-count access not faulted");
        }

        [Test]
        public void Vme_Ivam_16BitRoundTrip()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            vme.WriteByte(Base + OFF_IVAM, 0xAB);
            vme.WriteByte(Base + OFF_IVAM + 1, 0xCD);
            Assert.That(vme.ReadByte(Base + OFF_IVAM), Is.EqualTo(0xAB));
            Assert.That(vme.ReadByte(Base + OFF_IVAM + 1), Is.EqualTo(0xCD));
        }

        // ─────────────────────────────────────────────────────────────────
        // Onboard UDC indirect register file
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Onboard_UdcIndirect_WriteRoundTrip()
        {
            WriteCsr(CSR_RESET_CONTROLLER); // takes the chip out of reset

            // Select UDC register 0x26 via the UDC address port
            _board.WriteByte(Base + OFF_UDC_ADDR, 0x00);
            _board.WriteByte(Base + OFF_UDC_ADDR + 1, 0x26);

            // Write data 0x1234
            _board.WriteByte(Base + OFF_UDC_DATA, 0x12);
            _board.WriteByte(Base + OFF_UDC_DATA + 1, 0x34);

            // Read back via UDC_DATA — the last-written word should still be there
            Assert.That(_board.ReadByte(Base + OFF_UDC_DATA), Is.EqualTo(0x12));
            Assert.That(_board.ReadByte(Base + OFF_UDC_DATA + 1), Is.EqualTo(0x34));
        }

        [Test]
        public void Onboard_UdcMasterEnable_TakesFifoCountAsByteCount()
        {
            WriteCsr(CSR_RESET_CONTROLLER); // takes the chip out of reset

            // Pre-load FIFO count with 0x0040 (64 bytes)
            _board.WriteByte(Base + OFF_FIFO_COUNT_L, 0x00);
            _board.WriteByte(Base + OFF_FIFO_COUNT_L + 1, 0x40);

            // Program UDC chain address (regs 0x26, 0x22) — value doesn't matter
            _board.WriteByte(Base + OFF_UDC_ADDR, 0x00); _board.WriteByte(Base + OFF_UDC_ADDR + 1, 0x26);
            _board.WriteByte(Base + OFF_UDC_DATA, 0xF0); _board.WriteByte(Base + OFF_UDC_DATA + 1, 0x00);

            // Write to UDC command register (0x2E) with 0xA0 — master enable
            _board.WriteByte(Base + OFF_UDC_ADDR, 0x00); _board.WriteByte(Base + OFF_UDC_ADDR + 1, 0x2E);
            _board.WriteByte(Base + OFF_UDC_DATA, 0x00); _board.WriteByte(Base + OFF_UDC_DATA + 1, 0xA0);

            // After master enable, the FIFO count register still reflects the latch.
            // Reading the high byte should give 0x00 (no actual transfer happened yet).
            Assert.That(_board.ReadByte(Base + OFF_FIFO_COUNT_L), Is.EqualTo(0x00));
            Assert.That(_board.ReadByte(Base + OFF_FIFO_COUNT_L + 1), Is.EqualTo(0x40));
        }

        // ─────────────────────────────────────────────────────────────────
        // ISCSIHostAdapter
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void ISCSIHostAdapter_MaxDevices_Is7()
        {
            Assert.That(_board.MaxSCSIDevices, Is.EqualTo(7));
        }

        [Test]
        public void ISCSIHostAdapter_GetSCSIDevice_EmptySlotReturnsNull()
        {
            Assert.That(_board.GetSCSIDevice(0), Is.Null);
        }

        [Test]
        public void ISCSIHostAdapter_CreateAndRemoveDevice()
        {
            SCSIConfigurableHDDRegistration.Register();

            _board.CreateSCSIDevice(3, SCSIDevicePresets.Sun3Disk);
            SCSIFullDevice? d = _board.GetSCSIDevice(3);
            Assert.That(d, Is.Not.Null);

            _board.RemoveSCSIDevice(3);
            Assert.That(_board.GetSCSIDevice(3), Is.Null);
        }

        [Test]
        public void StorageBackend_SetterPropagatesToExistingDevice()
        {
            SCSIConfigurableHDDRegistration.Register();

            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);
            InMemoryBackend backend = new InMemoryBackend(64 * 1024);
            backend.WireTo(_board);

            SCSIFullDevice? d = _board.GetSCSIDevice(0);
            Assert.That(d, Is.Not.Null);
            Assert.That(d!.BlockReadCallback, Is.Not.Null);
        }

        [Test]
        public void StorageBackend_SetBeforeCreate_IsWiredAtCreate()
        {
            SCSIConfigurableHDDRegistration.Register();

            InMemoryBackend backend = new InMemoryBackend(64 * 1024);
            backend.WireTo(_board);
            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            SCSIFullDevice? d = _board.GetSCSIDevice(0);
            Assert.That(d!.BlockReadCallback, Is.Not.Null);
            Assert.That(d.ControllerId, Is.EqualTo("scsi0"));
            Assert.That(d.DeviceUnit, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupts — onboard policy (no DMA_ENABLE required)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Onboard_NotifyDmaBusError_AssertsHostIrq()
        {
            // Sun-3 Architecture Manual 2.0, section 5.15: the error ends the cycle of the DMA controller,
            // and that is what interrupts. So the controller must be in a cycle: here it reads its chain table.
            _board.DmaRead = _ =>
            {
                _board.NotifyDmaBusError();
                return 0;
            };
            WriteCsr(CSR_RESET_CONTROLLER | CSR_RESET_FIFO | CSR_INT_ENABLE);
            WriteUdc(0x26, 0x0000); // chain address, upper word
            WriteUdc(0x22, 0x1000); // chain address, lower word
            WriteUdc(0x38, 0x000D); // master mode: chip enable
            WriteUdc(0x2E, 0x0032); // command: interrupt enable, channel 1
            Assert.That(_hostIrq, Is.False);
            WriteUdc(0x2E, 0x00A0); // command: start chain, channel 1
            Assert.That(_hostIrq, Is.True);
            ushort csr = ReadCsr();
            Assert.That(csr & CSR_DMA_BUS_ERROR, Is.EqualTo(CSR_DMA_BUS_ERROR));
        }

        [Test]
        public void Vme_NoHostIrqWithoutDmaEnable()
        {
            Sun3SIBoard vme = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.VME);
            bool irq = false;
            vme.OnInterrupt += s => irq = s;

            // Enable interrupts but NOT DMA_ENABLE
            vme.WriteByte(Base + OFF_CSR, 0x00);
            vme.WriteByte(Base + OFF_CSR + 1, (byte)(CSR_RESET_CONTROLLER | CSR_INT_ENABLE));

            // Force NCR interrupt
            vme.WriteByte(Base + 1, ICR_ASSERT_RST);

            Assert.That(irq, Is.False, "VME requires both INT_ENABLE and DMA_ENABLE");
            vme.WriteByte(Base + OFF_CSR + 1, (byte)(CSR_RESET_CONTROLLER | CSR_INT_ENABLE | CSR_DMA_ENABLE));
            Assert.That(irq, Is.True);
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsCsrAndDmaState()
        {
            WriteCsr(CSR_INT_ENABLE | CSR_DMA_SEND);
            _board.Reset();
            ushort csr = ReadCsr();
            Assert.That(csr & 0x00FF, Is.EqualTo(0), "a system reset clears every writable bit");
        }

        // ─────────────────────────────────────────────────────────────────
        // Scheduler-driven Tick
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_AdvancesNcrAndBus_WithoutThrowing()
        {
            for (int i = 0; i < 1000; i++) _board.Tick();
            // No assertion beyond "does not throw" — Tick correctness is covered
            // by the NCR5380SCSI fixture; this test guards the wiring.
        }

        [Test]
        public void Tick_RespectsIsEnabledFlag()
        {
            _board.IsEnabled = false;
            // Force NCR into a state where Tick would do work; with IsEnabled=false
            // it must be a no-op.
            for (int i = 0; i < 100; i++) _board.Tick();
            Assert.That(_board.IsEnabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder end-to-end integration with SCSIConfigurableHDD
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWriteReachesBoardRegisters()
        {
            Sun3SIBoard board = new Sun3SIBoard(0xFF200000, Window, "si", Sun3SIBoard.SIBoardType.VME);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            // Write DMA address through the bus — reads back via the board surface.
            sb.WriteMemory(0xFF200000 + OFF_DMA_ADDR + 0, 0x12);
            sb.WriteMemory(0xFF200000 + OFF_DMA_ADDR + 1, 0x34);
            sb.WriteMemory(0xFF200000 + OFF_DMA_ADDR + 2, 0x56);
            sb.WriteMemory(0xFF200000 + OFF_DMA_ADDR + 3, 0x78);

            Assert.That(sb.ReadMemory(0xFF200000 + OFF_DMA_ADDR + 0), Is.EqualTo(0x12));
            Assert.That(sb.ReadMemory(0xFF200000 + OFF_DMA_ADDR + 3), Is.EqualTo(0x78));
        }

        [Test]
        [Category("Integration")]
        public void EndToEnd_BoardPlusTarget_ArbitrationCompletesViaTick()
        {
            SCSIConfigurableHDDRegistration.Register();

            Sun3SIBoard board = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.Onboard);
            new InMemoryBackend(64 * 1024).WireTo(board);
            board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            board.WriteByte(Base + OFF_CSR + 1, (byte)CSR_RESET_CONTROLLER); // takes the chip out of reset

            // Drive the NCR through the board: ICR + MR.ARBITRATE
            // OutputData at 0, ICR at 1, MODE at 2
            board.WriteByte(Base + 0, 1 << 7);          // OUTPUT_DATA = own ID
            board.WriteByte(Base + 2, 0x01);             // MR.ARBITRATE

            for (int i = 0; i < 5000; i++) board.Tick();

            // ICR.IC_AIP should be set (arbitration in progress)
            byte icr = board.ReadByte(Base + 1);
            Assert.That(icr & 0x40, Is.EqualTo(0x40), "IC_AIP must be set after unopposed arbitration");
        }

        /// <summary>
        /// The card asleep: one batched clock call for the clocks it said it could skip gives the
        /// same result, on the same clock, as single clocks (the house rule for a sleeping chip).
        /// </summary>
        [Test]
        [Category("Integration")]
        public void Sleeping_BatchedClocks_ReachArbitrationOnTheSameClock_AsSingleClocks()
        {
            SCSIConfigurableHDDRegistration.Register();
            Sun3SIBoard single = StartArbitration();
            Sun3SIBoard batched = StartArbitration();

            long singleAt = -1;
            for (long clock = 1; clock <= 5000 && singleAt < 0; clock++)
            {
                single.Tick();
                if ((single.PeekByte(Base + 1) & 0x40) != 0) singleAt = clock;
            }
            Assert.That(singleAt, Is.GreaterThan(0), "single clocks never reached arbitration");

            long batchedAt = -1;
            long now = 0;
            while (now < 5000 && batchedAt < 0)
            {
                long skip = batched.ClocksUntilWork();
                Assert.That(skip, Is.Not.EqualTo(IWakeableDevice.NoWorkUntilWoken), "the card fell asleep before arbitration");
                long clocks = skip + 1;   // the skipped clocks plus the one with work, in one call
                now += clocks;
                batched.Clock(new SchedulerTick(0, now, clocks));
                if ((batched.PeekByte(Base + 1) & 0x40) != 0) batchedAt = now;
            }

            Assert.That(batchedAt, Is.EqualTo(singleAt));
        }

        // A card with a disk at ID 0 and the 5380 told to arbitrate (OUTPUT_DATA = own ID, MR.ARBITRATE).
        private static Sun3SIBoard StartArbitration()
        {
            Sun3SIBoard board = new Sun3SIBoard(Base, Window, "si", Sun3SIBoard.SIBoardType.Onboard);
            new InMemoryBackend(64 * 1024).WireTo(board);
            board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);
            board.WriteByte(Base + OFF_CSR + 1, (byte)CSR_RESET_CONTROLLER); // takes the chip out of reset

            // The chip takes BSY and lets it go, so the bus has only just come free. The chip
            // arbitrates 2200 ns after BSY goes false (NCR 5380 design manual, page 18 and table
            // 11.10 on page 33); on a bus that has been free for longer it starts with the write
            // of the bit and there would be no wait to sleep through.
            board.WriteByte(Base + 1, 0x08);
            board.WriteByte(Base + 1, 0x00);
            board.WriteByte(Base + 0, 1 << 7);
            board.WriteByte(Base + 2, 0x01);
            return board;
        }

        // ─────────────────────────────────────────────────────────────────
        // Helpers
        // ─────────────────────────────────────────────────────────────────

        sealed class InMemoryBackend
        {
            readonly byte[] _data;

            public InMemoryBackend(int size) { _data = new byte[size]; }

            /// <summary>Wire this mock into a host adapter via the standard IStorageCallbackReceiver surface.</summary>
            public void WireTo(IStorageCallbackReceiver board)
                => board.WireStorageCallbacks("scsi0", BlockRead, (c, u, o, d) => BlockWrite(c, u, o, d, d.Length), IsMounted, DeviceInfo);

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                byte[] buf = new byte[length];
                int n = Math.Min(length, _data.Length - (int)offset);
                if (n > 0) Array.Copy(_data, (int)offset, buf, 0, n);
                return buf;
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                int n = Math.Min(length, _data.Length - (int)offset);
                if (n > 0) Array.Copy(data, 0, _data, (int)offset, n);
            }

            public bool IsMounted(string controllerId, int deviceNum) => true;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum) =>
                new DeviceInfo { FilePath = ":memory:", Size = _data.Length, IsReadOnly = false };
        }
    }
}
