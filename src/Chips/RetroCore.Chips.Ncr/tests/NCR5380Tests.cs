//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.SystemBus;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Behavioural tests for the NCR 5380 SCSI Bus Interface Controller.
    /// The chip is mapped at base 0x0000 with an 8-byte window so register
    /// offsets equal the absolute address.
    ///
    /// Register offsets (R/W differ per offset):
    ///   0=OutData / CurData   1=ICR     2=Mode    3=TCR
    ///   4=SelEn  / BusStat    5=DMASend / BusAndStat
    ///   6=DMATgtRcv / InpData 7=DMAInitRcv / RstParityIrq
    /// </summary>
    [TestFixture]
    public class NCR5380Tests
    {
        // Register offsets
        const uint R0 = 0; // OutData (W) / CurData (R)
        const uint R1 = 1; // ICR
        const uint R2 = 2; // Mode
        const uint R3 = 3; // TCR
        const uint R4 = 4; // SelEn (W) / BusStat (R)
        const uint R5 = 5; // StartDMASend (W) / BusAndStatus (R)
        const uint R6 = 6; // StartDMATgtRecv (W) / InputData (R)
        const uint R7 = 7; // StartDMAInitRecv (W) / Reset Parity Irq (R)

        // ICR bits
        const byte IC_RST = 0x80;
        const byte IC_BSY = 0x08;
        const byte IC_SEL = 0x04;
        const byte IC_DBUS = 0x01;

        // Mode bits
        const byte MODE_BSYIRQ = 0x04;
        const byte MODE_EOPIRQ = 0x08;
        const byte MODE_DMA = 0x02;

        // Bus and Status bits
        const int BAS_ENDOFDMA = 0x80;

        static NCR5380 NewChip()
        {
            NCR5380 scsi = new NCR5380("ncr-test");
            scsi.SetAddressRange(0x0000, 0x0007);
            scsi.Reset();
            return scsi;
        }

        // ----- Stub target ---------------------------------------------------

        sealed class StubTarget : INcr5380Target
        {
            readonly int _id;
            public bool Ready = true;
            public uint LastReadLba;
            public uint LastWriteLba;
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

        // ─────────────────────────────────────────────────────────────────
        // Register I/O
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void AllEightRegisters_Respond_NoThrow()
        {
            NCR5380 scsi = NewChip();
            for (uint r = 0; r < 8; r++)
            {
                scsi.WriteByte(r, 0x00);
                _ = scsi.ReadByte(r);
            }
            Assert.Pass();
        }

        [Test]
        public void OutputDataReg_Write_StoresOdata()
        {
            // R0 is OutData on write, CurData (=bus data) on read. Without IC_DBUS asserted
            // we don't drive the bus, but the latched odata goes back on the next dma_w/odata path.
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R0, 0x55);
            // R0 read is the bus data (0 since IC_DBUS not asserted).
            Assert.That(scsi.ReadByte(R0), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void OutputDataReg_WithIC_DBUS_DrivesBusData()
        {
            NCR5380 scsi = NewChip();
            // Set TCR phase to DATA OUT (0) so phase matches when we drive data.
            scsi.WriteByte(R3, 0x00);
            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 0x77);
            Assert.That(scsi.ReadByte(R0), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void InitiatorCommandReg_RoundTrip()
        {
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R1, IC_BSY);
            byte v = scsi.ReadByte(R1);
            // ICR readback returns the WRITE-mask portion plus AIP/LA bits.
            Assert.That(v & IC_BSY, Is.EqualTo(IC_BSY));
        }

        [Test]
        public void ModeReg_RoundTrip()
        {
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R2, 0x42);
            Assert.That(scsi.ReadByte(R2), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void TargetCommandReg_RoundTrip()
        {
            NCR5380 scsi = NewChip();
            scsi.WriteByte(R3, 0x07); // all phase bits
            Assert.That(scsi.ReadByte(R3), Is.EqualTo((byte)0x07));
        }

        [Test]
        public void BusAndStatus_IsReadOnly_WriteToOffset5_HitsStartDMASend()
        {
            NCR5380 scsi = NewChip();
            // R5 read = BusAndStatus, write = Start DMA Send. Verify write doesn't crash
            // and that subsequent reads still report a defined value.
            scsi.WriteByte(R5, 0xFF);
            byte v = scsi.ReadByte(R5);
            // BusAndStatus high bits (BAS_ENDOFDMA, BAS_DMAREQUEST) should not be set
            // by writing to R5 (the write hits StartDMASend, which only fires when MODE_DMA).
            Assert.That(v & 0x40, Is.EqualTo(0));
        }

        [Test]
        public void ResetParityInterrupts_R7Read_ClearsIrq()
        {
            NCR5380 scsi = NewChip();
            int irqCount = 0;
            bool lastIrq = false;
            scsi.OnInterruptChanged += a => { irqCount++; lastIrq = a; };

            // Trigger an IRQ via bus reset.
            scsi.WriteByte(R1, IC_RST);
            Assert.That(lastIrq, Is.True, "IRQ should be asserted after RST issue");

            // Reading R7 clears parity flags + IRQ.
            byte v = scsi.ReadByte(R7);
            Assert.That(v, Is.EqualTo((byte)0x00));
            Assert.That(lastIrq, Is.False, "IRQ should be cleared after R7 read");
        }

        // ─────────────────────────────────────────────────────────────────
        // Selection & arbitration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void AttachTarget_SetsSlot()
        {
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(3);
            scsi.AttachTarget(t);
            Assert.That(scsi.GetTarget(3), Is.SameAs(t));
        }

        [Test]
        public void DetachTarget_ClearsSlot()
        {
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(2));
            scsi.DetachTarget(2);
            Assert.That(scsi.GetTarget(2), Is.Null);
        }

        [Test]
        public void Selection_OfAttachedTarget_FiresCallback_AndRaisesBSY()
        {
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(3));

            int selected = -1;
            scsi.OnTargetSelected += id => selected = id;

            // Initiator drives target ID bit on data bus, then asserts SEL with BSY released.
            scsi.WriteByte(R1, IC_DBUS);   // assert data bus
            scsi.WriteByte(R0, 1 << 3);    // target ID 3
            scsi.WriteByte(R1, IC_DBUS | IC_SEL); // SEL with no BSY → triggers selection

            Assert.That(selected, Is.EqualTo(3));
            // After selection, target raises BSY on the bus.
            byte busStat = scsi.ReadByte(R4);
            Assert.That(busStat & 0x40 /*ST_BSY*/, Is.EqualTo(0x40));
        }

        [Test]
        public void Selection_OfUnattachedTarget_NoCallback_NoBSY()
        {
            NCR5380 scsi = NewChip();
            // No targets attached.
            int selected = -1;
            scsi.OnTargetSelected += id => selected = id;

            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 5);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            Assert.That(selected, Is.EqualTo(-1));
            byte busStat = scsi.ReadByte(R4);
            Assert.That(busStat & 0x40, Is.EqualTo(0));
        }

        [Test]
        public void Selection_OfUnattachedTarget_WithMODE_BSYIRQ_RaisesIrq()
        {
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            // Enable BSYIRQ to get a busy-error IRQ on selection failure.
            scsi.WriteByte(R2, MODE_BSYIRQ);
            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 5);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            Assert.That(irq, Is.True);
        }

        // ─────────────────────────────────────────────────────────────────
        // CDB / phases
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void CommandPhase_AcceptsSixByteCdb_AndDispatchesToTarget()
        {
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(1);
            scsi.AttachTarget(t);

            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 1);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            int called = -1;
            scsi.OnCommandPhase += (id, cdb) => called = id;

            // After selection we're in COMMAND phase. PushCommandByte directly to bypass
            // the bus-data write path that requires precise phase wiring.
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0);
            scsi.PushCommandByte(0x12); // last byte, but op only checked at byte 0

            Assert.That(called, Is.EqualTo(1));
        }

        [Test]
        public void Inquiry_Cdb12_PutsTargetByteIntoInputData()
        {
            NCR5380 scsi = NewChip();
            scsi.AttachTarget(new StubTarget(2));

            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 2);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            // CDB: 0x12 INQUIRY + 5 zero bytes
            scsi.PushCommandByte(0x12);
            for (int i = 0; i < 5; i++) scsi.PushCommandByte(0);

            byte v = scsi.ReadByte(R6); // InputData
            Assert.That(v, Is.EqualTo((byte)0x00)); // InquiryByte(0) for our stub
        }

        [Test]
        public void TestUnitReady_Cdb00_ReadyTarget_ReturnsGood()
        {
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(4) { Ready = true };
            scsi.AttachTarget(t);

            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 4);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            for (int i = 0; i < 6; i++) scsi.PushCommandByte(0x00);

            // After dispatch, status (0x00 = good) is latched into InputData.
            Assert.That(scsi.ReadByte(R6), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Read6_Cdb08_CallsTargetReadBlock_WithLba()
        {
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(0);
            scsi.AttachTarget(t);

            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 0);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);

            // READ(6): op=0x08, then LBA bytes (msb 5 bits in byte 1, byte 2, byte 3)
            scsi.PushCommandByte(0x08);
            scsi.PushCommandByte(0x00);
            scsi.PushCommandByte(0x12);
            scsi.PushCommandByte(0x34);
            scsi.PushCommandByte(0x01); // length
            scsi.PushCommandByte(0x00);

            Assert.That(t.LastReadLba, Is.EqualTo((uint)0x001234));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupts
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void IRQ_FiresOn_BusReset()
        {
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            scsi.WriteByte(R1, IC_RST);
            Assert.That(irq, Is.True);
        }

        [Test]
        public void IRQ_ClearedBy_ResetParityRegisterRead()
        {
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;

            scsi.WriteByte(R1, IC_RST);
            Assert.That(irq, Is.True);

            scsi.ReadByte(R7);
            Assert.That(irq, Is.False);
        }

        /// <summary>
        /// The Mode register's interrupt enables mask their interrupt: with the busy and EOP
        /// enables clear, a failed selection and an EOP pulse set no IRQ. The EOP pulse still sets
        /// End of DMA in Bus and Status, so the event happened and only the interrupt was masked.
        /// The parity interrupt enable is not covered: the SCSI bus model has no DB(P) line, so a
        /// parity error cannot arise (no device sends bad parity) and there is nothing to mask.
        /// </summary>
        [Test]
        public void IRQ_NotFiredWhenMasked()
        {
            NCR5380 scsi = NewChip();
            int changes = 0;
            scsi.OnInterruptChanged += a => changes++;

            // Selection of an id with no device, busy interrupt disabled.
            scsi.WriteByte(R2, 0);
            scsi.WriteByte(R1, IC_DBUS);
            scsi.WriteByte(R0, 1 << 5);
            scsi.WriteByte(R1, IC_DBUS | IC_SEL);
            Assert.That(changes, Is.EqualTo(0), "busy error masked: no IRQ");
            scsi.WriteByte(R1, 0);

            // EOP in DMA mode, EOP interrupt disabled.
            scsi.WriteByte(R2, MODE_DMA);
            scsi.eop_w(1);
            Assert.That(scsi.ReadByte(R5) & BAS_ENDOFDMA, Is.EqualTo(BAS_ENDOFDMA), "the EOP was seen");
            Assert.That(changes, Is.EqualTo(0), "EOP masked: no IRQ");

            // The same EOP with the enable set does interrupt, so the mask is what held it back.
            scsi.WriteByte(R2, MODE_DMA | MODE_EOPIRQ);
            scsi.eop_w(1);
            Assert.That(changes, Is.EqualTo(1), "EOP enabled: IRQ");
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsAllRegistersToPowerOnDefaults()
        {
            NCR5380 scsi = NewChip();

            scsi.WriteByte(R0, 0xAA);
            scsi.WriteByte(R2, 0x55);
            scsi.WriteByte(R3, 0x07);
            scsi.WriteByte(R4, 0xC3);

            scsi.Reset();

            Assert.That(scsi.ReadByte(R2), Is.EqualTo((byte)0x00));
            Assert.That(scsi.ReadByte(R3), Is.EqualTo((byte)0x00));
            // ICR readback should not have BSY/SEL/RST asserted.
            Assert.That(scsi.ReadByte(R1) & (IC_BSY | IC_SEL | IC_RST), Is.EqualTo(0));
        }

        [Test]
        public void Reset_DeAssertsIRQ_IfPreviouslyAsserted()
        {
            NCR5380 scsi = NewChip();
            bool irq = false;
            scsi.OnInterruptChanged += a => irq = a;
            scsi.WriteByte(R1, IC_RST);
            Assert.That(irq, Is.True);

            scsi.Reset();
            Assert.That(irq, Is.False);
        }

        [Test]
        public void Reset_DoesNotDetachTargets()
        {
            NCR5380 scsi = NewChip();
            StubTarget t = new StubTarget(5);
            scsi.AttachTarget(t);
            scsi.Reset();
            Assert.That(scsi.GetTarget(5), Is.SameAs(t));
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / address-range surface
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void BaseAddressCtor_ReportsStartEnd_AndWindowSize()
        {
            NCR5380 scsi = new NCR5380(0xFF8000, "ncr-base");
            Assert.That(scsi.StartAddress, Is.EqualTo((uint)0xFF8000));
            Assert.That(scsi.EndAddress, Is.EqualTo((uint)0xFF8007));
            Assert.That(scsi.Size, Is.EqualTo((uint)8));
            Assert.That(scsi.IsMappedAddress(0xFF8000), Is.True);
            Assert.That(scsi.IsMappedAddress(0xFF8007), Is.True);
            Assert.That(scsi.IsMappedAddress(0xFF8008), Is.False);
            Assert.That(scsi.IsMappedAddress(0xFF7FFF), Is.False);
        }

        [Test]
        public void LegacyNameOnlyCtor_StillCompiles_AndDefaultsToZero()
        {
            NCR5380 scsi = new NCR5380("legacy-ctor");
            Assert.That(scsi.StartAddress, Is.EqualTo((uint)0));
            Assert.That(scsi.EndAddress, Is.EqualTo((uint)7));
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_WritesGoThroughBus_ToICR()
        {
            // Map the chip at 0xFF8000 and prove a bus write to offset 1 (ICR)
            // reaches the chip and asserts BSY in the ICR readback.
            const uint Base = 0xFF8000;
            NCR5380 scsi = new NCR5380(Base, "ncr-mb");
            scsi.Reset();

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(scsi);

            bus.WriteMemory(Base + 1, IC_BSY);
            byte icr = bus.ReadMemory(Base + 1);
            Assert.That(icr & IC_BSY, Is.EqualTo(IC_BSY));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_BusReset_AssertsIrqOnHost()
        {
            const uint Base = 0xFF8000;
            NCR5380 scsi = new NCR5380(Base, "ncr-mb-irq");
            scsi.Reset();

            bool hostIrq = false;
            scsi.OnInterruptChanged += a => hostIrq = a;

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(scsi);

            // Drive ICR.IC_RST via the bus path — must fire IRQ.
            bus.WriteMemory(Base + 1, IC_RST);
            Assert.That(hostIrq, Is.True);

            // Reading R7 via the bus path must clear it.
            _ = bus.ReadMemory(Base + 7);
            Assert.That(hostIrq, Is.False);
        }
    }
}
