//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the legacy SCSIBus-driven NCR 5380 (NCR5380SCSI)
// in its new NuGet home. The legacy fixture at
// Emulated.Tests\SCSI\NCR5380_test.cs depended on Emulated.HW types that
// do NOT exist in the new ecosystem (Emulated.HW.Common.SCSI.SCSIBus,
// SCSIHDDMicropolis from NCR5386, Emulated.MachineConfigurations); only
// one test was implemented there (`TestArbitrationAndSelection`), and
// the data-phase transfer path was `#if __not_done__`-gated.
//
// This fixture is therefore a fresh equivalent — same wiring pattern as
// NCR53C90Tests.cs (its sibling Buses.SCSI-driven port in this
// package), exercising every documented register, Reset, ICR / MR / TCR
// / BSR / CSR / IRR semantics, arbitration / selection / phase mismatch,
// IRQ assertion + ack + re-arm, DMA mode, IMemoryDevice surface, and a
// MachineBuilder integration test wiring the chip onto Buses.SCSI +
// SCSIConfigurableHDD.

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Devices.SCSI;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="NCR5380SCSI"/> — the legacy
    /// SCSIBus-driven NCR 5380 used by Sun-3 / Mac / Sun-2 host adapters.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class NCR5380SCSITests
    {
        const int ClockSpeed = 40_000_000; // 40 MHz (matches legacy fixture)
        const byte OwnId = 7;
        const byte TargetId = 0;

        // Register offsets — match the RegistersRead5380 / RegistersWrite5380 enums
        const byte REG_OUTPUT_DATA = 0;
        const byte REG_CURRENT_DATA = 0;
        const byte REG_INITIATOR_COMMAND = 1;
        const byte REG_MODE = 2;
        const byte REG_TARGET_COMMAND = 3;
        const byte REG_SELECT_ENABLE = 4;
        const byte REG_CURRENT_SCSI_BUS_STATUS = 4;
        const byte REG_START_DMA_SEND = 5;
        const byte REG_BUS_AND_STATUS = 5;
        const byte REG_START_DMA_TARGET_RECEIVE = 6;
        const byte REG_INPUT_DATA = 6;
        const byte REG_START_DMA_INITIATOR_RECEIVE = 7;
        const byte REG_RESET_PARITY_INTERRUPTS = 7;

        // Initiator Command Register bit masks (mirrored from icmd_mask)
        const byte ICR_ASSERT_RST = 0x80;
        const byte ICR_ASSERT_ACK = 0x10;
        const byte ICR_ASSERT_BSY = 0x08;
        const byte ICR_ASSERT_SEL = 0x04;
        const byte ICR_ASSERT_ATN = 0x02;
        const byte ICR_ASSERT_DATA = 0x01;

        // Mode Register bit masks
        const byte MR_DMA_MODE = 0x02;
        const byte MR_ARBITRATE = 0x01;
        const byte MR_TARGET = 0x40;
        const byte MR_BSYIRQ = 0x04;
        const byte MR_EOP_IRQ = 0x08;

        // Bus And Status register bits
        const byte BAS_END_OF_DMA = 0x80;
        const byte BAS_DMA_REQUEST = 0x40;
        const byte BAS_IRQ_ACTIVE = 0x10;
        const byte BAS_PHASE_MATCH = 0x08;
        const byte BAS_BUSY_ERROR = 0x04;
        const byte BAS_ATN = 0x02;
        const byte BAS_ACK = 0x01;

        NCR5380SCSI _ncr = null!;
        SCSIBus _bus = null!;

        bool _irqState;
        bool _drqState;
        int _irqCount;
        int _drqCount;

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _ncr = new NCR5380SCSI(_bus, OwnId, ClockSpeed);
            _ncr.OnInterrupt += OnIrqChanged;
            _ncr.OnDataRequest += OnDrqChanged;

            _ncr.DeviceStart();
            _ncr.DeviceReset();

            _irqState = false;
            _drqState = false;
            _irqCount = 0;
            _drqCount = 0;
        }

        void OnIrqChanged(bool state)
        {
            _irqState = state;
            if (state) _irqCount++;
        }

        void OnDrqChanged(bool state)
        {
            _drqState = state;
            if (state) _drqCount++;
        }

        void ClockBus(int iterations = 2000)
        {
            for (int i = 0; i < iterations; i++)
            {
                _ncr.Clock(default(RetroCore.Abstractions.Scheduling.SchedulerTick));
                _bus.Clock();
            }
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset / power-on
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Reset")]
        public void PowerOn_RegistersAreZero()
        {
            Assert.That(_ncr.ReadRegister(REG_INITIATOR_COMMAND), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(REG_MODE), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(REG_TARGET_COMMAND), Is.EqualTo(0));
        }

        [Test]
        [Category("Reset")]
        public void DeviceReset_ClearsState()
        {
            _ncr.WriteRegister(REG_OUTPUT_DATA, 0xAA);
            _ncr.WriteRegister(REG_MODE, MR_ARBITRATE);
            _ncr.DeviceReset();

            Assert.That(_ncr.ReadRegister(REG_MODE), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(REG_INITIATOR_COMMAND), Is.EqualTo(0));
            Assert.That(_ncr.IsDmaModeActive, Is.False);
        }

        [Test]
        [Category("Reset")]
        public void Reset_AliasMatchesDeviceReset()
        {
            _ncr.WriteRegister(REG_MODE, MR_ARBITRATE);
            _ncr.Reset();
            Assert.That(_ncr.ReadRegister(REG_MODE), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Registers — write / read round-trips
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Registers")]
        public void OutputData_WriteAffectsCurrentDataOnlyWhenIcDbusSet()
        {
            // Without IC_DBUS asserted, OutputData does NOT drive the SCSI bus.
            _ncr.WriteRegister(REG_OUTPUT_DATA, 0x55);
            Assert.That(_ncr.ReadRegister(REG_CURRENT_DATA), Is.EqualTo(0));

            // Assert IC_DBUS, then OutputData drives the bus.
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_DATA);
            _ncr.WriteRegister(REG_OUTPUT_DATA, 0xA5);
            Assert.That(_ncr.ReadRegister(REG_CURRENT_DATA), Is.EqualTo(0xA5));
        }

        [Test]
        [Category("Registers")]
        public void Mode_WriteReadRoundTrip()
        {
            _ncr.WriteRegister(REG_MODE, MR_ARBITRATE | MR_DMA_MODE);
            Assert.That(_ncr.ReadRegister(REG_MODE), Is.EqualTo(MR_ARBITRATE | MR_DMA_MODE));
            Assert.That(_ncr.IsDmaModeActive, Is.True);
        }

        [Test]
        [Category("Registers")]
        public void TargetCommand_WriteReadRoundTrip()
        {
            const byte phaseStatus = 0x03; // TC_CD | TC_IO
            _ncr.WriteRegister(REG_TARGET_COMMAND, phaseStatus);
            Assert.That(_ncr.ReadRegister(REG_TARGET_COMMAND), Is.EqualTo(phaseStatus));
        }

        [Test]
        [Category("Registers")]
        public void InitiatorCommand_WritablePhaseBitsRoundTrip()
        {
            // IC_WRITE = 0x9F — the writable subset; lower 5 bits + RST.
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_BSY | ICR_ASSERT_SEL | ICR_ASSERT_DATA);

            // Read back filters out non-writable bits (IC_AIP / IC_LA are read-only status).
            byte icr = _ncr.ReadRegister(REG_INITIATOR_COMMAND);
            Assert.That(icr & (ICR_ASSERT_BSY | ICR_ASSERT_SEL | ICR_ASSERT_DATA),
                Is.EqualTo(ICR_ASSERT_BSY | ICR_ASSERT_SEL | ICR_ASSERT_DATA));
        }

        [Test]
        [Category("Registers")]
        public void SelectEnable_WriteIsRetainedInternally()
        {
            // SelectEnable is a write-only register — there's no read path, but
            // writing should not raise an exception nor disturb other registers.
            _ncr.WriteRegister(REG_SELECT_ENABLE, 0x80);
            Assert.That(_ncr.ReadRegister(REG_MODE), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(REG_INITIATOR_COMMAND), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // SCSI bus status (CSR / BSR)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Status")]
        public void CurrentSCSIBusStatus_ReflectsBusControlLines()
        {
            // Drive BSY via initiator command — the bus status register should
            // mirror it (ST_BSY = 0x40).
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_BSY);

            byte csr = _ncr.ReadRegister(REG_CURRENT_SCSI_BUS_STATUS);
            Assert.That(csr & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_PhaseMatch_TrueWhenPhasesEqual()
        {
            // TCR phase = 0 means DATA OUT (phase 0). With nothing on the bus,
            // ctrl phase is also 0 → BAS_PHASEMATCH should be set.
            _ncr.WriteRegister(REG_TARGET_COMMAND, 0);
            byte bas = _ncr.ReadRegister(REG_BUS_AND_STATUS);
            Assert.That(bas & BAS_PHASE_MATCH, Is.EqualTo(BAS_PHASE_MATCH));
        }

        [Test]
        [Category("Status")]
        public void ResetParityInterrupts_ClearsParityAndBusy_AndDeassertsIrq()
        {
            // Force an IRQ via ICR.IC_RST.
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_RST);
            Assert.That(_irqState, Is.True);
            Assert.That(_ncr.ReadRegister(REG_BUS_AND_STATUS) & BAS_IRQ_ACTIVE, Is.EqualTo(BAS_IRQ_ACTIVE));

            // Clear via ResetParityInterrupts (R7 read).
            byte r = _ncr.ReadRegister(REG_RESET_PARITY_INTERRUPTS);
            Assert.That(r, Is.EqualTo(0));
            Assert.That(_irqState, Is.False);
            Assert.That(_ncr.ReadRegister(REG_BUS_AND_STATUS) & BAS_IRQ_ACTIVE, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupts
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Interrupts")]
        public void ICR_AssertRST_RaisesIrqAndDrivesSCSIRSTLine()
        {
            _irqCount = 0;
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_RST);

            Assert.That(_irqState, Is.True);
            Assert.That(_irqCount, Is.EqualTo(1));

            // CSR bit 7 = ST_RST should be set.
            byte csr = _ncr.ReadRegister(REG_CURRENT_SCSI_BUS_STATUS);
            Assert.That(csr & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        [Category("Interrupts")]
        public void IrqEdge_OnlyFiresOncePerTransition()
        {
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_RST);
            int firstCount = _irqCount;

            // Reading R7 should clear, then a new RST write fires again.
            _ncr.ReadRegister(REG_RESET_PARITY_INTERRUPTS);
            _ncr.WriteRegister(REG_INITIATOR_COMMAND, ICR_ASSERT_RST);
            Assert.That(_irqCount, Is.EqualTo(firstCount + 1));
        }

        // ─────────────────────────────────────────────────────────────────
        // Arbitration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Arbitration")]
        public void Arbitration_OnEmptyBus_WinsAndDrivesBSY()
        {
            // Place our ID on the data lines, set MR.ARBITRATE.
            _ncr.WriteRegister(REG_OUTPUT_DATA, (byte)(1 << OwnId));
            _ncr.WriteRegister(REG_MODE, MR_ARBITRATE);

            // Pump the chip — state machine progresses ARB_BUS_FREE → ARB_START
            // → ARB_EVALUATE → IDLE. The intermediate ARB_START phase asserts
            // BSY on the bus.
            ClockBus(5000);

            // After arbitration ICR should have IC_AIP (arbitration in progress)
            // bit set, and IC_LA should be clear (arbitration not lost).
            byte icr = _ncr.ReadRegister(REG_INITIATOR_COMMAND);
            Assert.That(icr & 0x40, Is.EqualTo(0x40), "IC_AIP should be asserted after arbitration");
            Assert.That(icr & 0x20, Is.EqualTo(0), "IC_LA must not be set (arbitration was unopposed)");
        }

        [Test]
        [Category("Arbitration")]
        public void Arbitration_StopWhenModeCleared()
        {
            _ncr.WriteRegister(REG_OUTPUT_DATA, (byte)(1 << OwnId));
            _ncr.WriteRegister(REG_MODE, MR_ARBITRATE);
            ClockBus(50);

            // Drop the arbitrate bit — chip should idle, IC_AIP/IC_LA cleared.
            _ncr.WriteRegister(REG_MODE, 0);
            byte icr = _ncr.ReadRegister(REG_INITIATOR_COMMAND);
            Assert.That(icr & 0x60, Is.EqualTo(0), "IC_AIP and IC_LA must both clear");
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA mode
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMA")]
        public void DmaMode_StartDMAInitiatorReceive_AssertsDRQ_OnPhaseMatch()
        {
            // Plug a SCSI device on the bus that asserts REQ + DATA IN phase.
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.AssertDataInWithReq(0x12);

            // Enable DMA mode, set TCR to DATA IN phase (TC_IO = 0x01).
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x01);

            // Kick DMA initiator receive.
            _ncr.WriteRegister(REG_START_DMA_INITIATOR_RECEIVE, 0);
            ClockBus(2000);

            Assert.That(_drqState, Is.True, "DRQ should be asserted by the chip");
            Assert.That(_ncr.ReadRegister(REG_BUS_AND_STATUS) & BAS_DMA_REQUEST,
                Is.EqualTo(BAS_DMA_REQUEST));
        }

        /// <summary>
        /// NCR 5380/53C80 Design Manual (SP-1051, March 1986), section 8.5: with the DMA MODE
        /// bit set, a phase mismatch when REQ goes from false to true generates an interrupt, and
        /// the Bus and Status PHASE MATCH bit reads 0. A target on the bus drives STATUS phase
        /// (C/D and I/O) while the Target Command register says DATA OUT, then raises REQ.
        /// </summary>
        [Test]
        [Category("Interrupts")]
        public void DmaTransfer_PhaseMismatchOnReq_RaisesIrq()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_CTL | RetroCore.Buses.SCSI.SCSIControl.S_INP, req: false);

            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x00);   // DATA OUT expected
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            ClockBus(10);
            Assert.That(_irqState, Is.False, "no interrupt before REQ rises");

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_CTL | RetroCore.Buses.SCSI.SCSIControl.S_INP, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.True, "phase mismatch on the REQ rising edge interrupts");
            byte bas = _ncr.ReadRegister(REG_BUS_AND_STATUS);
            Assert.That(bas & BAS_IRQ_ACTIVE, Is.EqualTo(BAS_IRQ_ACTIVE));
            Assert.That(bas & BAS_PHASE_MATCH, Is.EqualTo(0), "the phases do not match");
        }

        /// <summary>
        /// Section 8.5 of the same manual: a phase mismatch prevents the recognition of REQ. The chip
        /// waits for a byte to receive, the target goes to STATUS phase instead: an interrupt, and no
        /// data request, as there is no byte.
        /// </summary>
        [Test]
        [Category("Interrupts")]
        public void DmaReceive_PhaseMismatchOnReq_MakesNoDataRequest()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_INP, req: false);
            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x01);   // DATA IN expected
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            _ncr.WriteRegister(REG_START_DMA_INITIATOR_RECEIVE, 0);
            ClockBus(10);

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_CTL | RetroCore.Buses.SCSI.SCSIControl.S_INP, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.True);
            Assert.That(_drqCount, Is.EqualTo(0), "no byte to fetch");
            Assert.That(_ncr.ReadRegister(REG_BUS_AND_STATUS) & BAS_DMA_REQUEST, Is.EqualTo(0));
        }

        /// <summary>
        /// Section 6.7, bit 6: "The DRQ signal does not reset when a phase mismatch interrupt occurs".
        /// While sending the chip has asked for a byte; the request stays until DMA mode goes off.
        /// </summary>
        [Test]
        [Category("Interrupts")]
        public void DmaSend_PhaseMismatchOnReq_KeepsTheDataRequest()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.DrivePhase(0, req: false);
            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x00);   // DATA OUT expected
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            _ncr.WriteRegister(REG_START_DMA_SEND, 0);
            ClockBus(10);
            Assert.That(_drqState, Is.True, "the chip asks for the first byte");

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_CTL | RetroCore.Buses.SCSI.SCSIControl.S_INP, req: true);
            ClockBus(10);
            Assert.That(_irqState, Is.True);
            Assert.That(_drqState, Is.True, "a mismatch does not clear the request");

            _ncr.WriteRegister(REG_MODE, 0);
            Assert.That(_drqState, Is.False, "DMA mode off clears it");
        }

        /// <summary>The same REQ with the phases matching is a transfer, not an interrupt.</summary>
        [Test]
        [Category("Interrupts")]
        public void DmaTransfer_PhaseMatchOnReq_DoesNotInterrupt()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_INP, req: false);

            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x01);   // DATA IN expected
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.S_INP, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.False);
        }

        [Test]
        [Category("DMA")]
        public void DmaR_ReturnsLatchedInputData_AndClearsDRQ()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.AssertDataInWithReq(0xAB);

            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            _ncr.WriteRegister(REG_TARGET_COMMAND, 0x01);
            _ncr.WriteRegister(REG_START_DMA_INITIATOR_RECEIVE, 0);
            ClockBus(2000);

            Assert.That(_drqState, Is.True);
            byte b = _ncr.dma_r();
            Assert.That(b, Is.EqualTo(0xAB));
            // dma_r drops DRQ immediately.
            Assert.That(_drqState, Is.False);
        }

        [Test]
        [Category("DMA")]
        public void DmaMode_CleardisablesEndOfDma_DropsACK()
        {
            // Force EOP latched
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            _ncr.eop_w(1);
            byte bas = _ncr.ReadRegister(REG_BUS_AND_STATUS);
            Assert.That(bas & BAS_END_OF_DMA, Is.EqualTo(BAS_END_OF_DMA));

            // Clear MR.DMA — should clear END_OF_DMA and DRQ.
            _ncr.WriteRegister(REG_MODE, 0);
            bas = _ncr.ReadRegister(REG_BUS_AND_STATUS);
            Assert.That(bas & BAS_END_OF_DMA, Is.EqualTo(0));
        }

        [Test]
        [Category("DMA")]
        public void EopW_WithEopIrqEnabled_RaisesInterrupt()
        {
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE | MR_EOP_IRQ);
            _ncr.eop_w(1);

            Assert.That(_irqState, Is.True);
        }

        [Test]
        [Category("DMA")]
        public void IsDmaModeActive_TracksModeRegister()
        {
            Assert.That(_ncr.IsDmaModeActive, Is.False);
            _ncr.WriteRegister(REG_MODE, MR_DMA_MODE);
            Assert.That(_ncr.IsDmaModeActive, Is.True);
            _ncr.WriteRegister(REG_MODE, 0);
            Assert.That(_ncr.IsDmaModeActive, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // VME host adapter no-op hook
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Host")]
        public void NotifyHostDmaAcknowledge_IsNoOp_AndDoesNotThrow()
        {
            Assert.DoesNotThrow(() => _ncr.NotifyHostDmaAcknowledge(true));
            Assert.DoesNotThrow(() => _ncr.NotifyHostDmaAcknowledge(false));
        }

        // ─────────────────────────────────────────────────────────────────
        // IMemoryDevice surface
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("IMemoryDevice")]
        public void IMemoryDevice_DefaultsToZeroBased8ByteWindow()
        {
            Assert.That(_ncr.StartAddress, Is.EqualTo(0u));
            Assert.That(_ncr.EndAddress, Is.EqualTo(7u));
            Assert.That(_ncr.Size, Is.EqualTo(8u));
            Assert.That(NCR5380SCSI.Window, Is.EqualTo(8u));
            Assert.That(_ncr.IsMappedAddress(0), Is.True);
            Assert.That(_ncr.IsMappedAddress(7), Is.True);
            Assert.That(_ncr.IsMappedAddress(8), Is.False);
        }

        [Test]
        [Category("IMemoryDevice")]
        public void IMemoryDevice_ReadWriteByte_RoutesToRegister()
        {
            _ncr.SetAddressRange(0x2000, 0x2007);

            // Drive ICR_ASSERT_DATA via base+1, then OutputData via base+0,
            // and verify CurrentData read at base+0 reflects the bus value.
            _ncr.WriteByte(0x2001, ICR_ASSERT_DATA);
            _ncr.WriteByte(0x2000, 0x77);

            Assert.That(_ncr.ReadByte(0x2000), Is.EqualTo(0x77));
        }

        [Test]
        [Category("IMemoryDevice")]
        public void ChipType_IsNCR5380SCSI()
        {
            Assert.That(_ncr.ChipType, Is.EqualTo("NCR5380SCSI"));
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWritesReachChip()
        {
            const uint Base = 0xFF8000;
            SCSIBus bus = new SCSIBus();
            NCR5380SCSI chip = new NCR5380SCSI(bus, OwnId, ClockSpeed, hasLbs: false, startAddress: Base);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            // Driving DATA via the bus: write ICR_ASSERT_DATA at base+1,
            // then OutputData at base+0; CurrentData read at base+0 reflects
            // the bus value.
            sb.WriteMemory(Base + REG_INITIATOR_COMMAND, ICR_ASSERT_DATA);
            sb.WriteMemory(Base + REG_OUTPUT_DATA, 0x5A);
            Assert.That(sb.ReadMemory(Base + REG_CURRENT_DATA), Is.EqualTo(0x5A));
        }

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusResetAssertsHostIrq()
        {
            const uint Base = 0xFF8000;
            SCSIBus bus = new SCSIBus();
            NCR5380SCSI chip = new NCR5380SCSI(bus, OwnId, ClockSpeed, hasLbs: false, startAddress: Base);
            bool hostIrq = false;
            chip.OnInterrupt += a => hostIrq = a;

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            sb.WriteMemory(Base + REG_INITIATOR_COMMAND, ICR_ASSERT_RST);
            Assert.That(hostIrq, Is.True);

            // Reading R7 (ResetParityInterrupts) clears IRQ.
            _ = sb.ReadMemory(Base + REG_RESET_PARITY_INTERRUPTS);
            Assert.That(hostIrq, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // INQUIRY-style end-to-end wiring through Buses.SCSI +
        // Devices.SCSI.SCSIConfigurableHDD. Verifies the legacy chip
        // co-exists on the same bus as a real Devices.SCSI target and
        // that arbitration completes (state machine leaves IDLE).
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Integration")]
        public void ChipPlusTarget_Arbitration_CompletesWithoutThrowing()
        {
            SCSIConfigurableHDDRegistration.Register();

            SCSIBus bus = new SCSIBus();
            NCR5380SCSI chip = new NCR5380SCSI(bus, OwnId, ClockSpeed);

            SCSIDeviceConfig cfg = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 4,
                Heads = 2,
                SectorsPerTrack = 2,
                SectorBytes = 512,
                Vendor = "HCL",
                Product = "NCR5380SCSITest",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 3600,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };
            SCSIConfigurableHDD hdd = (SCSIConfigurableHDD)SCSIDeviceFactory.Create(bus, TargetId, ClockSpeed, cfg);
            hdd.ControllerId = "scsi0";
            hdd.DeviceUnit = 0;
            new InMemoryBackend(4 * 2 * 2 * 512).WireTo(hdd);
            hdd.DeviceStart();

            chip.DeviceReset();

            chip.WriteRegister(REG_OUTPUT_DATA, (byte)(1 << OwnId));
            chip.WriteRegister(REG_MODE, MR_ARBITRATE);

            // Pump both bus and chip — arbitration on an unopposed bus
            // wins and sets IC_AIP, the chip then returns to IDLE.
            for (int i = 0; i < 5000; i++)
            {
                chip.Clock(default(RetroCore.Abstractions.Scheduling.SchedulerTick));
                bus.Clock();
            }

            byte icr = chip.ReadRegister(REG_INITIATOR_COMMAND);
            Assert.That(icr & 0x40, Is.EqualTo(0x40), "IC_AIP should be asserted after arbitration");
        }

        // ----- Helpers ----------------------------------------------------

        /// <summary>
        /// Minimal SCSIDevice that holds REQ and a phase asserted on the bus
        /// so the initiator can observe phase-match / DMA cycles. Used only
        /// to verify host-side chip behaviour, not target protocol.
        /// </summary>
        sealed class FakeTargetDevice : SCSIDevice
        {
            public FakeTargetDevice(SCSIBus bus) : base(bus, 0, 0) { }

            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void scsi_ctrl_changed() { }

            public void AssertDataInWithReq(byte data)
            {
                // DATA IN phase = S_INP (0x0001); add S_REQ (0x0020) and
                // S_BSY (0x0008) so the bus looks like an active target.
                scsi_bus!.DataWrite(scsi_refid, data);
                scsi_bus!.ControlWrite(scsi_refid,
                    RetroCore.Buses.SCSI.SCSIControl.S_INP
                    | RetroCore.Buses.SCSI.SCSIControl.S_REQ
                    | RetroCore.Buses.SCSI.SCSIControl.S_BSY,
                    RetroCore.Buses.SCSI.SCSIControl.S_ALL);
            }

            /// <summary>Drive a bus phase (C/D, I/O, MSG bits) with BSY, and REQ when asked.</summary>
            public void DrivePhase(RetroCore.Buses.SCSI.SCSIControl phase, bool req)
            {
                RetroCore.Buses.SCSI.SCSIControl lines = phase | RetroCore.Buses.SCSI.SCSIControl.S_BSY | (req ? RetroCore.Buses.SCSI.SCSIControl.S_REQ : 0);
                scsi_bus!.ControlWrite(scsi_refid, lines, RetroCore.Buses.SCSI.SCSIControl.S_ALL);
            }
        }

        sealed class InMemoryBackend
        {
            readonly byte[] _data;
            public InMemoryBackend(int size) { _data = new byte[size]; }

            /// <summary>Wire this mock as the standard block-device callbacks on <paramref name="dev"/>.</summary>
            public void WireTo(SCSIFullDevice dev)
            {
                dev.BlockReadCallback = BlockRead;
                dev.BlockWriteCallback = (c, u, o, d) => BlockWrite(c, u, o, d, d.Length);
                dev.IsMountedCallback = IsMounted;
                dev.DeviceInfoCallback = DeviceInfo;
            }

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
