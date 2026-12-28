//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Apple.Video;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Unit tests for the Apple RBV (RAM-Based Video) chip — Mac IIci / IIsi combined
    /// video controller, BT478 RAMDAC, and pseudo-VIA interrupt aggregator.
    /// </summary>
    /// <remarks>
    /// Coverage:
    ///   - Construction / monitor sense / reset state
    ///   - IMemoryDevice surface (address range, read/write address dispatch)
    ///   - BT478 RAMDAC read/write round-trips, auto-increment, R/G/B sequence
    ///   - Pseudo-VIA W1S/W1C semantics on IER, IFR, slot-enable
    ///   - Slot interrupt inverted logic + master IRQ aggregation
    ///   - VBL timer + 60 Hz tick event
    ///   - Video config / depth modes / disable bit
    ///   - Framebuffer scan-out (1 bpp + 8 bpp)
    ///   - MachineBuilder integration through the canonical SystemBus
    /// Legacy provenance: tests 1-14 ported verbatim (where compatible) from
    /// Emulated.Tests/Apple/RBVTests.cs. The legacy file was NOT modified.
    /// </remarks>
    [TestFixture]
    public class RBVTests
    {
        private const uint Base = 0x50024000u;
        private const uint End = Base + 0x3FFFu;
        private const uint ViaBase = Base + 0x2000u;
        private const uint IerHighOffset = Base + 0x2000u + 0x1C00u; // pseudo-VIA register 14 via offset >> 9
        private const uint IfrHighOffset = Base + 0x2000u + 0x1A00u; // pseudo-VIA register 13 via offset >> 9

        private static RBV CreateRbv(byte monitorType = 6)
        {
            // RBV is now a DisplayChipBase (MemoryBase-derived): the address window is
            // established by the (startAddress, length) constructor, so the separate
            // SetAddressRange() call the old ChipBase-derived RBV needed is gone.
            RBV rbv = new RBV(Base, End - Base + 1, "RBV-Test", monitorType);
            rbv.Reset();
            return rbv;
        }

        private static byte ReadVia(RBV rbv, byte reg) => rbv.ReadByte(ViaBase + reg);
        private static void WriteVia(RBV rbv, byte reg, byte value) => rbv.WriteByte(ViaBase + reg, value);

        // ── Construction / monitor sense ────────────────────────────────────

        [Test]
        public void Construction_Defaults_To_13Inch_RGB_640x480()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.HorizontalResolution, Is.EqualTo(640));
            Assert.That(rbv.VerticalResolution, Is.EqualTo(480));
            Assert.That(rbv.IsMonochrome, Is.False);
        }

        [Test]
        public void Construction_PortraitMonitor_Is_640x870_Mono()
        {
            RBV rbv = CreateRbv(1);
            Assert.That(rbv.HorizontalResolution, Is.EqualTo(640));
            Assert.That(rbv.VerticalResolution, Is.EqualTo(870));
            Assert.That(rbv.IsMonochrome, Is.True);
        }

        [Test]
        public void Construction_12Inch_RGB_Is_512x384_Color()
        {
            RBV rbv = CreateRbv(2);
            Assert.That(rbv.HorizontalResolution, Is.EqualTo(512));
            Assert.That(rbv.VerticalResolution, Is.EqualTo(384));
            Assert.That(rbv.IsMonochrome, Is.False);
        }

        // ── IMemoryDevice surface ───────────────────────────────────────────

        [Test]
        public void AddressRange_ReportsCorrectStartAndEnd()
        {
            RBV rbv = CreateRbv();
            IMemoryDevice mem = rbv;
            Assert.That(mem.StartAddress, Is.EqualTo(Base));
            Assert.That(mem.EndAddress, Is.EqualTo(End));
            Assert.That(mem.Size, Is.EqualTo(End - Base + 1u));
            Assert.That(mem.IsMappedAddress(Base), Is.True);
            Assert.That(mem.IsMappedAddress(End), Is.True);
            Assert.That(mem.IsMappedAddress(Base - 1u), Is.False);
            Assert.That(mem.IsMappedAddress(End + 1u), Is.False);
        }

        [Test]
        public void IMemoryDevice_Surface_IsExposed()
        {
            RBV rbv = CreateRbv();
            IMemoryDevice mem = rbv;
            // Property accessors should match the public RBV surface.
            Assert.That(mem.StartAddress, Is.EqualTo(rbv.StartAddress));
            Assert.That(mem.EndAddress, Is.EqualTo(rbv.EndAddress));
        }

        [Test]
        public void ReadByte_OutsideKnownWindows_ReturnsZero()
        {
            RBV rbv = CreateRbv();
            // Offset 0x100 is between RAMDAC (0x00-0x0F) and pseudo-VIA (0x2000+).
            Assert.That(rbv.ReadByte(Base + 0x100u), Is.EqualTo((byte)0));
        }

        // ── Reset state ─────────────────────────────────────────────────────

        [Test]
        public void Reset_AllInterruptsDisabled()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.IER, Is.EqualTo((byte)0));
            Assert.That(rbv.IFR, Is.EqualTo((byte)0));
            Assert.That(rbv.SlotIRQStatus, Is.EqualTo((byte)0x7F));
            Assert.That(rbv.VideoConfig, Is.EqualTo((byte)0));
        }

        [Test]
        public void Reset_SlotIrqStatus_Is_AllNegated()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.SlotIRQStatus, Is.EqualTo((byte)0x7F));
        }

        [Test]
        public void Reset_PortB_ReadsZero()
        {
            // Ground truth: the reference RBV wiring binds only the pseudo-VIA's
            // readvideo/writevideo/irq handlers; the Port-B read handler is left UNBOUND on
            // the IIci, so pseudovia.cpp read() offset 0 returns m_in_b_handler() = 0. There
            // is NO vMode32 sense bit in Port B on the IIci RBV. (The earlier 0x08 assertion
            // was an artefact of the half-finished "align with the reference" commit 1d61db52d, which
            // removed the vMode32 forcing from the code but not from this test.)
            RBV rbv = CreateRbv();
            Assert.That(ReadVia(rbv, 0x00), Is.EqualTo((byte)0x00));
        }

        // ── BT478 RAMDAC ────────────────────────────────────────────────────

        [Test]
        public void Bt478_AddressRegister_RoundTrip()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00u, 0x42);
            Assert.That(rbv.ReadByte(Base + 0x00u), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void Bt478_Palette_RGB_WriteReadRoundTrip()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00u, 0x10);
            rbv.WriteByte(Base + 0x04u, 0x11); // R
            rbv.WriteByte(Base + 0x04u, 0x22); // G
            rbv.WriteByte(Base + 0x04u, 0x33); // B
            Assert.That(rbv.GetPaletteColor(0x10), Is.EqualTo(0xFF112233u));
        }

        [Test]
        public void Bt478_PaletteWriteSequence_AutoIncrementsEntry()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00u, 5);
            rbv.WriteByte(Base + 0x04u, 0xAA);
            rbv.WriteByte(Base + 0x04u, 0xBB);
            rbv.WriteByte(Base + 0x04u, 0xCC);
            Assert.That(rbv.GetPaletteColor(5), Is.EqualTo(0xFFAABBCCu));

            rbv.WriteByte(Base + 0x04u, 0x11);
            rbv.WriteByte(Base + 0x04u, 0x22);
            rbv.WriteByte(Base + 0x04u, 0x33);
            Assert.That(rbv.GetPaletteColor(6), Is.EqualTo(0xFF112233u));
        }

        [Test]
        public void Bt478_PaletteReadback_ReturnsWrittenRGB()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00u, 10);
            rbv.WriteByte(Base + 0x04u, 0xDE);
            rbv.WriteByte(Base + 0x04u, 0xAD);
            rbv.WriteByte(Base + 0x04u, 0xBE);

            // Set read address through alias register (offset 0x0C, reg index 3)
            rbv.WriteByte(Base + 0x0Cu, 10);

            byte r = rbv.ReadByte(Base + 0x04u);
            byte g = rbv.ReadByte(Base + 0x04u);
            byte b = rbv.ReadByte(Base + 0x04u);
            Assert.That(r, Is.EqualTo((byte)0xDE));
            Assert.That(g, Is.EqualTo((byte)0xAD));
            Assert.That(b, Is.EqualTo((byte)0xBE));
        }

        [Test]
        public void Bt478_ReadingAddressRegister_DoesNotResetRgbSubIndex()
        {
            // Bt478 datasheet Table 2: the R/G/B sub-index (ADDRa/ADDRb) is reset to
            // zero on an address-register WRITE only, NEVER on a read ("The MPU may
            // read the address register at any time without modifying its contents or
            // the existing read/write mode"). Mid-sequence: write address, write R,
            // then read the address register, then continue with G/B — the sub-index
            // must stay on G, not rewind to R.
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00u, 0x20); // address = 0x20, sub-index -> R
            rbv.WriteByte(Base + 0x04u, 0x11); // R written, sub-index advances to G

            // Reading the address register must NOT reset the sub-index back to R.
            rbv.ReadByte(Base + 0x00u);

            rbv.WriteByte(Base + 0x04u, 0x22); // lands on G (would be R if read reset)
            rbv.WriteByte(Base + 0x04u, 0x33); // B completes entry 0x20
            Assert.That(rbv.GetPaletteColor(0x20), Is.EqualTo(0xFF112233u));
        }

        [Test]
        public void Bt478_PixelMaskRegister_RoundTrip()
        {
            RBV rbv = CreateRbv();
            // Default pixel mask is 0xFF (set in Reset).
            Assert.That(rbv.ReadByte(Base + 0x08u), Is.EqualTo((byte)0xFF));
            rbv.WriteByte(Base + 0x08u, 0x3C);
            Assert.That(rbv.ReadByte(Base + 0x08u), Is.EqualTo((byte)0x3C));
        }

        [Test]
        public void GetPaletteColor_OutOfRange_ReturnsOpaqueBlack()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.GetPaletteColor(int.MaxValue), Is.EqualTo(0xFF000000u));
            Assert.That(rbv.GetPaletteColor(-1), Is.EqualTo(0xFF000000u));
        }

        // ── Pseudo-VIA: slot interrupts (inverted logic) ────────────────────

        [Test]
        public void SetSlotIRQ_VBL_AssertsThenClears()
        {
            RBV rbv = CreateRbv();
            rbv.SetSlotIRQ(0x40, true);
            Assert.That((byte)(rbv.SlotIRQStatus & 0x40), Is.EqualTo((byte)0));   // 0 = asserted
            rbv.SetSlotIRQ(0x40, false);
            Assert.That((byte)(rbv.SlotIRQStatus & 0x40), Is.EqualTo((byte)0x40)); // 1 = negated
        }

        [Test]
        public void SlotIRQ_InvertedLogic_BothVblAndSlotC()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.SlotIRQStatus, Is.EqualTo((byte)0x7F));

            rbv.SetSlotIRQ(0x40, true);
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0));

            rbv.SetSlotIRQ(0x08, true);
            Assert.That(rbv.SlotIRQStatus & 0x08, Is.EqualTo(0));
        }

        // ── Pseudo-VIA: IER / IFR W1S/W1C ───────────────────────────────────

        [Test]
        public void IFR_WriteToSet_WriteToClear()
        {
            RBV rbv = CreateRbv();
            // Enable IER bits 0,1,3,4 (mask 0x1B) via high-offset W1S.
            rbv.WriteByte(IerHighOffset, 0x9B);

            // W1S: bit 7 set + bit 4 (ASC) → set ASC.
            WriteVia(rbv, 0x03, 0x90);
            byte ifr = ReadVia(rbv, 0x03);
            Assert.That(ifr & 0x10, Is.Not.EqualTo(0));

            // W1C: bit 7 clear + bit 4 → clear ASC.
            WriteVia(rbv, 0x03, 0x10);
            ifr = ReadVia(rbv, 0x03);
            Assert.That(ifr & 0x10, Is.EqualTo(0));
        }

        [Test]
        public void IER_SlotEnable_MasksCorrectly()
        {
            RBV rbv = CreateRbv();
            bool irqState = false;
            rbv.OnInterruptChanged += asserted => irqState = asserted;

            // Enable AnySlot bit (bit 1) in IER via high-offset W1S.
            rbv.WriteByte(IerHighOffset, 0x82);

            // Enable Slot C (bit 3) in slot enable register 0x12 via W1S.
            WriteVia(rbv, 0x12, 0x88);

            rbv.SetSlotIRQ(0x08, true);
            Assert.That(irqState, Is.True);

            rbv.SetSlotIRQ(0x08, false);

            // Slot D is NOT enabled → no IRQ should fire.
            irqState = false;
            rbv.SetSlotIRQ(0x10, true);
            Assert.That(irqState, Is.False);
        }

        [Test]
        public void IER_HighOffset_ReadbackReturnsIerValue()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(IerHighOffset, 0x9B);
            Assert.That(rbv.ReadByte(IerHighOffset), Is.EqualTo((byte)0x1B));
        }

        // ── RecalcIRQs masking edges (reference pseudo-VIA pseudovia_recalc_irqs) ──

        [Test]
        public void SlotIRQ_AssertedButSlotDisabled_DoesNotAssertMasterIRQ()
        {
            // RecalcIRQs step 1: slot_irqs = (~regs[0x02] & 0x78) & (regs[0x12] & 0x78).
            // With slot-enable register 0x12 left at 0 (reset), asserting slot C
            // clears the status bit but the AND with the (zero) enable mask drops it,
            // so the "any slot" IFR bit stays clear and the master IRQ never fires.
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => { if (s) asserted = true; };

            // Enable the AnySlot path in IER so ONLY the slot-enable gate is under test.
            rbv.WriteByte(IerHighOffset, 0x82); // IER bit 1 (any slot)

            rbv.SetSlotIRQ(0x08, true);         // assert slot C, but 0x12 bit3 == 0
            Assert.That(asserted, Is.False, "slot disabled in reg 0x12 => no master IRQ");
        }

        [Test]
        public void IFR_BitSetButIerDisabled_DoesNotAssertMasterIRQ()
        {
            // RecalcIRQs step 3: ifr = regs[0x03] & _ier & 0x1B. With IER == 0 the
            // ASC interrupt flag is set in IFR but masked out of the master IRQ.
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => { if (s) asserted = true; };

            // IER stays 0 (reset). Assert ASC (IFR bit 4).
            rbv.SetASCIRQ(true);
            Assert.That(asserted, Is.False, "IER=0 masks the ASC interrupt");
            // The raw IFR flag bit is still latched even though the master IRQ is masked.
            Assert.That(ReadVia(rbv, 0x03) & 0x10, Is.EqualTo(0x10), "raw IFR bit 4 latched");
        }

        [Test]
        public void RecalcIRQs_MasterMask_0x1B_ExcludesBits2_5_6()
        {
            // The master-IRQ mask is 0x1B = bits 4,3,1,0 (ASC, SCSI, AnySlot, SCSIDRQ).
            // Bits 2, 5, 6 are NOT part of the master IRQ even when enabled in IER and
            // latched in IFR. Drive IFR bit 5 (outside 0x1B) with IER fully open and
            // confirm no master IRQ.
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => { if (s) asserted = true; };

            rbv.WriteByte(IerHighOffset, 0xFF); // enable everything (W1S, low 7 bits)
            // Write IFR W1S for bit 5 (0x20) via low-offset reg 0x03 (bit7=set).
            WriteVia(rbv, 0x03, (byte)(0x80 | 0x20));
            Assert.That(asserted, Is.False, "bit 5 is outside the 0x1B master mask");
        }

        [Test]
        public void SCSIDRQ_Bit0_WithinMasterMask_AssertsWhenEnabled()
        {
            // Bit 0 (SCSI DRQ) IS within the 0x1B master mask. Enable it in IER and
            // confirm the master IRQ asserts — the counterpart to the bit-5 exclusion.
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => asserted = s;

            rbv.WriteByte(IerHighOffset, 0x81); // IER bit 0
            rbv.SetSCSIDRQ(true);
            Assert.That(asserted, Is.True, "SCSI DRQ (bit 0) is within 0x1B");
            Assert.That(rbv.IFR & 0x80, Is.Not.EqualTo(0), "master IRQ bit set in IFR");
        }

        [Test]
        public void SlotIRQ_EnabledThenDisabled_DropsAnySlotAndMasterIRQ()
        {
            // Assert a slot with both enable + IER set (master IRQ fires), then negate
            // the slot: RecalcIRQs must clear the "any slot" IFR bit (regs[0x03] bit 1)
            // and deassert the master IRQ.
            RBV rbv = CreateRbv();
            bool state = false;
            rbv.OnInterruptChanged += s => state = s;

            rbv.WriteByte(IerHighOffset, 0x82); // IER any-slot
            WriteVia(rbv, 0x12, 0x88);          // enable slot C in reg 0x12 (W1S: bit7+bit3)
            rbv.SetSlotIRQ(0x08, true);
            Assert.That(state, Is.True, "asserted slot raises master IRQ");

            rbv.SetSlotIRQ(0x08, false);
            Assert.That(state, Is.False, "negated slot clears master IRQ");
            Assert.That(ReadVia(rbv, 0x03) & 0x02, Is.EqualTo(0), "any-slot IFR bit cleared");
        }

        // ── Master IRQ aggregation ──────────────────────────────────────────

        [Test]
        public void MasterIRQ_AssertsWhenPendingAndEnabled()
        {
            RBV rbv = CreateRbv();
            bool irqState = false;
            rbv.OnInterruptChanged += asserted => irqState = asserted;

            rbv.WriteByte(IerHighOffset, 0x90); // Enable ASC (bit 4) via W1S.
            rbv.SetASCIRQ(true);

            Assert.That(irqState, Is.True);
            Assert.That(rbv.IFR & 0x80, Is.Not.EqualTo(0));
        }

        [Test]
        public void MasterIRQ_ClearsWhenNoPending()
        {
            RBV rbv = CreateRbv();
            bool irqState = false;
            rbv.OnInterruptChanged += asserted => irqState = asserted;

            rbv.WriteByte(IerHighOffset, 0x90);
            rbv.SetASCIRQ(true);
            Assert.That(irqState, Is.True);

            rbv.SetASCIRQ(false);
            Assert.That(irqState, Is.False);
        }

        [Test]
        public void SCSI_And_SCSIDRQ_AssertIfrBits()
        {
            RBV rbv = CreateRbv();
            rbv.SetSCSIIRQ(true);
            Assert.That(ReadVia(rbv, 0x03) & 0x08, Is.EqualTo(0x08));
            rbv.SetSCSIDRQ(true);
            Assert.That(ReadVia(rbv, 0x03) & 0x01, Is.EqualTo(0x01));
            rbv.SetSCSIIRQ(false);
            rbv.SetSCSIDRQ(false);
            Assert.That(ReadVia(rbv, 0x03) & 0x09, Is.EqualTo(0));
        }

        // ── VBL timer + tick event ──────────────────────────────────────────

        [Test]
        public void Tick_FiresVblTickEvent_AfterIntervalReached()
        {
            RBV rbv = CreateRbv();
            int tickCount = 0;
            // The 60.15 Hz VBL tick is now exposed via the DisplayChipBase OnVsync
            // event (fired by VSync() at the VBL assert edge). OnVsync fires twice per
            // frame (rising then falling); count only the rising edge (active==true),
            // matching the MacIIci CA1 wiring, so this stays one count per VBL.
            rbv.OnVsync += active => { if (active) tickCount++; };
            for (int i = 0; i < 19999; i++) rbv.Tick();
            Assert.That(tickCount, Is.EqualTo(0));
            rbv.Tick();
            Assert.That(tickCount, Is.EqualTo(1));
        }

        [Test]
        public void Tick_VBL_AssertsSlotBit6_AndFiresIrq()
        {
            RBV rbv = CreateRbv();
            bool irqFired = false;
            rbv.OnInterruptChanged += asserted => { if (asserted) irqFired = true; };

            // Enable AnySlot (bit 1) in IER and VBL (bit 6) in slot enable.
            rbv.WriteByte(IerHighOffset, 0x82);
            WriteVia(rbv, 0x12, 0xC0);

            for (int i = 0; i < 20000; i++) rbv.Tick();

            Assert.That(irqFired, Is.True);
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0)); // VBL asserted = bit cleared
        }

        [Test]
        public void VBL_ClearedByWritingSlotStatusReg0x02_VblBit()
        {
            // The ROM's Level-2 handler clears VBL by writing 0x40 to slot-IRQ status
            // reg 0x02 (WritePseudoVia case 0x02: regs[0x02] |= value & 0x40, which
            // SETs the bit = "negate" in inverted logic). After Tick() asserts VBL
            // (bit cleared), writing 0x40 re-negates it and drops the master IRQ.
            RBV rbv = CreateRbv();
            bool state = false;
            rbv.OnInterruptChanged += s => state = s;

            rbv.WriteByte(IerHighOffset, 0x82); // IER any-slot
            WriteVia(rbv, 0x12, 0xC0);          // enable VBL slot bit (W1S: bit7+bit6)

            for (int i = 0; i < 20000; i++) rbv.Tick();
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0), "VBL asserted (bit cleared)");
            Assert.That(state, Is.True, "master IRQ asserted by VBL");

            // ROM acknowledges by writing the VBL bit back into reg 0x02.
            WriteVia(rbv, 0x02, 0x40);
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0x40), "VBL negated after ack");
            Assert.That(state, Is.False, "master IRQ cleared after VBL ack");
        }

        // ── Video config / depth modes ──────────────────────────────────────

        [Test]
        public void VideoConfig_DepthModes_AllFour()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.OneBit));

            WriteVia(rbv, 0x10, 0x01);
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.TwoBit));

            WriteVia(rbv, 0x10, 0x02);
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.FourBit));

            WriteVia(rbv, 0x10, 0x03);
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.EightBit));
        }

        [Test]
        public void VideoConfig_DisableBit_FlipsVideoDisabledProperty()
        {
            // Per RBV.cs note #4: the disable bit is exposed via VideoDisabled but the
            // render path intentionally keeps rendering so diagnostics can see the framebuffer.
            // We don't assert the rendered pixels here because the palette entries used by
            // each depth mode (0xFE/0xFF for 1bpp, etc.) start at the BT478 power-on value
            // of zero — black-on-the-bus, not opaque-black-in-ARGB. The Mac IIci ROM
            // initialises the palette before enabling video.
            RBV rbv = CreateRbv();
            Assert.That(rbv.VideoDisabled, Is.False);
            WriteVia(rbv, 0x10, 0x40);
            Assert.That(rbv.VideoDisabled, Is.True);
            Assert.That(rbv.VideoConfig, Is.EqualTo((byte)0x40));
        }

        [Test]
        public void VideoConfig_DisableBit_RendersBlackWhenPaletteIsBlack()
        {
            // Same as legacy test 8: when 1bpp palette entries 0xFE/0xFF are programmed
            // to opaque black, the entire framebuffer should render to 0xFF000000.
            RBV rbv = CreateRbv();
            rbv.InitializeDisplay();

            // Program palette entries 0xFE and 0xFF to opaque black (R=G=B=0 → 0xFF000000 cached ARGB).
            rbv.WriteByte(Base + 0x00u, 0xFE);
            for (int i = 0; i < 6; i++) rbv.WriteByte(Base + 0x04u, 0x00); // FE.R/G/B and FF.R/G/B

            byte[] vram = new byte[640 * 480 / 8];
            rbv.SetVRAM(vram, vram.Length);

            WriteVia(rbv, 0x10, 0x40);
            uint[]? buffer = rbv.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer![0], Is.EqualTo(0xFF000000u));
            Assert.That(buffer[buffer.Length - 1], Is.EqualTo(0xFF000000u));
        }

        [Test]
        public void MonitorSense_ReturnsConfiguredType_AtViaReg10_Reg01ReadsZero()
        {
            // Ground truth: monitor sense is exposed ONLY at pseudo-VIA reg 0x10
            // (video-config read). The reference pseudo-VIA read() offset 0x10 clears the
            // sense bits (mask 0x38) of the last-written config and overlays
            // via2_video_config_r() = m_montype (montype << 3): montype 6 → 0x30,
            // montype 1 → 0x08. Reg 0x01 (config) has an UNBOUND read handler on the
            // IIci → returns 0; it does NOT mirror the monitor type.
            RBV rgb = CreateRbv(6);
            Assert.That(ReadVia(rgb, 0x10), Is.EqualTo((byte)0x30));
            Assert.That(ReadVia(rgb, 0x01), Is.EqualTo((byte)0x00));

            RBV portrait = CreateRbv(1);
            Assert.That(ReadVia(portrait, 0x10), Is.EqualTo((byte)0x08));
            Assert.That(ReadVia(portrait, 0x01), Is.EqualTo((byte)0x00));
            Assert.That(portrait.IsMonochrome, Is.True);
        }

        [Test]
        public void MonitorSense_12InchRGB_ReadsAtViaReg10()
        {
            // montype 2 (12" RGB) → stored montype = 2<<3 = 0x10 → reg 0x10 read
            // overlays sense bits (mask 0x38): (0 & ~0x38) | 0x10 = 0x10.
            RBV rbv = CreateRbv(2);
            Assert.That(ReadVia(rbv, 0x10), Is.EqualTo((byte)0x10));
            Assert.That(rbv.HorizontalResolution, Is.EqualTo(512));
            Assert.That(rbv.VerticalResolution, Is.EqualTo(384));
        }

        [Test]
        public void VideoConfigRead_OverlaysMonitorSense_OnNonSenseBits()
        {
            // The reference pseudo-VIA via2_video_config_r(): reading reg 0x10 returns the
            // last-WRITTEN config with the sense bits (5-3, mask 0x38) replaced by the
            // monitor type. Write depth=3 (0x03) + disable (0x40) => 0x43, then read:
            // (0x43 & ~0x38) | 0x30 = 0x43 with sense overlaid = 0x73.
            RBV rbv = CreateRbv(6);             // montype 6 => stored 0x30
            WriteVia(rbv, 0x10, 0x43);          // depth 3 + video disable
            byte readback = ReadVia(rbv, 0x10);
            // (0x43 & ~0x38) = 0x43 & 0xC7 = 0x43; | 0x30 = 0x73.
            Assert.That(readback, Is.EqualTo((byte)0x73), "non-sense bits survive, sense overlaid");
            // The write side still drives the depth/disable decode.
            Assert.That(rbv.VideoDisabled, Is.True);
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.EightBit));
        }

        [Test]
        public void SetMonitorSense_ReseatsMonitor_ChangesReg10Readback()
        {
            // SetMonitorSense models plugging a different built-in display: it updates
            // the stored montype (sense << 3) and reconfigures resolution.
            RBV rbv = CreateRbv(6);
            Assert.That(ReadVia(rbv, 0x10), Is.EqualTo((byte)0x30));

            rbv.SetMonitorSense(1);             // 15" portrait => 1<<3 = 0x08
            Assert.That(ReadVia(rbv, 0x10), Is.EqualTo((byte)0x08));
            Assert.That(rbv.IsMonochrome, Is.True);
            Assert.That(rbv.VerticalResolution, Is.EqualTo(870));
        }

        // ── Framebuffer scan-out ────────────────────────────────────────────

        [Test]
        public void GetDisplayBuffer_RequiresVram()
        {
            RBV rbv = CreateRbv();
            rbv.InitializeDisplay();
            Assert.That(rbv.GetDisplayBuffer(), Is.Null);
        }

        [Test]
        public void GetDisplayBuffer_1bit_MsbFirst_PaletteEntries_FE_And_FF()
        {
            RBV rbv = CreateRbv();
            rbv.InitializeDisplay();

            // entry 0xFE = white, 0xFF = black
            rbv.WriteByte(Base + 0x00u, 0xFE);
            rbv.WriteByte(Base + 0x04u, 0xFF);
            rbv.WriteByte(Base + 0x04u, 0xFF);
            rbv.WriteByte(Base + 0x04u, 0xFF);
            rbv.WriteByte(Base + 0x04u, 0x00);
            rbv.WriteByte(Base + 0x04u, 0x00);
            rbv.WriteByte(Base + 0x04u, 0x00);

            byte[] vram = new byte[640 * 480 / 8];
            vram[0] = 0xAA; // 10101010 MSB-first
            rbv.SetVRAM(vram, vram.Length);

            uint[]? buffer = rbv.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);

            const uint white = 0xFFFFFFFFu;
            const uint black = 0xFF000000u;
            Assert.That(buffer![0], Is.EqualTo(black));
            Assert.That(buffer[1], Is.EqualTo(white));
            Assert.That(buffer[2], Is.EqualTo(black));
            Assert.That(buffer[3], Is.EqualTo(white));
        }

        [Test]
        public void GetDisplayBuffer_8bit_DirectPaletteLookup()
        {
            RBV rbv = CreateRbv();
            rbv.InitializeDisplay();

            rbv.WriteByte(Base + 0x00u, 42);
            rbv.WriteByte(Base + 0x04u, 0xFF);
            rbv.WriteByte(Base + 0x04u, 0x00);
            rbv.WriteByte(Base + 0x04u, 0x00);

            rbv.WriteByte(Base + 0x00u, 99);
            rbv.WriteByte(Base + 0x04u, 0x00);
            rbv.WriteByte(Base + 0x04u, 0xFF);
            rbv.WriteByte(Base + 0x04u, 0x00);

            WriteVia(rbv, 0x10, 0x03); // 8 bpp

            byte[] vram = new byte[640 * 480];
            vram[0] = 42;
            vram[1] = 99;
            rbv.SetVRAM(vram, vram.Length);

            uint[]? buffer = rbv.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer![0], Is.EqualTo(0xFFFF0000u));
            Assert.That(buffer[1], Is.EqualTo(0xFF00FF00u));
        }

        // ── NuBus overlay ───────────────────────────────────────────────────

        [Test]
        public void PortB_Bit7_TogglesNuBusOverlay()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.NuBusOverlay, Is.False);
            WriteVia(rbv, 0x00, 0x88); // bit 7 set (overlay enable) + an arbitrary low bit
            Assert.That(rbv.NuBusOverlay, Is.True);
            WriteVia(rbv, 0x00, 0x08); // bit 7 cleared
            Assert.That(rbv.NuBusOverlay, Is.False);
        }

        // ── AIV3 IIci POST quirk ────────────────────────────────────────────

        [Test]
        public void Aiv3_Write_0xFF_MapsTo_0x1F_PerIIciPostQuirk()
        {
            RBV rbv = CreateRbv();
            WriteVia(rbv, 0x13, 0xFF);
            // ReadByte masks 0x12/0x13 with 0x7F so we read 0x1F & 0x7F = 0x1F.
            Assert.That(ReadVia(rbv, 0x13), Is.EqualTo((byte)0x1F));
        }

        // ── IChip metadata ──────────────────────────────────────────────────

        [Test]
        public void ChipAttribute_Metadata_IsDiscoverable()
        {
            RBV rbv = CreateRbv();
            ChipAttribute[] attrs = (ChipAttribute[])typeof(RBV).GetCustomAttributes(typeof(ChipAttribute), inherit: false);
            Assert.That(attrs.Length, Is.EqualTo(1));
            Assert.That(attrs[0].Manufacturer, Is.EqualTo("Apple"));
            Assert.That(attrs[0].PartNumber, Is.EqualTo("344S0064"));
            Assert.That(rbv.ChipType, Is.EqualTo("RBV"));
        }

        // ── MachineBuilder integration ──────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadsRouteToChip()
        {
            RBV rbv = new RBV(Base, End - Base + 1, "RBV-MB");
            rbv.Reset();

            SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rbv);

            // Write and read back the BT478 address register through the bus.
            bus.WriteMemory(Base + 0x00u, 0x77);
            Assert.That(bus.ReadMemory(Base + 0x00u), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_DrivesFullPaletteRoundTripThroughBus()
        {
            RBV rbv = new RBV(Base, End - Base + 1, "RBV-MB");
            rbv.Reset();

            SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rbv);

            bus.WriteMemory(Base + 0x00u, 0x20);
            bus.WriteMemory(Base + 0x04u, 0x12);
            bus.WriteMemory(Base + 0x04u, 0x34);
            bus.WriteMemory(Base + 0x04u, 0x56);

            Assert.That(rbv.GetPaletteColor(0x20), Is.EqualTo(0xFF123456u));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_VblTickFiresAfterEnoughClocks()
        {
            RBV rbv = new RBV(Base, End - Base + 1, "RBV-MB");
            rbv.Reset();

            SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rbv);

            int ticks = 0;
            // 60.15 Hz VBL tick now flows through DisplayChipBase.OnVsync; count only
            // the rising edge (active==true) so this stays one count per VBL frame.
            rbv.OnVsync += active => { if (active) ticks++; };

            for (int i = 0; i < 20000; i++) rbv.Tick();
            Assert.That(ticks, Is.EqualTo(1));
        }

        // ── Chip browser metadata (retrocore-chip-cli-decoration) ───────────

        [Test]
        public void ChipRegisterMap_DeclaresTwoRegions_RamdacStride4_AndPseudoViaAt0x2000()
        {
            object[] attrs = typeof(RBV).GetCustomAttributes(typeof(ChipRegisterMapAttribute), false);
            Assert.That(attrs.Length, Is.EqualTo(2), "RBV declares two register banks");

            ChipRegisterMapAttribute ramdac = null!, via = null!;
            for (int i = 0; i < attrs.Length; i++)
            {
                ChipRegisterMapAttribute a = (ChipRegisterMapAttribute)attrs[i];
                if (a.RegisterEnum == typeof(RbvRamdacRegister)) ramdac = a;
                if (a.RegisterEnum == typeof(RbvPseudoViaRegister)) via = a;
            }
            Assert.That(ramdac, Is.Not.Null, "RAMDAC region present");
            Assert.That(ramdac.Stride, Is.EqualTo(4), "RAMDAC is 4-byte stride");
            Assert.That(via, Is.Not.Null, "pseudo-VIA region present");
            Assert.That(via.BaseOffset, Is.EqualTo(0x2000), "pseudo-VIA bank is based at 0x2000");
        }

        [Test]
        public void Peek_RamdacPaletteData_DoesNotAdvanceRgb_ButLiveReadDoes()
        {
            RBV rbv = CreateRbv();

            // Program palette entry 0 = R:0x11 G:0x22 B:0x33 via the address+data regs.
            rbv.WriteByte(Base + 0x00, 0x00);   // address = 0, rgb index = 0
            rbv.WriteByte(Base + 0x04, 0x11);   // R
            rbv.WriteByte(Base + 0x04, 0x22);   // G
            rbv.WriteByte(Base + 0x04, 0x33);   // B (wraps, address -> 1)

            rbv.WriteByte(Base + 0x00, 0x00);   // re-select address 0, rgb index = 0

            // Peek the palette-data register repeatedly — must stay on R (no advance).
            Assert.That(rbv.PeekByte(Base + 0x04), Is.EqualTo((byte)0x11), "peek returns R");
            Assert.That(rbv.PeekByte(Base + 0x04), Is.EqualTo((byte)0x11), "repeated peek must NOT advance to G");

            // A live read advances R -> G.
            Assert.That(rbv.ReadByte(Base + 0x04), Is.EqualTo((byte)0x11), "live read returns R");
            Assert.That(rbv.PeekByte(Base + 0x04), Is.EqualTo((byte)0x22), "after live read, peek now sees G");
        }

        /// <summary>
        /// A debugger holds the chip as an <see cref="IMemoryDevice"/>. Its look at the palette data must not take
        /// the colour the program is to read next.
        /// </summary>
        [Test]
        public void ALookThroughIMemoryDevice_DoesNotMoveThePaletteColour()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(Base + 0x00, 0x00);
            rbv.WriteByte(Base + 0x04, 0x11);   // R
            rbv.WriteByte(Base + 0x04, 0x22);   // G
            rbv.WriteByte(Base + 0x04, 0x33);   // B
            rbv.WriteByte(Base + 0x00, 0x00);
            IMemoryDevice device = rbv;

            device.PeekByte(Base + 0x04);

            Assert.That(rbv.ReadByte(Base + 0x04), Is.EqualTo((byte)0x11), "the program still gets R first");
        }
    }
}
