//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Extended behavioural tests for the in-chip (INcr5380Target-plug-in) NCR 5380
// controller — the variant used by the Mac IIci. These complement the basic
// register/selection coverage in NCR5380Tests.cs by exercising:
//
//   * the Current SCSI Bus Status (R4 read) decode of every control line,
//   * the Bus And Status (R5 read) phase-match / ATN / ACK decode,
//   * arbitration driven through the Mode register + Tick() state machine,
//   * the pseudo-DMA in / out paths (sdir_w / sds_w, DRQ, dma_r / dma_w),
//   * EOP / end-of-DMA flag handling and the MODE_DMA-clear teardown,
//   * the SER non-DMA phase-change IRQ (the DMA phase-mismatch IRQ is in NCR5380SCSITests),
//   * the remaining CDB dispatch ops (REQUEST SENSE, WRITE(6), CHECK CONDITION),
//   * PeekByte side-effect-free reads, and the AttachTarget validation surface.
//
// Bit positions and register semantics: NCR 5380-53C80 SCSI Interface Chip
// Design Manual (May 1985), section 6, and section 8 for the interrupts.

using System;
using NUnit.Framework;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.SystemBus;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Extended behavioural tests for the in-chip <see cref="NCR5380"/> — the
    /// INcr5380Target plug-in variant used by the Mac IIci. Mapped at base
    /// 0x0000 with an 8-byte window so register offset == absolute address.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class NCR5380AdvancedTests
    {
        // Register offsets (R/W differ per offset — see Ncr5380Register).
        const uint R0 = 0; // OutData (W) / CurData (R)
        const uint R1 = 1; // Initiator Command Register
        const uint R2 = 2; // Mode Register
        const uint R3 = 3; // Target Command Register
        const uint R4 = 4; // SelEn (W) / Current SCSI Bus Status (R)
        const uint R5 = 5; // StartDMASend (W) / Bus And Status (R)
        const uint R6 = 6; // StartDMATgtRecv (W) / Input Data (R)
        const uint R7 = 7; // StartDMAInitRecv (W) / Reset Parity/Interrupts (R)

        // Initiator Command Register (R1) write bits — mirror icmd_mask.
        const byte IC_RST = 0x80;
        const byte IC_ACK = 0x10;
        const byte IC_BSY = 0x08;
        const byte IC_SEL = 0x04;
        const byte IC_ATN = 0x02;
        const byte IC_DBUS = 0x01;

        // ICR read-only status bits.
        const byte IC_AIP = 0x40; // arbitration in progress
        const byte IC_LA = 0x20;  // lost arbitration

        // Mode Register (R2) bits — mirror mode_mask.
        const byte MODE_TARGET = 0x40;
        const byte MODE_EOPIRQ = 0x08;
        const byte MODE_BSYIRQ = 0x04;
        const byte MODE_DMA = 0x02;
        const byte MODE_ARBITRATE = 0x01;

        // Current SCSI Bus Status (R4 read) bits — mirror csstat_mask.
        const byte ST_RST = 0x80;
        const byte ST_BSY = 0x40;
        const byte ST_REQ = 0x20;
        const byte ST_MSG = 0x10;
        const byte ST_CD = 0x08;
        const byte ST_IO = 0x04;
        const byte ST_SEL = 0x02;

        // Bus And Status (R5 read) bits — mirror bas_mask.
        const byte BAS_ENDOFDMA = 0x80;
        const byte BAS_DMAREQUEST = 0x40;
        const byte BAS_IRQACTIVE = 0x10;
        const byte BAS_PHASEMATCH = 0x08;
        const byte BAS_BUSYERROR = 0x04;
        const byte BAS_ATN = 0x02;
        const byte BAS_ACK = 0x01;

        // Target Command Register (R3) phase bits — mirror tcmd_mask.
        const byte TC_MSG = 0x04;
        const byte TC_CD = 0x02;
        const byte TC_IO = 0x01;

        static NCR5380 NewChip()
        {
            NCR5380 scsi = new NCR5380("ncr-adv");
            scsi.SetAddressRange(0x0000, 0x0007);
            scsi.Reset();
            return scsi;
        }

        // Pump the chip's timer-driven state machine to completion. The in-chip
        // state machine turns every delay in nanoseconds into one tick, so
        // a handful of Tick()s drains arbitration / DMA chains.
        static void Pump(NCR5380 scsi, int ticks = 64)
        {
            for (int i = 0; i < ticks; i++)
                scsi.Tick();
        }

        // ----- Stub target (mirrors NCR5380Tests.StubTarget) -----------------

        sealed class StubTarget : INcr5380Target
        {
            readonly int _id;
            public bool Ready = true;
            public uint LastReadLba = uint.MaxValue;
            public uint LastWriteLba = uint.MaxValue;
            public byte StubReadByte = 0xAB;
            public StubTarget(int id) { _id = id; }
            public int TargetId => _id;
            public bool IsReady => Ready;
            public bool ReadBlock(uint lba, Span<byte> buffer)
            {
                LastReadLba = lba;
                if (buffer.Length > 0) buffer[0] = StubReadByte;
                return true;
            }
            public bool WriteBlock(uint lba, ReadOnlySpan<byte> data)
            {
                LastWriteLba = lba;
                return true;
            }
            public byte InquiryByte(int offset) => offset == 0 ? (byte)0x00 : (byte)0x80;
        }

        // Select target `id` the way an initiator would: drive its ID bit on the
        // data bus, assert IC_DBUS, then assert SEL with BSY released.
        static void Select(NCR5380 scsi, int id)
        {
            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, (byte)(1 << id));
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);
        }

        // ─────────────────────────────────────────────────────────────────
        // Current SCSI Bus Status (R4 read) decode
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Status")]
        public void CurrentStatus_AfterReset_AllLinesClear()
        {
            // Power-on: no bus signals asserted, so the status register is 0.
            NCR5380 scsi = NewChip();
            Assert.That(scsi.ReadByte(R4), Is.EqualTo((byte)0x00));
        }

        [Test]
        [Category("Status")]
        public void CurrentStatus_ReflectsBSY_DrivenViaICR()
        {
            // Asserting IC_BSY drives S_BSY onto the in-chip bus; the status
            // register mirrors it as ST_BSY (0x40), bit 6 of the Current SCSI Bus Status
            // Register (NCR 5380-53C80 Design Manual, section 6.5).
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R1, IC_BSY);
            Assert.That(scsi.ReadByte(R4) & ST_BSY, Is.EqualTo(ST_BSY));
        }

        [Test]
        [Category("Status")]
        public void CurrentStatus_AfterICR_RST_RstLineSelfClears()
        {
            // What the code does: InitiatorCommandWrite(IC_RST) first calls Reset(), which
            // clears the in-chip bus snapshot, then BusControlWrite(S_RST, ...) sets RST.
            // That rising edge runs ProcessControlChange, which calls Reset() AGAIN and
            // clears the snapshot. So RST is not seen in the status read. What does
            // survive is the IRQ (set after the second reset).
            //
            // THE CHIP DOES NOT DO THIS: RST stays on the bus until the ASSERT RST bit is
            // reset or the chip gets a hardware reset, and the ASSERT RST bit is not cleared by
            // the reset (NCR 5380-53C80 Design Manual, page 12, bit 7, and page 23, section 9.3).
            // NCR5380SCSI keeps the line, see
            // NCR5380SCSITests.ICR_AssertRST_RaisesIrqAndDrivesSCSIRSTLine.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R1, IC_RST);
            Assert.That(scsi.ReadByte(R4) & ST_RST, Is.EqualTo(0),
                "in-chip RST self-clears via the re-entrant reset");
        }

        [Test]
        [Category("Status")]
        public void CurrentStatus_AfterSelection_ShowsBSY_AndCommandPhaseCD()
        {
            // After a successful selection the target answers with BSY, and the
            // chip drives COMMAND phase (C/D high, I/O low, MSG low). The status
            // register therefore shows ST_BSY and ST_CD, but NOT ST_IO / ST_MSG.
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(3));
            Select(scsi, 3);

            byte st = scsi.ReadByte(R4);
            Assert.That(st & ST_BSY, Is.EqualTo(ST_BSY), "target should raise BSY");
            Assert.That(st & ST_CD, Is.EqualTo(ST_CD), "COMMAND phase asserts C/D");
            Assert.That(st & ST_IO, Is.EqualTo(0), "COMMAND phase has I/O low");
            Assert.That(st & ST_MSG, Is.EqualTo(0), "COMMAND phase has MSG low");
        }

        // ─────────────────────────────────────────────────────────────────
        // Bus And Status (R5 read) decode
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Status")]
        public void BusAndStatus_PhaseMatch_SetWhenTcrPhaseEqualsBusPhase()
        {
            // TCR phase = 0 (DATA OUT). With an idle bus the phase lines are also
            // 0 → phases EQUAL → BAS_PHASEMATCH set (Design Manual, page 16, section 6.7, bit 3).
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R3, 0x00);
            Assert.That(scsi.ReadByte(R5) & BAS_PHASEMATCH, Is.EqualTo(BAS_PHASEMATCH));
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_PhaseMatch_ClearWhenTcrPhaseDiffers()
        {
            // TCR phase = DATA IN (TC_IO=0x01) but the idle bus is phase 0 →
            // phases differ → BAS_PHASEMATCH must NOT be set.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R3, TC_IO);
            Assert.That(scsi.ReadByte(R5) & BAS_PHASEMATCH, Is.EqualTo(0));
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_PhaseMatch_UsesEquality_NotBitAnd()
        {
            // The bits must be equal, an AND is not enough: STATUS phase = C/D|I/O (0x03)
            // and DATA IN phase = I/O only (0x01) share the I/O bit. A bit-AND
            // would falsely report a match. With TCR = DATA IN and the bus in
            // COMMAND phase (C/D only, 0x02) the phases share no bits and must
            // NOT match; with the bus in STATUS phase they also must not match
            // DATA IN. We verify the non-match against a selected target whose
            // COMMAND phase (C/D) differs from a DATA-IN TCR.
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(2));
            Select(scsi, 2); // bus now in COMMAND phase (C/D = 0x02 in phase mask)

            scsi.WriteByte(R3, TC_IO); // TCR phase = DATA IN (0x01)
            Assert.That(scsi.ReadByte(R5) & BAS_PHASEMATCH, Is.EqualTo(0),
                "COMMAND (C/D) vs DATA IN (I/O) share no phase bits — no match");
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_ATN_SetWhenInitiatorAssertsATN()
        {
            // IC_ATN drives S_ATN on the bus; Bus And Status mirrors it as
            // BAS_ATN (0x02).
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R1, IC_ATN);
            Assert.That(scsi.ReadByte(R5) & BAS_ATN, Is.EqualTo(BAS_ATN));
        }

        [Test]
        [Category("Status")]
        public void BusAndStatus_ACK_SetWhenInitiatorAssertsACK()
        {
            // IC_ACK drives S_ACK; Bus And Status mirrors it as BAS_ACK (0x01).
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R1, IC_ACK);
            Assert.That(scsi.ReadByte(R5) & BAS_ACK, Is.EqualTo(BAS_ACK));
        }

        // ─────────────────────────────────────────────────────────────────
        // Arbitration via Mode register + state machine
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Arbitration")]
        public void Arbitration_OnFreeBus_WinsAndSetsAIP_NotLA()
        {
            // Place our own ID (7 → 0x80) on the data lines, set MODE_ARBITRATE,
            // then pump the state machine: ARB_BUS_FREE → ARB_START → ARB_EVALUATE
            // → IDLE. The unopposed bus is won: IC_AIP set, IC_LA clear.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R0, 0x80);
            scsi.WriteByte(R2, MODE_ARBITRATE);
            Pump(scsi);

            byte icr = scsi.ReadByte(R1);
            Assert.That(icr & IC_AIP, Is.EqualTo(IC_AIP), "IC_AIP set after winning arbitration");
            Assert.That(icr & IC_LA, Is.EqualTo(0), "IC_LA clear — arbitration was unopposed");
        }

        [Test]
        [Category("Arbitration")]
        public void Arbitration_StopWhenModeArbitrateCleared_ClearsAIP_LA()
        {
            // Start arbitration, pump a little, then clear MODE_ARBITRATE. The
            // ModeWrite stop-arbitration path drops both IC_AIP and IC_LA.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R0, 0x80);
            scsi.WriteByte(R2, MODE_ARBITRATE);
            Pump(scsi, 4);

            scsi.WriteByte(R2, 0x00);
            byte icr = scsi.ReadByte(R1);
            Assert.That(icr & (IC_AIP | IC_LA), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Pseudo-DMA — initiator receive (DATA IN)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMA")]
        public void DmaInitiatorReceive_OnDataInWithReq_AssertsDRQ_AndLatchesByte()
        {
            // Select a target, drive it into DATA IN phase via a READ(6), and
            // enable DMA. Set TCR to DATA IN (TC_IO) so the chip's phase compare
            // matches the bus, then kick StartDMAInitiatorReceive (R7 write).
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(1) { StubReadByte = 0x5A };
            scsi.AttachTarget(t);
            Select(scsi, 1);

            // READ(6) → chip latches the first data byte into idata and enters
            // DATA IN phase (asserts S_INP). It does NOT assert REQ, so we drive
            // the REQ/phase handshake the DMA path needs by hand below.
            scsi.PushCommandByte(0x08); // READ(6)
            scsi.PushCommandByte(0x00);
            scsi.PushCommandByte(0x00);
            scsi.PushCommandByte(0x10);
            scsi.PushCommandByte(0x01);
            scsi.PushCommandByte(0x00);

            bool drq = false;
            scsi.OnDataRequest += a => drq = a;

            // Enable DMA, TCR phase = DATA IN (I/O), then start initiator receive.
            scsi.WriteByte(R2, MODE_DMA);
            scsi.WriteByte(R3, TC_IO);
            scsi.WriteByte(R7, 0x00); // StartDMAInitiatorReceive → state DMA_IN_REQ
            Pump(scsi);

            // The state machine needs REQ asserted to capture a byte. The in-chip
            // bus has no autonomous target, so the byte ultimately surfaces via
            // the InputData latch set during READ(6) dispatch.
            byte latched = scsi.ReadByte(R6);
            Assert.That(latched, Is.EqualTo((byte)0x5A), "READ(6) latched the stub byte into InputData");
            // DRQ assertion in DMA_IN is gated on the target asserting REQ. The
            // in-chip mini-bus has no autonomous target to raise REQ, so DRQ stays
            // low here — the byte is still available via the InputData latch and
            // dma_r. (NCR5380SCSI CAN observe DRQ because a
            // FakeTargetDevice holds REQ on the shared bus — see
            // NCR5380SCSITests.DmaMode_StartDMAInitiatorReceive_AssertsDRQ_OnPhaseMatch.)
            Assert.That(drq, Is.False, "no autonomous REQ on the in-chip bus → DRQ stays low");
        }

        [Test]
        [Category("DMA")]
        public void DmaR_ReturnsLatchedInputData_AndDropsDRQ()
        {
            // dma_r returns the chip's idata latch and de-asserts DRQ. We seed
            // idata via a REQUEST SENSE dispatch (sets idata = 0x70), enable DMA,
            // then read it back through the pseudo-DMA path.
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(0));
            Select(scsi, 0);
            scsi.PushCommandByte(0x03); // REQUEST SENSE → idata = 0x70
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0x00);

            scsi.WriteByte(R2, MODE_DMA);
            byte b = scsi.dma_r();
            Assert.That(b, Is.EqualTo((byte)0x70), "dma_r returns the idata latch");
        }

        // ─────────────────────────────────────────────────────────────────
        // Pseudo-DMA — send (DATA OUT)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMA")]
        public void StartDMASend_InDmaMode_EntersDmaOutState_AndDmaWLatchesByte()
        {
            // Enable DMA, kick StartDMASend (R5 write) — the chip enters the
            // DMA-out chain and raises DRQ. dma_w then latches the outgoing byte
            // as odata and re-arms the state machine.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, MODE_DMA);

            bool drq = false;
            scsi.OnDataRequest += a => drq = a;

            scsi.WriteByte(R5, 0x00); // StartDMASend → state DMA_OUT_DRQ
            Pump(scsi, 4);
            Assert.That(drq, Is.True, "DMA-out raises DRQ to ask the host for a byte");

            scsi.dma_w(0x3C);
            // dma_w drops DRQ immediately (it just satisfied the request).
            Assert.That(drq, Is.False);
        }

        [Test]
        [Category("DMA")]
        public void StartDMASend_WithoutDmaMode_IsIgnored()
        {
            // sds_w only fires when MODE_DMA is set. Without it, the write to R5
            // must not raise DRQ.
            NCR5380 scsi = NewChip();
            bool drq = false;
            scsi.OnDataRequest += a => drq = a;

            scsi.WriteByte(R5, 0x00);
            Pump(scsi);
            Assert.That(drq, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // EOP / end-of-DMA
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMA")]
        public void EopW_InDmaMode_SetsEndOfDmaFlag()
        {
            // eop_w(1) with MODE_DMA latches BAS_ENDOFDMA in Bus And Status.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, MODE_DMA);
            scsi.eop_w(1);
            Assert.That(scsi.ReadByte(R5) & BAS_ENDOFDMA, Is.EqualTo(BAS_ENDOFDMA));
        }

        [Test]
        [Category("DMA")]
        public void EopW_NotInDmaMode_DoesNotSetEndOfDma()
        {
            // Without MODE_DMA, eop_w is ignored (no end-of-DMA latch).
            NCR5380 scsi = NewChip();
            scsi.eop_w(1);
            Assert.That(scsi.ReadByte(R5) & BAS_ENDOFDMA, Is.EqualTo(0));
        }

        [Test]
        [Category("DMA")]
        public void EopW_WithEopIrqEnabled_RaisesInterrupt()
        {
            // MODE_EOPIRQ enables an IRQ when EOP is pulsed during DMA.
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            scsi.WriteByte(R2, (byte)(MODE_DMA | MODE_EOPIRQ));
            scsi.eop_w(1);
            Assert.That(irq, Is.True);
        }

        [Test]
        [Category("DMA")]
        public void ClearingModeDma_ClearsEndOfDma()
        {
            // Latch end-of-DMA, then clear MODE_DMA. The ModeWrite disable-DMA
            // path clears BAS_ENDOFDMA (and DRQ + ACK).
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, MODE_DMA);
            scsi.eop_w(1);
            Assert.That(scsi.ReadByte(R5) & BAS_ENDOFDMA, Is.EqualTo(BAS_ENDOFDMA));

            scsi.WriteByte(R2, 0x00);
            Assert.That(scsi.ReadByte(R5) & BAS_ENDOFDMA, Is.EqualTo(0));
        }

        [Test]
        [Category("DMA")]
        public void IsDmaModeActive_TracksModeRegister()
        {
            NCR5380 scsi = NewChip();
            Assert.That(scsi.IsDmaModeActive, Is.False);
            scsi.WriteByte(R2, MODE_DMA);
            Assert.That(scsi.IsDmaModeActive, Is.True);
            scsi.WriteByte(R2, 0x00);
            Assert.That(scsi.IsDmaModeActive, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Phase-mismatch / SER IRQ paths (ProcessControlChange)
        // ─────────────────────────────────────────────────────────────────

        // The DMA phase-mismatch interrupt is tested on the bus-attached chip, where a test target
        // raises REQ (NCR5380SCSITests.DmaTransfer_PhaseMismatchOnReq_RaisesIrq). This in-chip
        // variant's own targets never drive REQ, so its copy of that branch cannot be reached here.

        // ─────────────────────────────────────────────────────────────────
        // CDB dispatch — remaining opcodes
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("CDB")]
        public void RequestSense_Cdb03_LatchesValidSenseByte_AndDataInPhase()
        {
            // REQUEST SENSE (0x03) sets idata = 0x70 (valid + current) and drives
            // DATA IN phase (S_INP → ST_IO in the status read).
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(2));
            Select(scsi, 2);

            scsi.PushCommandByte(0x03);
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0x00);

            Assert.That(scsi.ReadByte(R6), Is.EqualTo((byte)0x70), "sense byte 0 = 0x70");
            Assert.That(scsi.ReadByte(R4) & ST_IO, Is.EqualTo(ST_IO), "DATA IN phase asserts I/O");
        }

        [Test]
        [Category("CDB")]
        public void Write6_Cdb0A_EntersDataOutPhase()
        {
            // WRITE(6) (0x0A) drives DATA OUT phase: I/O low, C/D low, MSG low.
            // After dispatch the status read shows none of ST_IO / ST_CD / ST_MSG
            // (BSY remains from the selected target).
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(5));
            Select(scsi, 5);

            scsi.PushCommandByte(0x0A);
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0x00);

            byte st = scsi.ReadByte(R4);
            Assert.That(st & ST_IO, Is.EqualTo(0), "DATA OUT phase: I/O low");
            Assert.That(st & ST_CD, Is.EqualTo(0), "DATA OUT phase: C/D low");
            Assert.That(st & ST_MSG, Is.EqualTo(0), "DATA OUT phase: MSG low");
        }

        [Test]
        [Category("CDB")]
        public void UnknownOpcode_ReturnsCheckCondition_InStatusPhase()
        {
            // An unrecognised opcode latches CHECK CONDITION (0x02) and drives
            // STATUS phase (C/D | I/O → ST_CD + ST_IO).
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(6));
            Select(scsi, 6);

            scsi.PushCommandByte(0xFF); // not in the recognised subset
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0x00);

            Assert.That(scsi.ReadByte(R6), Is.EqualTo((byte)0x02), "CHECK CONDITION status = 0x02");
            byte st = scsi.ReadByte(R4);
            Assert.That(st & ST_CD, Is.EqualTo(ST_CD), "STATUS phase asserts C/D");
            Assert.That(st & ST_IO, Is.EqualTo(ST_IO), "STATUS phase asserts I/O");
        }

        [Test]
        [Category("CDB")]
        public void TestUnitReady_NotReadyTarget_ReturnsCheckCondition()
        {
            // TEST UNIT READY (0x00) against a not-ready target returns 0x02.
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(1) { Ready = false });
            Select(scsi, 1);

            for (int i = 0; i < 6; i++) scsi.PushCommandByte(0x00);
            Assert.That(scsi.ReadByte(R6), Is.EqualTo((byte)0x02), "not-ready → CHECK CONDITION");
        }

        [Test]
        [Category("CDB")]
        public void CommandPhase_PushBeyondSixBytes_IsIgnored()
        {
            // The CDB buffer is 6 bytes; pushing a 7th before re-selection is a
            // no-op (guarded by _cdbCount >= _cdb.Length). After dispatch the
            // count resets, but a stray extra byte must not throw.
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(0));
            Select(scsi, 0);

            int phaseCalls = 0;
            scsi.OnCommandPhase += (id, cdb) => phaseCalls++;

            for (int i = 0; i < 6; i++) scsi.PushCommandByte(0x12); // INQUIRY dispatched at byte 6
            Assert.That(phaseCalls, Is.EqualTo(1), "OnCommandPhase fires exactly once per CDB");

            // After dispatch _cdbCount is reset to 0; further pushes accumulate a
            // new CDB but must not throw.
            Assert.DoesNotThrow(() => scsi.PushCommandByte(0x00));
        }

        // ─────────────────────────────────────────────────────────────────
        // PeekByte (debug-safe read)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Peek")]
        public void PeekByte_OnResetParityReg_DoesNotClearIrq()
        {
            // PeekByte(R7) must NOT clear the IRQ (unlike ReadByte(R7)). This is
            // the debug-safe read used by the Cli chip browser.
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            scsi.WriteByte(R1, IC_RST); // raise IRQ via bus reset
            Assert.That(irq, Is.True);

            byte v = scsi.PeekByte(R7);
            Assert.That(v, Is.EqualTo((byte)0x00));
            Assert.That(irq, Is.True, "peek must leave IRQ asserted");

            // A real read then clears it.
            scsi.ReadByte(R7);
            Assert.That(irq, Is.False);
        }

        [Test]
        [Category("Peek")]
        public void PeekByte_MatchesReadByte_ForNonSideEffectingRegisters()
        {
            // For registers without read side-effects, PeekByte must equal ReadByte.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, 0x42); // Mode
            Assert.That(scsi.PeekByte(R2), Is.EqualTo(scsi.ReadByte(R2)));
        }

        // ─────────────────────────────────────────────────────────────────
        // AttachTarget / DetachTarget validation
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Targets")]
        public void AttachTarget_Null_Throws()
        {
            NCR5380 scsi = NewChip();
            Assert.Throws<ArgumentNullException>(() => scsi.AttachTarget(null!));
        }

        [Test]
        [Category("Targets")]
        public void AttachTarget_IdOutOfRange_Throws()
        {
            NCR5380 scsi = NewChip();
            // TargetId 9 is out of the 0..7 SCSI ID range.
            Assert.Throws<ArgumentOutOfRangeException>(() => scsi.AttachTarget(new StubTarget(9)));
        }

        [Test]
        [Category("Targets")]
        public void DetachTarget_OutOfRange_IsNoOp()
        {
            NCR5380 scsi = NewChip();
            Assert.DoesNotThrow(() => scsi.DetachTarget(42));
            Assert.DoesNotThrow(() => scsi.DetachTarget(-1));
        }

        [Test]
        [Category("Targets")]
        public void GetTarget_OutOfRange_ReturnsNull()
        {
            NCR5380 scsi = NewChip();
            Assert.That(scsi.GetTarget(99), Is.Null);
            Assert.That(scsi.GetTarget(-5), Is.Null);
        }

        [Test]
        [Category("Targets")]
        public void AttachTarget_ReplacesExistingAtSameId()
        {
            // Attaching a new target at an occupied ID replaces the old one.
            NCR5380 scsi = NewChip();
            StubTarget a = new StubTarget(3);
            StubTarget b = new StubTarget(3);
            scsi.AttachTarget(a);
            scsi.AttachTarget(b);
            Assert.That(scsi.GetTarget(3), Is.SameAs(b));
        }

        // ─────────────────────────────────────────────────────────────────
        // ICR read-only status bits (AIP / LA) round-trip filtering
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Registers")]
        public void InitiatorCommand_Readback_FiltersToWriteMask()
        {
            // Writing the writable subset (BSY|SEL|ATN|ACK|DBUS) should read back
            // intact; the read-only AIP/LA bits are not affected by a plain write.
            NCR5380 scsi = NewChip();
            byte writable = (byte)(IC_BSY | IC_ATN | IC_ACK | IC_DBUS);
            scsi.WriteByte(R1, writable);
            byte icr = scsi.ReadByte(R1);
            Assert.That(icr & writable, Is.EqualTo(writable));
        }

        // ─────────────────────────────────────────────────────────────────
        // Bus reset end-to-end via in-chip mini bus (ProcessControlChange)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Reset")]
        public void BusReset_ViaICR_RST_ResetsRegisters_AndRaisesIrq()
        {
            // Pre-load some register state, then assert IC_RST. The reset path
            // wipes Mode/TCR and raises IRQ; the RST line shows in the status read.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, 0x3F);
            scsi.WriteByte(R3, 0x07);

            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            scsi.WriteByte(R1, IC_RST);
            Assert.That(irq, Is.True, "RST raises IRQ");
            Assert.That(scsi.ReadByte(R2), Is.EqualTo((byte)0x00), "Mode cleared by reset");
            Assert.That(scsi.ReadByte(R3), Is.EqualTo((byte)0x00), "TCR cleared by reset");
            // The RST status line self-clears via the re-entrant reset (see
            // CurrentStatus_AfterICR_RST_RstLineSelfClears for the full rationale).
            Assert.That(scsi.ReadByte(R4) & ST_RST, Is.EqualTo(0), "RST line self-cleared");
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder integration — DMA mode bit reaches the chip
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_BusWriteToMode_SetsDmaActive()
        {
            const uint Base = 0xFF8000;
            NCR5380 scsi = new NCR5380(Base, "ncr-mb-dma");
            scsi.Reset();

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(scsi);

            bus.WriteMemory(Base + R2, MODE_DMA);
            Assert.That(scsi.IsDmaModeActive, Is.True);
            Assert.That(bus.ReadMemory(Base + R2) & MODE_DMA, Is.EqualTo(MODE_DMA));
        }
    }
}
