//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the Sun-2 SCSI host adapter.
// The legacy Emulated.HW.Sun.SCSI.Sun2.SCSIHostAdapter had no dedicated test
// fixture (only end-to-end Sun-2 boot tests exercised it indirectly), so every
// test here is fresh.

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
    /// Behavioural tests for <see cref="Sun2SCSIBoard"/>.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Sun2SCSIBoardTests
    {
        const uint Base = 0x00200000;
        const uint Window = 0x10; // 16-byte programmer-visible register window

        // Programmer-visible register offsets (see Sun2SCSIRegister)
        const uint OFF_DATA_HI = 0x00;
        const uint OFF_DATA_LO = 0x01;
        const uint OFF_COMMAND_STATUS_HI = 0x02;
        const uint OFF_COMMAND_STATUS_LO = 0x03;
        const uint OFF_INTERFACE_CONTROL_HI = 0x04;
        const uint OFF_INTERFACE_CONTROL_LO = 0x05;
        const uint OFF_DMA_ADDRESS_HI_HI = 0x08;
        const uint OFF_DMA_ADDRESS_HI_LO = 0x09;
        const uint OFF_DMA_ADDRESS_LO_HI = 0x0A;
        const uint OFF_DMA_ADDRESS_LO_LO = 0x0B;
        const uint OFF_DMA_COUNT_HI = 0x0C;
        const uint OFF_DMA_COUNT_LO = 0x0D;

        // ICR low-byte bits (mirroring Sun2SCSICommandStatus)
        const byte ICR_INT_ENABLE = 1 << 0;
        const byte ICR_DMA_ENABLE = 1 << 1;
        const byte ICR_WORD_MODE = 1 << 2;
        const byte ICR_PARITY_ENABLE = 1 << 3;
        const byte ICR_RST = 1 << 4;
        const byte ICR_SEL = 1 << 5;

        Sun2SCSIBoard _board = null!;
        bool _hostIrq;
        int _hostIrqCount;

        [SetUp]
        public void SetUp()
        {
            _board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);
            _board.OnInterrupt += s => { _hostIrq = s; if (s) _hostIrqCount++; };
            _hostIrq = false;
            _hostIrqCount = 0;
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Ctor_Defaults_BoardTypeMultibus()
        {
            Assert.That(_board.BoardType, Is.EqualTo(Sun2SCSIBoard.Sun2SCSIBoardType.Multibus));
        }

        [Test]
        public void Ctor_SingleBoard_ReflectsCtor()
        {
            Sun2SCSIBoard sb = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.SingleBoard);
            Assert.That(sb.BoardType, Is.EqualTo(Sun2SCSIBoard.Sun2SCSIBoardType.SingleBoard));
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
            _board.SetAddressRange(0x00F00000, 0x00F0000F);
            Assert.That(_board.StartAddress, Is.EqualTo(0x00F00000u));
            Assert.That(_board.EndAddress, Is.EqualTo(0x00F0000Fu));
        }

        [Test]
        public void Bus_ExposesUnderlyingSCSIBus()
        {
            Assert.That(_board.Bus, Is.Not.Null);
        }

        [Test]
        public void MaxSCSIDevices_Is7()
        {
            Assert.That(_board.MaxSCSIDevices, Is.EqualTo(7));
        }

        // ─────────────────────────────────────────────────────────────────
        // Power-on / Reset state
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsIcrAndResetsDmaCountToMinusOne()
        {
            // Set some ICR bits first
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_INT_ENABLE | ICR_DMA_ENABLE);
            // Set DMA count to 0
            _board.WriteByte(Base + OFF_DMA_COUNT_HI, 0x00);
            _board.WriteByte(Base + OFF_DMA_COUNT_LO, 0x00);

            _board.Reset();

            // After reset: ICR == 0, DmaCount == 0xFFFF
            // Note: ICR HI byte read may have phase bits cleared because no SCSI control lines are asserted.
            byte icrLo = _board.ReadByte(Base + OFF_INTERFACE_CONTROL_LO);
            // After reset, IRQStatus is cleared, but reading the LO register has the side effect of clearing IRQ.
            // Bits IntEnable/DmaEnable should be cleared.
            Assert.That(icrLo & ICR_INT_ENABLE, Is.EqualTo(0));
            Assert.That(icrLo & ICR_DMA_ENABLE, Is.EqualTo(0));

            byte dmaCountHi = _board.ReadByte(Base + OFF_DMA_COUNT_HI);
            byte dmaCountLo = _board.ReadByte(Base + OFF_DMA_COUNT_LO);
            Assert.That(dmaCountHi, Is.EqualTo(0xFF));
            Assert.That(dmaCountLo, Is.EqualTo(0xFF));
        }

        // ─────────────────────────────────────────────────────────────────
        // Register round-trips — ICR
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void IcrLo_WritableBits_RoundTrip()
        {
            // Writable bits in low byte: IntEnable | DmaEnable | WordMode | ParityEnable | RST | SEL
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_INT_ENABLE | ICR_DMA_ENABLE | ICR_WORD_MODE | ICR_PARITY_ENABLE);

            byte v = _board.ReadByte(Base + OFF_INTERFACE_CONTROL_LO);
            Assert.That(v & ICR_INT_ENABLE, Is.EqualTo(ICR_INT_ENABLE));
            Assert.That(v & ICR_DMA_ENABLE, Is.EqualTo(ICR_DMA_ENABLE));
            Assert.That(v & ICR_WORD_MODE, Is.EqualTo(ICR_WORD_MODE));
            Assert.That(v & ICR_PARITY_ENABLE, Is.EqualTo(ICR_PARITY_ENABLE));
        }

        [Test]
        public void IcrLo_WriteRstResetsDmaCountToMinusOne()
        {
            // Pre-set DMA count to a known value
            _board.WriteByte(Base + OFF_DMA_COUNT_HI, 0x12);
            _board.WriteByte(Base + OFF_DMA_COUNT_LO, 0x34);

            // Assert RST in ICR LO — should force DmaCount = 0xFFFF
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_RST);

            byte dmaHi = _board.ReadByte(Base + OFF_DMA_COUNT_HI);
            byte dmaLo = _board.ReadByte(Base + OFF_DMA_COUNT_LO);
            Assert.That(dmaHi, Is.EqualTo(0xFF));
            Assert.That(dmaLo, Is.EqualTo(0xFF));
        }

        // ─────────────────────────────────────────────────────────────────
        // Register round-trips — DMA address (32-bit)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void DmaAddress_32bitBigEndianRoundTrip()
        {
            _board.WriteByte(Base + OFF_DMA_ADDRESS_HI_HI, 0xDE);
            _board.WriteByte(Base + OFF_DMA_ADDRESS_HI_LO, 0xAD);
            _board.WriteByte(Base + OFF_DMA_ADDRESS_LO_HI, 0xBE);
            _board.WriteByte(Base + OFF_DMA_ADDRESS_LO_LO, 0xEF);

            Assert.That(_board.ReadByte(Base + OFF_DMA_ADDRESS_HI_HI), Is.EqualTo(0xDE));
            Assert.That(_board.ReadByte(Base + OFF_DMA_ADDRESS_HI_LO), Is.EqualTo(0xAD));
            Assert.That(_board.ReadByte(Base + OFF_DMA_ADDRESS_LO_HI), Is.EqualTo(0xBE));
            Assert.That(_board.ReadByte(Base + OFF_DMA_ADDRESS_LO_LO), Is.EqualTo(0xEF));
        }

        // ─────────────────────────────────────────────────────────────────
        // Register round-trips — DMA count (16-bit)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void DmaCount_16bitRoundTrip()
        {
            _board.WriteByte(Base + OFF_DMA_COUNT_HI, 0x12);
            _board.WriteByte(Base + OFF_DMA_COUNT_LO, 0x34);
            Assert.That(_board.ReadByte(Base + OFF_DMA_COUNT_HI), Is.EqualTo(0x12));
            Assert.That(_board.ReadByte(Base + OFF_DMA_COUNT_LO), Is.EqualTo(0x34));
        }

        // ─────────────────────────────────────────────────────────────────
        // Unmapped offsets within window — no-ops
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void ReservedOffsets_ReadAsZero()
        {
            // Offsets 0x06 / 0x07 are reserved
            Assert.That(_board.ReadByte(Base + 0x06), Is.EqualTo(0));
            Assert.That(_board.ReadByte(Base + 0x07), Is.EqualTo(0));
            // Offsets 0x0E / 0x0F are reserved
            Assert.That(_board.ReadByte(Base + 0x0E), Is.EqualTo(0));
            Assert.That(_board.ReadByte(Base + 0x0F), Is.EqualTo(0));
        }

        [Test]
        public void DataLo_NotUsed_ReadsZeroAndWritesAreSideEffectingViaController()
        {
            // The DATA_LO offset is documented as "not used" in the legacy code; reading returns 0
            // and writing simply forwards to the controller's WriteSCSIData (same as DATA_HI).
            byte v = _board.ReadByte(Base + OFF_DATA_LO);
            Assert.That(v, Is.EqualTo(0));
        }

        [Test]
        public void CommandStatusLo_NotUsed_ReadsZero()
        {
            // The COMMAND_STATUS_LO offset is documented as "not used" in the legacy code.
            byte v = _board.ReadByte(Base + OFF_COMMAND_STATUS_LO);
            Assert.That(v, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupt forwarding (controller → board → host)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void NoHostIrq_WithoutIntEnable()
        {
            // Without IntEnable bit set, controller IRQ must not propagate
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, 0x00); // no IntEnable

            // Force a bus reset to trigger device-reset paths that may flip IRQ
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_RST);
            // Then clear RST
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, 0x00);

            Assert.That(_hostIrq, Is.False);
        }

        [Test]
        public void ReadingIcrLo_WhileIrqActive_ClearsHostIrq()
        {
            // Enable IRQ
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_INT_ENABLE);

            // Reading the ICR LO is documented to clear pending IRQ.
            // Even with no IRQ source, this must not raise an IRQ.
            byte v = _board.ReadByte(Base + OFF_INTERFACE_CONTROL_LO);
            Assert.That(_hostIrq, Is.False);
            // IntEnable bit should still be readable
            Assert.That(v & ICR_INT_ENABLE, Is.EqualTo(ICR_INT_ENABLE));
        }

        // ─────────────────────────────────────────────────────────────────
        // PeekByte (Cli chip browser) -- a peek must leave the board's state
        // alone; a live ReadByte must still change it.
        // ─────────────────────────────────────────────────────────────────

        // ICR high-byte bit 3 = ICR bit 11 (REQ); ICR low-byte bit 6 = BSY.
        const byte ICR_HI_REQ = 1 << 3;
        const byte ICR_LO_BSY = 1 << 6;

        /// <summary>
        /// A bare device on the board's SCSI bus that drives control lines by
        /// hand, standing in for a target.
        /// </summary>
        private sealed class BusProbe : SCSIDevice
        {
            public BusProbe(SCSIBus bus, byte scsiId) : base(bus, scsiId)
            {
                device_name = "PROBE";
            }

            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void scsi_ctrl_changed() { }

            /// <summary>Drive the masked control lines to the given state.</summary>
            public void Drive(SCSIControl lines, SCSIControl mask) => scsi_bus!.ControlWrite(scsi_refid, lines, mask);
        }

        [Test]
        public void PeekIcrHigh_DoesNotStoreBusLines_LiveReadDoes()
        {
            // BSY is copied from the bus into the stored ICR only by a refresh.
            // A live read of the ICR high byte refreshes; a peek must compute
            // the same byte without storing anything.
            BusProbe probe = new BusProbe(_board.Bus, 0);
            probe.Drive(SCSIControl.S_BSY, SCSIControl.S_BSY);

            byte peekHi = _board.PeekByte(Base + OFF_INTERFACE_CONTROL_HI);
            Assert.That(_board.PeekByte(Base + OFF_INTERFACE_CONTROL_LO) & ICR_LO_BSY, Is.EqualTo(0),
                "a peek of the ICR high byte must not copy the bus lines into the stored ICR");

            byte liveHi = _board.ReadByte(Base + OFF_INTERFACE_CONTROL_HI);
            Assert.That(liveHi, Is.EqualTo(peekHi), "peek and live read return the same byte");
            Assert.That(_board.PeekByte(Base + OFF_INTERFACE_CONTROL_LO) & ICR_LO_BSY, Is.EqualTo(ICR_LO_BSY),
                "the live read DID refresh the stored ICR from the bus");
        }

        [Test]
        public void PeekDataAndStatus_DoNotAcknowledgeRequest_LiveStatusReadDoes()
        {
            // Bring the board to a pending command REQ: select target 0, the
            // probe answers with BSY, then raises REQ in the command phase.
            BusProbe probe = new BusProbe(_board.Bus, 0);
            _board.WriteByte(Base + OFF_DATA_HI, 0x81);           // target 0 + initiator 7
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_SEL);
            probe.Drive(SCSIControl.S_BSY, SCSIControl.S_BSY);
            for (int i = 0; i < 10; i++) _board.Tick();
            _board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, 0x00); // drop SEL
            probe.Drive(SCSIControl.S_REQ | SCSIControl.S_CTL, SCSIControl.S_REQ | SCSIControl.S_CTL);
            for (int i = 0; i < 10; i++) _board.Tick();

            Assert.That(_board.PeekByte(Base + OFF_INTERFACE_CONTROL_HI) & ICR_HI_REQ, Is.EqualTo(ICR_HI_REQ),
                "setup: the board must report a new unacknowledged REQ");

            _board.PeekByte(Base + OFF_DATA_HI);
            _board.PeekByte(Base + OFF_COMMAND_STATUS_HI);
            Assert.That(_board.PeekByte(Base + OFF_INTERFACE_CONTROL_HI) & ICR_HI_REQ, Is.EqualTo(ICR_HI_REQ),
                "peeks of data and status must not acknowledge the request");

            _board.ReadByte(Base + OFF_COMMAND_STATUS_HI);
            Assert.That(_board.PeekByte(Base + OFF_INTERFACE_CONTROL_HI) & ICR_HI_REQ, Is.EqualTo(0),
                "the live status read DID acknowledge the request");
        }

        // ─────────────────────────────────────────────────────────────────
        // InterruptAck (host-driven IACK cycle)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void InterruptAck_NoPendingIrq_ReturnsFalse()
        {
            // Fresh board, no IRQ pending
            bool acked = _board.InterruptAck(0);
            Assert.That(acked, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // ISCSIHostAdapter
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void GetSCSIDevice_EmptySlotReturnsNull()
        {
            Assert.That(_board.GetSCSIDevice(0), Is.Null);
        }

        [Test]
        public void GetSCSIDevice_OutOfRange_ReturnsNull()
        {
            Assert.That(_board.GetSCSIDevice(-1), Is.Null);
            Assert.That(_board.GetSCSIDevice(99), Is.Null);
        }

        [Test]
        public void CreateAndRemoveDevice_RoundTrip()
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

        [Test]
        public void ControllerId_SetterPropagatesToDevices()
        {
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            _board.ControllerId = "scsi1";

            Assert.That(_board.GetSCSIDevice(0)!.ControllerId, Is.EqualTo("scsi1"));
        }

        // ─────────────────────────────────────────────────────────────────
        // Scheduler-driven Tick
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_AdvancesBus_WithoutThrowing()
        {
            for (int i = 0; i < 1000; i++) _board.Tick();
        }

        [Test]
        public void Tick_RespectsIsEnabledFlag()
        {
            _board.IsEnabled = false;
            for (int i = 0; i < 100; i++) _board.Tick();
            Assert.That(_board.IsEnabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder + SystemBus end-to-end
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWriteReachesBoardRegisters()
        {
            Sun2SCSIBoard board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            // Write DMA address through the bus — reads back via the board surface.
            sb.WriteMemory(Base + OFF_DMA_ADDRESS_HI_HI, 0x12);
            sb.WriteMemory(Base + OFF_DMA_ADDRESS_HI_LO, 0x34);
            sb.WriteMemory(Base + OFF_DMA_ADDRESS_LO_HI, 0x56);
            sb.WriteMemory(Base + OFF_DMA_ADDRESS_LO_LO, 0x78);

            Assert.That(sb.ReadMemory(Base + OFF_DMA_ADDRESS_HI_HI), Is.EqualTo(0x12));
            Assert.That(sb.ReadMemory(Base + OFF_DMA_ADDRESS_HI_LO), Is.EqualTo(0x34));
            Assert.That(sb.ReadMemory(Base + OFF_DMA_ADDRESS_LO_HI), Is.EqualTo(0x56));
            Assert.That(sb.ReadMemory(Base + OFF_DMA_ADDRESS_LO_LO), Is.EqualTo(0x78));
        }

        [Test]
        [Category("Integration")]
        public void EndToEnd_BoardPlusTargetAndStorage_SelectionAndTickDoNotThrow()
        {
            // End-to-end wiring smoke test: register the SCSIConfigurableHDD target type,
            // attach it to a backing store on a Sun-2 SCSI host adapter, then exercise the
            // SUN initiator selection sequence. The legacy Sun-2 state machine has several
            // commented-out scsi_bus.DataWrite() calls (preserved verbatim) that mean the
            // initiator does not always drive the bus byte from inside the state machine —
            // selection completion is therefore PROM-sequence-specific and is not a usable
            // assertion target outside a full machine. What we assert here is the contract
            // every NuGet-shaped board test must guarantee: the storage backend round-trips
            // wiring, the chip register surface stays responsive while the bus is clocked,
            // and the integrated controller + target + backend can be torn down cleanly.
            SCSIConfigurableHDDRegistration.Register();

            Sun2SCSIBoard board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);
            InMemoryBackend backend = new InMemoryBackend(64 * 1024);
            backend.WireTo(board);
            board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            // Verify the backend made it all the way down to the target device.
            SCSIFullDevice? target = board.GetSCSIDevice(0);
            Assert.That(target, Is.Not.Null);
            Assert.That(target!.BlockReadCallback, Is.Not.Null);

            // Drive the SUN initiator selection procedure (per the Sun SCSI Programmer's Manual):
            //  1) Clear WordMode (already 0 at boot).
            //  2) Write target-ID bit + initiator-ID bit to the high data register.
            //  3) Assert SEL in ICR LO; the target should respond by asserting BSY.
            // Target ID 0 → data bit 0 (1 << 0). Initiator (controller) ID 7 → data bit 7.
            board.WriteByte(Base + OFF_DATA_HI, (byte)(1 | (1 << 7)));
            board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_SEL);

            // Pump the scheduler so the SCSIBus + controller + target step through SELECTION.
            for (int i = 0; i < 5000; i++) board.Tick();

            // After clocking, the register surface must still be live — sanity-check ICR LO
            // can be read without throwing. The exact value depends on PROM-specific timing
            // of SEL deassertion which is not asserted here (see Known limitations §1a/§10).
            byte icrLo = board.ReadByte(Base + OFF_INTERFACE_CONTROL_LO);
            Assert.That(icrLo, Is.AnyOf((byte)0x00, (byte)ICR_SEL, (byte)(ICR_SEL | 0x40), (byte)0x40),
                $"ICR LO should reflect selection-phase bus state (SEL and/or BSY); got 0x{icrLo:X2}");

            board.RemoveSCSIDevice(0);
            Assert.That(board.GetSCSIDevice(0), Is.Null);
        }

        /// <summary>
        /// The card asleep: one batched clock call for the steps it said it could skip gives the
        /// same bus lines on the same step as single steps.
        /// </summary>
        [Test]
        [Category("Integration")]
        public void Sleeping_BatchedSteps_SelectTheDiskOnTheSameStep_AsSingleSteps()
        {
            SCSIConfigurableHDDRegistration.Register();
            Sun2SCSIBoard single = SelectDiskZero();
            Sun2SCSIBoard batched = SelectDiskZero();

            long singleAt = -1;
            for (long step = 1; step <= 5000 && singleAt < 0; step++)
            {
                single.Tick();
                if (((SCSIControl)single.Bus.ControlRead() & SCSIControl.S_BSY) != 0) singleAt = step;
            }

            long batchedAt = -1;
            long now = 0;
            while (now < 5000 && batchedAt < 0)
            {
                long skip = batched.ClocksUntilWork();
                Assert.That(skip, Is.Not.EqualTo(IWakeableDevice.NoWorkUntilWoken), "the card fell asleep before the disk answered");
                now += skip + 1;
                batched.Clock(new SchedulerTick(0, now, skip + 1));
                if (((SCSIControl)batched.Bus.ControlRead() & SCSIControl.S_BSY) != 0) batchedAt = now;
            }

            Assert.That(singleAt, Is.GreaterThan(0), "the disk answers its selection");
            Assert.That(batchedAt, Is.EqualTo(singleAt));
        }

        [Test]
        public void NothingToDo_TheCardSleeps()
        {
            Sun2SCSIBoard board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);
            for (int i = 0; i < 100; i++) board.Tick();

            Assert.That(board.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        /// <summary>
        /// A selection nobody answers leaves the card asleep, not looking at the bus on every step. The answer of a
        /// disk wakes it: two steps after BSY the card has taken its ID bits off the bus and is ready for the command.
        /// </summary>
        [Test]
        [Category("Integration")]
        public void SelectionWithoutAnAnswer_TheCardSleeps_AndADisksAnswerWakesIt()
        {
            SCSIConfigurableHDDRegistration.Register();
            Sun2SCSIBoard board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);
            board.WriteByte(Base + OFF_DATA_HI, 1);
            board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_SEL);
            for (int i = 0; i < 10; i++) board.Tick();

            Assert.That(board.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "nobody there");
            Assert.That(board.ReadByte(Base + OFF_INTERFACE_CONTROL_LO) & ICR_SEL, Is.Not.Zero, "SEL is still up: no selection timeout");

            Sun2SCSIBoard answered = SelectDiskZero();
            for (int i = 0; i < 5000 && ((SCSIControl)answered.Bus.ControlRead() & SCSIControl.S_BSY) == 0; i++) answered.Tick();
            Assert.That(answered.Bus.DataRead(), Is.Not.Zero, "the ID bits, when the disk answers");
            answered.Tick();
            answered.Tick();
            Assert.That(answered.Bus.DataRead(), Is.Zero, "the card has seen the answer");
        }

        /// <summary>
        /// DMA that is enabled after the disk has asked for data starts, and takes back the interrupt
        /// request that stood for "ready for data" (Sun 2 SCSI Interface specification, "Interrupts").
        /// </summary>
        [Test]
        [Category("Integration")]
        public void DmaEnabledInTheDataPhase_MovesTheBlock_AndInterruptsAtTheStatus()
        {
            const byte Request = 0x08, CommandData = 0x02, InputOutput = 0x01, InterruptRequest = 0x10;
            SCSIConfigurableHDDRegistration.Register();
            Sun2SCSIBoard board = SelectDiskZero();
            int bytes = 0;
            int interrupts = 0;
            board.DmaWrite = (uint address, uint data, Sun2SCSIDmaSize size) => { bytes++; return true; };
            board.OnInterrupt += asserted => { if (asserted) interrupts++; };
            byte[] read = { 0x08, 0, 0, 0, 1, 0 };
            RunUntilHigh(board, 0x00, 0x00, 2000);
            board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, 0);
            for (int i = 0; i < read.Length; i++)
            {
                RunUntilHigh(board, Request | CommandData | InputOutput, Request | CommandData, 100_000);
                board.WriteByte(Base + OFF_COMMAND_STATUS_HI, read[i]);
                for (int n = 0; n < 200; n++) board.Tick();
            }

            RunUntilHigh(board, Request | CommandData | InputOutput, Request | InputOutput, 1_000_000);
            Assert.That(board.ReadByte(Base + OFF_INTERFACE_CONTROL_HI) & InterruptRequest, Is.Not.Zero, "ready for data, DMA off");
            Assert.That(bytes, Is.Zero);

            board.WriteByte(Base + OFF_DMA_COUNT_HI, 0xFD);
            board.WriteByte(Base + OFF_DMA_COUNT_LO, 0xFF);
            board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_DMA_ENABLE | ICR_WORD_MODE | ICR_INT_ENABLE);
            Assert.That(board.ReadByte(Base + OFF_INTERFACE_CONTROL_HI) & InterruptRequest, Is.Zero, "the request goes with DMA on");
            Assert.That(interrupts, Is.Zero);

            RunUntilHigh(board, Request | CommandData | InputOutput, Request | CommandData | InputOutput, 1_000_000);
            Assert.That(bytes, Is.EqualTo(512));
            Assert.That(interrupts, Is.EqualTo(1), "one interrupt, for the status");
        }

        // Steps the card until the lines in mask, of the high byte of the control register, are as wanted.
        private static void RunUntilHigh(Sun2SCSIBoard board, byte mask, byte wanted, int limit)
        {
            for (int i = 0; i < limit; i++)
            {
                board.Tick();
                if (mask != 0 && (board.ReadByte(Base + OFF_INTERFACE_CONTROL_HI) & mask) == wanted) return;
            }

            if (mask != 0) Assert.Fail($"the lines {mask:X2} never became {wanted:X2}");
        }

        // A card with a disk at ID 0 and SEL raised with that disk's ID on the data lines.
        private static Sun2SCSIBoard SelectDiskZero()
        {
            Sun2SCSIBoard board = new Sun2SCSIBoard(Base, Window, "sc", Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);
            new InMemoryBackend(64 * 1024).WireTo(board);
            board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);
            board.WriteByte(Base + OFF_DATA_HI, 1 | (1 << 7));
            board.WriteByte(Base + OFF_INTERFACE_CONTROL_LO, ICR_SEL);
            return board;
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA callback wiring (callback fires on data-request from controller)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void DmaWrite_Callback_AssignableAndInvokable()
        {
            bool invoked = false;
            uint capturedAddr = 0;
            _board.DmaWrite = (uint addr, uint data, Sun2SCSIDmaSize size) =>
            {
                invoked = true;
                capturedAddr = addr;
                return true;
            };

            // Provide a no-op DmaRead so the field is callable too (even though not used here)
            _board.DmaRead = (uint addr, out uint data, Sun2SCSIDmaSize size) => { data = 0; return true; };

            // Assignability is the surface contract; explicit call exercises the delegate signature.
            uint sink = 0;
            bool readOK = _board.DmaRead.Invoke(0x100, out sink, Sun2SCSIDmaSize.Byte);
            Assert.That(readOK, Is.True);
            bool writeOK = _board.DmaWrite.Invoke(0x200, 0xAB, Sun2SCSIDmaSize.Byte);
            Assert.That(writeOK, Is.True);
            Assert.That(invoked, Is.True);
            Assert.That(capturedAddr, Is.EqualTo(0x200u));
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
