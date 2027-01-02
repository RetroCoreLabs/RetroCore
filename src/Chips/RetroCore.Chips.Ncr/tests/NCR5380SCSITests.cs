//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for NCR5380SCSI, the NCR 5380 on a SCSI bus:
// every documented register, Reset, ICR / MR / TCR
// / BSR / CSR / IRR semantics, arbitration / selection / phase mismatch,
// IRQ assertion + ack + re-arm, DMA mode, IMemoryDevice surface, and a
// MachineBuilder integration test wiring the chip onto Buses.SCSI +
// SCSIConfigurableHDD.

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Devices.SCSI;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="NCR5380SCSI"/> — the
    /// NCR 5380 on a SCSI bus, used by Sun-3 / Mac / Sun-2 host adapters.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class NCR5380SCSITests
    {
        const int ClockSpeed = 40_000_000; // 40 MHz
        const byte OwnId = 7;
        const byte TargetId = 0;

        // Register offsets — match the RegistersRead5380 / RegistersWrite5380 enums
        const byte RegOutputData = 0;
        const byte RegCurrentData = 0;
        const byte RegInitiatorCommand = 1;
        const byte RegMode = 2;
        const byte RegTargetCommand = 3;
        const byte RegSelectEnable = 4;
        const byte RegCurrentScsiBusStatus = 4;
        const byte RegStartDmaSend = 5;
        const byte RegBusAndStatus = 5;
        const byte RegStartDmaTargetReceive = 6;
        const byte RegInputData = 6;
        const byte RegStartDmaInitiatorReceive = 7;
        const byte RegResetParityInterrupts = 7;

        // Initiator Command Register bit masks (design manual, page 11)
        const byte IcrAssertRst = 0x80;
        const byte IcrAssertAck = 0x10;
        const byte IcrAssertBsy = 0x08;
        const byte IcrAssertSel = 0x04;
        const byte IcrAssertAtn = 0x02;
        const byte IcrAssertData = 0x01;

        // Mode Register bit masks
        const byte MrDmaMode = 0x02;
        const byte MrArbitrate = 0x01;
        const byte MrTarget = 0x40;
        const byte MrBsyirq = 0x04;
        const byte MrEopIrq = 0x08;

        // Bus And Status register bits
        const byte BasEndOfDma = 0x80;
        const byte BasDmaRequest = 0x40;
        const byte BasIrqActive = 0x10;
        const byte BasPhaseMatch = 0x08;
        const byte BasBusyError = 0x04;
        const byte BasAtn = 0x02;
        const byte BasAck = 0x01;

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

        // ─────────────────────────────────────────────────────────────────
        // Reset / power-on
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Reset")]
        public void PowerOn_RegistersAreZero()
        {
            Assert.That(_ncr.ReadRegister(RegInitiatorCommand), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(RegMode), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(RegTargetCommand), Is.EqualTo(0));
        }

        [Test]
        [Category("Reset")]
        public void DeviceReset_ClearsState()
        {
            _ncr.WriteRegister(RegOutputData, 0xAA);
            _ncr.WriteRegister(RegMode, MrArbitrate);
            _ncr.DeviceReset();

            Assert.That(_ncr.ReadRegister(RegMode), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(RegInitiatorCommand), Is.EqualTo(0));
            Assert.That(_ncr.IsDmaModeActive, Is.False);
        }

        [Test]
        [Category("Reset")]
        public void Reset_AliasMatchesDeviceReset()
        {
            _ncr.WriteRegister(RegMode, MrArbitrate);
            _ncr.Reset();
            Assert.That(_ncr.ReadRegister(RegMode), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Registers — write / read round-trips
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Registers")]
        public void OutputData_WriteAffectsCurrentDataOnlyWhenIcDbusSet()
        {
            // Without ASSERT DATA BUS, OutputData does NOT drive the SCSI bus.
            _ncr.WriteRegister(RegOutputData, 0x55);
            Assert.That(_ncr.ReadRegister(RegCurrentData), Is.EqualTo(0));

            // Set ASSERT DATA BUS, then OutputData drives the bus.
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertData);
            _ncr.WriteRegister(RegOutputData, 0xA5);
            Assert.That(_ncr.ReadRegister(RegCurrentData), Is.EqualTo(0xA5));
        }

        [Test]
        [Category("Registers")]
        public void Mode_WriteReadRoundTrip()
        {
            // DMA MODE can be set only while BSY is active (NCR 5380 design manual, page 14).
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy);
            _ncr.WriteRegister(RegMode, MrArbitrate | MrDmaMode);
            Assert.That(_ncr.ReadRegister(RegMode), Is.EqualTo(MrArbitrate | MrDmaMode));
            Assert.That(_ncr.IsDmaModeActive, Is.True);
        }

        [Test]
        [Category("Registers")]
        public void TargetCommand_WriteReadRoundTrip()
        {
            const byte PhaseStatus = 0x03; // ASSERT C/D and ASSERT I/O
            _ncr.WriteRegister(RegTargetCommand, PhaseStatus);
            Assert.That(_ncr.ReadRegister(RegTargetCommand), Is.EqualTo(PhaseStatus));
        }

        [Test]
        [Category("Registers")]
        public void InitiatorCommand_WritablePhaseBitsRoundTrip()
        {
            // The bits a program can write are 0x9F: the lower five and RST.
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy | IcrAssertSel | IcrAssertData);

            // Read back filters out non-writable bits (AIP and LA can only be read).
            byte icr = _ncr.ReadRegister(RegInitiatorCommand);
            Assert.That(icr & (IcrAssertBsy | IcrAssertSel | IcrAssertData),
                Is.EqualTo(IcrAssertBsy | IcrAssertSel | IcrAssertData));
        }

        [Test]
        [Category("Registers")]
        public void SelectEnable_WriteIsRetainedInternally()
        {
            // SelectEnable is a write-only register — there's no read path, but
            // writing should not raise an exception nor disturb other registers.
            _ncr.WriteRegister(RegSelectEnable, 0x80);
            Assert.That(_ncr.ReadRegister(RegMode), Is.EqualTo(0));
            Assert.That(_ncr.ReadRegister(RegInitiatorCommand), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // SCSI bus status (CSR / BSR)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Status")]
        public void CurrentSCSIBusStatus_ReflectsBusControlLines()
        {
            // Drive BSY via initiator command — the bus status register should
            // mirror it (BSY is bit 6).
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy);

            byte csr = _ncr.ReadRegister(RegCurrentScsiBusStatus);
            Assert.That(csr & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_PhaseMatch_TrueWhenPhasesEqual()
        {
            // TCR phase = 0 means DATA OUT (phase 0). With nothing on the bus,
            // ctrl phase is also 0 → BAS_PHASEMATCH should be set.
            _ncr.WriteRegister(RegTargetCommand, 0);
            byte bas = _ncr.ReadRegister(RegBusAndStatus);
            Assert.That(bas & BasPhaseMatch, Is.EqualTo(BasPhaseMatch));
        }

        [Test]
        [Category("Status")]
        public void ResetParityInterrupts_ClearsParityAndBusy_AndDeassertsIrq()
        {
            // Force an IRQ with ASSERT RST of the Initiator Command register.
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertRst);
            Assert.That(_irqState, Is.True);
            Assert.That(_ncr.ReadRegister(RegBusAndStatus) & BasIrqActive, Is.EqualTo(BasIrqActive));

            // Clear via ResetParityInterrupts (R7 read).
            byte r = _ncr.ReadRegister(RegResetParityInterrupts);
            Assert.That(r, Is.EqualTo(0));
            Assert.That(_irqState, Is.False);
            Assert.That(_ncr.ReadRegister(RegBusAndStatus) & BasIrqActive, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupts
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Interrupts")]
        public void ICR_AssertRST_RaisesIrqAndDrivesSCSIRSTLine()
        {
            _irqCount = 0;
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertRst);

            Assert.That(_irqState, Is.True);
            Assert.That(_irqCount, Is.EqualTo(1));

            // Bit 7 of Current SCSI Bus Status, RST, should be set.
            byte csr = _ncr.ReadRegister(RegCurrentScsiBusStatus);
            Assert.That(csr & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        [Category("Interrupts")]
        public void IrqEdge_OnlyFiresOncePerTransition()
        {
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertRst);
            int firstCount = _irqCount;

            // Reading R7 should clear, then a new RST write fires again.
            _ncr.ReadRegister(RegResetParityInterrupts);
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertRst);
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
            _ncr.WriteRegister(RegOutputData, (byte)(1 << OwnId));
            _ncr.WriteRegister(RegMode, MrArbitrate);

            // Clock the chip until it has seen the bus free and has driven BSY and its ID.
            ClockBus(5000);

            // After arbitration the Initiator Command register should have AIP (arbitration in progress)
            // set, and LA (lost arbitration) clear.
            byte icr = _ncr.ReadRegister(RegInitiatorCommand);
            Assert.That(icr & 0x40, Is.EqualTo(0x40), "AIP should be set after arbitration");
            Assert.That(icr & 0x20, Is.EqualTo(0), "LA must not be set (arbitration was unopposed)");
        }

        [Test]
        [Category("Arbitration")]
        public void Arbitration_StopWhenModeCleared()
        {
            _ncr.WriteRegister(RegOutputData, (byte)(1 << OwnId));
            _ncr.WriteRegister(RegMode, MrArbitrate);
            ClockBus(50);

            // Drop the arbitrate bit — the chip lets the bus go, AIP and LA read 0.
            _ncr.WriteRegister(RegMode, 0);
            byte icr = _ncr.ReadRegister(RegInitiatorCommand);
            Assert.That(icr & 0x60, Is.EqualTo(0), "AIP and LA must both clear");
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

            // Enable DMA mode, set TCR to DATA IN phase (ASSERT I/O, 0x01).
            _ncr.WriteRegister(RegMode, MrDmaMode);
            _ncr.WriteRegister(RegTargetCommand, 0x01);

            // Kick DMA initiator receive.
            _ncr.WriteRegister(RegStartDmaInitiatorReceive, 0);
            ClockBus(2000);

            Assert.That(_drqState, Is.True, "DRQ should be asserted by the chip");
            Assert.That(_ncr.ReadRegister(RegBusAndStatus) & BasDmaRequest,
                Is.EqualTo(BasDmaRequest));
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
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Control | RetroCore.Buses.SCSI.SCSIControl.Input, req: false);

            _ncr.WriteRegister(RegTargetCommand, 0x00);   // DATA OUT expected
            _ncr.WriteRegister(RegMode, MrDmaMode);
            ClockBus(10);
            Assert.That(_irqState, Is.False, "no interrupt before REQ rises");

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Control | RetroCore.Buses.SCSI.SCSIControl.Input, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.True, "phase mismatch on the REQ rising edge interrupts");
            byte bas = _ncr.ReadRegister(RegBusAndStatus);
            Assert.That(bas & BasIrqActive, Is.EqualTo(BasIrqActive));
            Assert.That(bas & BasPhaseMatch, Is.EqualTo(0), "the phases do not match");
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
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Input, req: false);
            _ncr.WriteRegister(RegTargetCommand, 0x01);   // DATA IN expected
            _ncr.WriteRegister(RegMode, MrDmaMode);
            _ncr.WriteRegister(RegStartDmaInitiatorReceive, 0);
            ClockBus(10);

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Control | RetroCore.Buses.SCSI.SCSIControl.Input, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.True);
            Assert.That(_drqCount, Is.EqualTo(0), "no byte to fetch");
            Assert.That(_ncr.ReadRegister(RegBusAndStatus) & BasDmaRequest, Is.EqualTo(0));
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
            _ncr.WriteRegister(RegTargetCommand, 0x00);   // DATA OUT expected
            _ncr.WriteRegister(RegMode, MrDmaMode);
            _ncr.WriteRegister(RegStartDmaSend, 0);
            ClockBus(10);
            Assert.That(_drqState, Is.True, "the chip asks for the first byte");

            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Control | RetroCore.Buses.SCSI.SCSIControl.Input, req: true);
            ClockBus(10);
            Assert.That(_irqState, Is.True);
            Assert.That(_drqState, Is.True, "a mismatch does not clear the request");

            _ncr.WriteRegister(RegMode, 0);
            Assert.That(_drqState, Is.False, "DMA mode off clears it");
        }

        /// <summary>
        /// The same REQ with the phases matching is a transfer, not an interrupt.
        /// </summary>
        [Test]
        [Category("Interrupts")]
        public void DmaTransfer_PhaseMatchOnReq_DoesNotInterrupt()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Input, req: false);

            _ncr.WriteRegister(RegTargetCommand, 0x01);   // DATA IN expected
            _ncr.WriteRegister(RegMode, MrDmaMode);
            tgt.DrivePhase(RetroCore.Buses.SCSI.SCSIControl.Input, req: true);
            ClockBus(10);

            Assert.That(_irqState, Is.False);
        }

        [Test]
        [Category("DMA")]
        public void DmaR_ReturnsLatchedInputData_AndClearsDRQ()
        {
            FakeTargetDevice tgt = new FakeTargetDevice(_bus);
            tgt.AssertDataInWithReq(0xAB);

            _ncr.WriteRegister(RegMode, MrDmaMode);
            _ncr.WriteRegister(RegTargetCommand, 0x01);
            _ncr.WriteRegister(RegStartDmaInitiatorReceive, 0);
            ClockBus(2000);

            Assert.That(_drqState, Is.True);
            byte b = _ncr.DmaRead();
            Assert.That(b, Is.EqualTo(0xAB));
            // The DMA read drops DRQ immediately.
            Assert.That(_drqState, Is.False);
        }

        [Test]
        [Category("DMA")]
        public void DmaMode_CleardisablesEndOfDma_DropsACK()
        {
            // EOP is recognised only during a DMA cycle (NCR 5380 design manual, page 20), and
            // DMA MODE can be set only while BSY is active (page 14).
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy);
            _ncr.WriteRegister(RegMode, MrDmaMode);
            _ncr.WriteRegister(RegStartDmaSend, 0);
            _ncr.SetEop(true);
            _ncr.DmaWrite(0x00);
            _ncr.SetEop(false);
            byte bas = _ncr.ReadRegister(RegBusAndStatus);
            Assert.That(bas & BasEndOfDma, Is.EqualTo(BasEndOfDma));

            // Clear MR.DMA — should clear END_OF_DMA and DRQ.
            _ncr.WriteRegister(RegMode, 0);
            bas = _ncr.ReadRegister(RegBusAndStatus);
            Assert.That(bas & BasEndOfDma, Is.EqualTo(0));
        }

        [Test]
        [Category("DMA")]
        public void EopW_WithEopIrqEnabled_RaisesInterrupt()
        {
            // EOP is recognised only during a DMA cycle (NCR 5380 design manual, page 20), and
            // DMA MODE can be set only while BSY is active (page 14).
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy);
            _ncr.WriteRegister(RegMode, MrDmaMode | MrEopIrq);
            _ncr.WriteRegister(RegStartDmaSend, 0);
            _ncr.SetEop(true);
            _ncr.DmaWrite(0x00);
            _ncr.SetEop(false);

            Assert.That(_irqState, Is.True);
        }

        [Test]
        [Category("DMA")]
        public void IsDmaModeActive_TracksModeRegister()
        {
            Assert.That(_ncr.IsDmaModeActive, Is.False);

            // DMA MODE can be set only while BSY is active (NCR 5380 design manual, page 14).
            _ncr.WriteRegister(RegInitiatorCommand, IcrAssertBsy);
            _ncr.WriteRegister(RegMode, MrDmaMode);
            Assert.That(_ncr.IsDmaModeActive, Is.True);
            _ncr.WriteRegister(RegMode, 0);
            Assert.That(_ncr.IsDmaModeActive, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // VME host adapter no-op hook
        // ─────────────────────────────────────────────────────────────────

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

            // Drive IcrAssertData via base+1, then OutputData via base+0,
            // and verify CurrentData read at base+0 reflects the bus value.
            _ncr.WriteByte(0x2001, IcrAssertData);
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
            NCR5380SCSI chip = new NCR5380SCSI(bus, OwnId, ClockSpeed, startAddress: Base);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            // Driving DATA via the bus: write IcrAssertData at base+1,
            // then OutputData at base+0; CurrentData read at base+0 reflects
            // the bus value.
            sb.WriteMemory(Base + RegInitiatorCommand, IcrAssertData);
            sb.WriteMemory(Base + RegOutputData, 0x5A);
            Assert.That(sb.ReadMemory(Base + RegCurrentData), Is.EqualTo(0x5A));
        }

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusResetAssertsHostIrq()
        {
            const uint Base = 0xFF8000;
            SCSIBus bus = new SCSIBus();
            NCR5380SCSI chip = new NCR5380SCSI(bus, OwnId, ClockSpeed, startAddress: Base);
            bool hostIrq = false;
            chip.OnInterrupt += a => hostIrq = a;

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            sb.WriteMemory(Base + RegInitiatorCommand, IcrAssertRst);
            Assert.That(hostIrq, Is.True);

            // Reading R7 (ResetParityInterrupts) clears IRQ.
            _ = sb.ReadMemory(Base + RegResetParityInterrupts);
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

            chip.WriteRegister(RegOutputData, (byte)(1 << OwnId));
            chip.WriteRegister(RegMode, MrArbitrate);

            // Pump both bus and chip — arbitration on an unopposed bus
            // sets AIP.
            for (int i = 0; i < 5000; i++)
            {
                chip.Clock(default(RetroCore.Abstractions.Scheduling.SchedulerTick));
                bus.Clock();
            }

            byte icr = chip.ReadRegister(RegInitiatorCommand);
            Assert.That(icr & 0x40, Is.EqualTo(0x40), "AIP should be set after arbitration");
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
            public override void ControlLinesChanged() { }

            public void AssertDataInWithReq(byte data)
            {
                // DATA IN phase = SCSIControl.Input (0x0001); add SCSIControl.Request (0x0020) and
                // SCSIControl.Busy (0x0008) so the bus looks like an active target.
                Bus!.DataWrite(BusSlot, data);
                Bus!.ControlWrite(BusSlot,
                    RetroCore.Buses.SCSI.SCSIControl.Input
                    | RetroCore.Buses.SCSI.SCSIControl.Request
                    | RetroCore.Buses.SCSI.SCSIControl.Busy,
                    RetroCore.Buses.SCSI.SCSIControl.All);
            }

            /// <summary>
            /// Drive a bus phase (C/D, I/O, MSG bits) with BSY, and REQ when asked.
            /// </summary>
            /// <param name="phase">
            /// The three phase lines.
            /// </param>
            /// <param name="req">
            /// True to drive REQ too.
            /// </param>
            public void DrivePhase(RetroCore.Buses.SCSI.SCSIControl phase, bool req)
            {
                RetroCore.Buses.SCSI.SCSIControl lines = phase | RetroCore.Buses.SCSI.SCSIControl.Busy | (req ? RetroCore.Buses.SCSI.SCSIControl.Request : 0);
                Bus!.ControlWrite(BusSlot, lines, RetroCore.Buses.SCSI.SCSIControl.All);
            }
        }

        sealed class InMemoryBackend
        {
            readonly byte[] _data;
            public InMemoryBackend(int size) { _data = new byte[size]; }

            /// <summary>
            /// Wire this mock as the standard block-device callbacks on <paramref name="dev"/>.
            /// </summary>
            /// <param name="dev">
            /// The drive that is to read and write this medium.
            /// </param>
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
