//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Apple.Video;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Reference cross-validation tests for the Mac IIci / IIsi RBV (RAM-Based Video)
    /// pseudo-VIA register block.
    /// </summary>
    /// <remarks>
    /// Every assertion in this fixture is the behaviour the reference code
    /// produces, with file:line citations to:
    ///   - the reference pseudo-VIA core    (the pseudo-VIA register model)
    ///   - the reference RBV wrapper        (the RBV wrapper)
    ///
    /// This is a NEW, reference-focused fixture; it deliberately does NOT duplicate the
    /// behavioural coverage already in <see cref="RBVTests"/>. It pins the precise
    /// register-decode quirks that the IIci ROM POST depends on:
    ///   - IER bit-7-reads-0 on low-offset regs 0x12 / 0x13   (pseudovia.cpp:208-212)
    ///   - the 0xFF -> 0x1F write quirk on reg 0x13           (pseudovia.cpp:299-300)
    ///   - high-offset IER (reg 14) reads raw _ier            (pseudovia.cpp:232-234)
    ///   - IFR W1S/W1C on reg 0x03                            (pseudovia.cpp:263-274)
    ///   - high-offset IFR (reg 13) write-with-bit7 -> recalc (pseudovia.cpp:327-333)
    ///   - slot-IRQ VBL bit 0x40, clear by writing 0x40 / 0x02(pseudovia.cpp:79-92,258-260; rbv.cpp:59)
    ///   - video-config read overlays montype (mask 0x38)     (pseudovia.cpp:202-206; rbv.cpp:176-184)
    ///   - Port B (0x00) / config (0x01) read unbound -> 0    (pseudovia.cpp:192-200; rbv.cpp:64-67)
    ///   - high-offset (offset>>9) vs low-offset (<0x100)     (pseudovia.cpp:188,219-221)
    ///
    /// If our RBV fails an assertion here, the assertion is correct and our RBV has
    /// a bug — do NOT weaken the test.
    /// </remarks>
    [TestFixture]
    public class RbvPseudoViaValidationTests
    {
        // Same base the existing RBVTests uses, so address decode is exercised identically.
        private const uint Base = 0x50024000u;
        private const uint End = Base + 0x3FFFu;
        private const uint ViaBase = Base + 0x2000u;

        // High-offset aliases: the pseudo-VIA decodes 0x100+ as register = (offset >> 9).
        //   reg 1  -> Port A : offset 0x0200 (0x0200 >> 9 == 1)
        //   reg 13 -> IFR    : offset 0x1A00 (0x1A00 >> 9 == 13)
        //   reg 14 -> IER    : offset 0x1C00 (0x1C00 >> 9 == 14)
        private const uint PortAHighOffset = ViaBase + 0x0200u;
        private const uint IfrHighOffset = ViaBase + 0x1A00u;
        private const uint IerHighOffset = ViaBase + 0x1C00u;

        private static RBV CreateRbv(byte monitorType = 6)
        {
            // RBV is now a DisplayChipBase (MemoryBase-derived): the address window is
            // established by the (startAddress, length) constructor, so the separate
            // SetAddressRange() call the old ChipBase-derived RBV needed is gone.
            RBV rbv = new RBV(Base, End - Base + 1, "RBV-Validate", monitorType);
            rbv.Reset();
            return rbv;
        }

        private static byte ReadVia(RBV rbv, byte reg) => rbv.ReadByte(ViaBase + reg);
        private static void WriteVia(RBV rbv, byte reg, byte value) => rbv.WriteByte(ViaBase + reg, value);

        // ════════════════════════════════════════════════════════════════════
        //  pseudo-VIA IER — low-offset bit-7-reads-0 + the 0xFF->0x1F quirk
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// pseudovia.cpp:208-212 — "bit 7 of these registers always reads as 0 on
        /// pseudo-VIAs": <c>if ((offset == 0x12) || (offset == 0x13)) data &amp;= ~0x80;</c>.
        /// Write 0xFF (W1S of all low 7 bits) to slot-IER 0x12 and confirm the read
        /// strips bit 7.
        /// </summary>
        [Test]
        public void Ier_SlotEnable_0x12_Read_ClearsBit7()
        {
            RBV rbv = CreateRbv();
            // W1S: bit7 set means "1 bits set". 0xFF sets bits 0-6 of reg 0x12.
            // (pseudovia.cpp:282-291 — case 0x12 W1S/W1C.)
            WriteVia(rbv, 0x12, 0xFF);
            byte read = ReadVia(rbv, 0x12);
            Assert.That(read & 0x80, Is.EqualTo(0), "reg 0x12 read must clear bit 7 (pseudovia.cpp:209-211)");
            Assert.That(read, Is.EqualTo((byte)0x7F), "low 7 bits all set, bit 7 masked off");
        }

        /// <summary>
        /// pseudovia.cpp:208-212 — same bit-7-reads-0 rule applies to reg 0x13 (AIV3 IER).
        /// Here we set only a non-0xFF pattern so the special 0xFF case does not interfere.
        /// </summary>
        [Test]
        public void Ier_Aiv3_0x13_Read_ClearsBit7()
        {
            RBV rbv = CreateRbv();
            // W1S 0x9B -> stores 0x1B in reg 0x13 (0x9B & 0x7F). (pseudovia.cpp:294-297)
            WriteVia(rbv, 0x13, 0x9B);
            byte read = ReadVia(rbv, 0x13);
            Assert.That(read & 0x80, Is.EqualTo(0), "reg 0x13 read must clear bit 7 (pseudovia.cpp:209-211)");
            Assert.That(read, Is.EqualTo((byte)0x1B), "stored low 7 bits read back, bit 7 masked");
        }

        /// <summary>
        /// pseudovia.cpp:299-300 — the IIci-POST 0xFF->0x1F quirk on reg 0x13:
        /// <c>if (data == 0xff) m_pseudovia_regs[offset] = 0x1f;</c>. After writing
        /// 0xFF the register reads back 0x1F (already &lt; 0x80, so the bit-7 mask is a no-op).
        /// </summary>
        [Test]
        public void Ier_Aiv3_0x13_Write0xFF_MapsTo0x1F()
        {
            RBV rbv = CreateRbv();
            WriteVia(rbv, 0x13, 0xFF);
            Assert.That(ReadVia(rbv, 0x13), Is.EqualTo((byte)0x1F),
                "IIci ROM POST demands 0xFF -> 0x1F on reg 0x13 (pseudovia.cpp:299-300)");
        }

        /// <summary>
        /// pseudovia.cpp:232-234 — the HIGH-offset IER (register 14, offset>>9) read
        /// returns the raw <c>m_pseudovia_ier</c> with NO bit-7 masking (unlike the
        /// low-offset 0x12/0x13). Drive _ier to a value whose bit 7 would have been
        /// stripped on the low path and confirm the high path returns it intact for
        /// every bit the W1S could set (bits 0-6).
        /// </summary>
        [Test]
        public void Ier_HighOffset_Reg14_ReturnsRawIer_NoBit7Mask()
        {
            RBV rbv = CreateRbv();
            // The IER backing store only ever holds the low 7 bits (W1S writes data & 0x7f,
            // pseudovia.cpp:336-343), so the strongest "raw" value we can establish is 0x7F.
            // The point of this test vs the low-offset path: the high read does NOT apply
            // the `data &= ~0x80` mask, it returns the byte verbatim.
            rbv.WriteByte(IerHighOffset, 0xFF); // W1S all low 7 bits -> _ier = 0x7F
            Assert.That(rbv.ReadByte(IerHighOffset), Is.EqualTo((byte)0x7F),
                "high-offset IER returns raw _ier (pseudovia.cpp:232-234)");
        }

        // ════════════════════════════════════════════════════════════════════
        //  pseudo-VIA IFR — W1S/W1C on reg 0x03 + high-offset reg 13
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// pseudovia.cpp:263-274 — reg 0x03 is the IFR acknowledge register.
        /// bit7 set  => "1 bits write 1s" (W1S): regs[3] |= data &amp; 0x7f, ifr |= data &amp; 0x7f.
        /// bit7 clear => "1 bits write 0s" (W1C): regs[3] &amp;= ~(data &amp; 0x7f), ifr &amp;= ~(data &amp; 0x7f).
        /// </summary>
        [Test]
        public void Ifr_Reg0x03_W1S_Then_W1C_OnBit4_Ack()
        {
            RBV rbv = CreateRbv();
            // Open IER bit 4 so the master-IRQ recalc has a defined gate (not under test here).
            rbv.WriteByte(IerHighOffset, 0x90); // W1S IER bit 4

            // W1S: bit7 + bit4 -> set ASC flag in IFR. (pseudovia.cpp:264-268)
            WriteVia(rbv, 0x03, 0x90);
            Assert.That(ReadVia(rbv, 0x03) & 0x10, Is.Not.EqualTo(0), "W1S set IFR bit 4 (pseudovia.cpp:266)");

            // W1C: bit7 clear + bit4 -> clear ASC flag. (pseudovia.cpp:270-272)
            WriteVia(rbv, 0x03, 0x10);
            Assert.That(ReadVia(rbv, 0x03) & 0x10, Is.EqualTo(0), "W1C cleared IFR bit 4 (pseudovia.cpp:271)");
        }

        /// <summary>
        /// pseudovia.cpp:159-183 — pseudovia_recalc_irqs(): when (regs[3] &amp; ier &amp; 0x1b)
        /// is non-zero the device asserts IRQ and sets regs[3]/_ifr bit 7
        /// (<c>ifr | 0x80</c>); otherwise it clears IRQ. Drive an enabled IFR bit and
        /// confirm OnInterruptChanged fires true and the master bit appears in IFR.
        /// </summary>
        [Test]
        public void Ifr_RecalcIrqs_AssertsMasterAndDrivesCallback()
        {
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => asserted = s;

            rbv.WriteByte(IerHighOffset, 0x90);   // enable IER bit 4 (ASC)
            WriteVia(rbv, 0x03, 0x90);            // W1S IFR bit 4

            Assert.That(asserted, Is.True, "recalc must assert IRQ (pseudovia.cpp:172-178)");
            Assert.That(rbv.IFR & 0x80, Is.Not.EqualTo(0), "master bit 7 set in _ifr (pseudovia.cpp:174-175)");

            // Acknowledge by W1C of bit 4 -> recalc must clear the master IRQ.
            WriteVia(rbv, 0x03, 0x10);
            Assert.That(asserted, Is.False, "recalc clears IRQ when no enabled flag remains (pseudovia.cpp:181)");
        }

        /// <summary>
        /// pseudovia.cpp:327-333 — the HIGH-offset IFR (register 13, offset>>9) write
        /// path: when bit 7 is set <c>data = 0x7f;</c> then <c>pseudovia_recalc_irqs()</c>.
        /// The reference writes nothing back to regs[3]/_ifr on this path; the master IRQ is
        /// re-derived purely from regs[3] &amp; ier. So a high-offset IFR write with bit 7
        /// does NOT itself clear a latched, enabled flag — recalc re-asserts it.
        /// </summary>
        [Test]
        public void Ifr_HighOffset_Reg13_WriteBit7_RunsRecalc_DoesNotClearLatchedFlag()
        {
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => asserted = s;

            rbv.WriteByte(IerHighOffset, 0x90);   // enable IER bit 4
            WriteVia(rbv, 0x03, 0x90);            // latch IFR bit 4 -> master IRQ asserted
            Assert.That(asserted, Is.True, "precondition: master IRQ asserted");

            // High-offset IFR write with bit 7 set: the reference forces local data=0x7f and only
            // recalcs; it does not touch regs[3]. The enabled flag in regs[3] is still set,
            // so recalc must KEEP the IRQ asserted. (pseudovia.cpp:328-332)
            rbv.WriteByte(IfrHighOffset, 0xFF);
            Assert.That(asserted, Is.True,
                "high-offset IFR write only recalcs; latched enabled flag survives (pseudovia.cpp:328-332)");
        }

        /// <summary>
        /// pseudovia.cpp:228-229 — the HIGH-offset IFR (register 13) READ returns
        /// <c>m_pseudovia_ifr</c>. After a recalc that asserted the master IRQ, _ifr
        /// carries the 0x80 master bit, and the high-offset read exposes it.
        /// </summary>
        [Test]
        public void Ifr_HighOffset_Reg13_Read_ReturnsLatchedIfrWithMasterBit()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(IerHighOffset, 0x90);   // enable IER bit 4
            WriteVia(rbv, 0x03, 0x90);            // latch IFR bit 4 -> _ifr = 0x10 | 0x80

            byte ifrHigh = rbv.ReadByte(IfrHighOffset);
            Assert.That(ifrHigh & 0x80, Is.Not.EqualTo(0), "high IFR read carries master bit (pseudovia.cpp:228-229)");
            Assert.That(ifrHigh & 0x10, Is.Not.EqualTo(0), "high IFR read carries the ASC flag");
        }

        // ════════════════════════════════════════════════════════════════════
        //  Slot IRQ — VBL bit 0x40 set/clear, slot-enable gate (reg 0x12)
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// rbv.cpp:59 wires screen vblank to <c>slot_irq_w&lt;0x40&gt;</c>;
        /// pseudovia.cpp:79-92 slot_irq_w: state=true clears the mask bit in regs[2]
        /// (inverted logic — 0 = asserted). Our RBV asserts VBL on Tick() at the VBL
        /// interval; confirm the slot-status bit 0x40 goes to 0 (asserted).
        /// </summary>
        [Test]
        public void SlotIrq_Vbl_AssertedOnTick_ClearsStatusBit()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.Not.EqualTo(0), "VBL negated at reset (regs[2]=0x7f)");

            // 20000 ticks = one VBL interval (RBV.VblTickInterval). Drives slot_irq_w<0x40>(true).
            for (int i = 0; i < 20000; i++) rbv.Tick();

            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0),
                "VBL asserted => status bit 0x40 cleared (pseudovia.cpp:84 via slot_irq_w<0x40>)");
        }

        /// <summary>
        /// pseudovia.cpp:258-260 — writing reg 0x02 ORs in (data &amp; 0x40):
        /// <c>m_pseudovia_regs[2] |= (data &amp; 0x40);</c> then recalc. This is how the
        /// IIci ROM's Level-2 VBL handler acknowledges VBL: SET the bit back (negate).
        /// </summary>
        [Test]
        public void SlotIrq_Vbl_ClearedByWriting0x40_ToReg0x02()
        {
            RBV rbv = CreateRbv();
            bool state = false;
            rbv.OnInterruptChanged += s => state = s;

            rbv.WriteByte(IerHighOffset, 0x82); // enable IER any-slot bit 1
            WriteVia(rbv, 0x12, 0xC0);          // enable VBL slot bit (W1S bit7+bit6) in slot-IER

            for (int i = 0; i < 20000; i++) rbv.Tick();
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0), "VBL asserted after tick");
            Assert.That(state, Is.True, "VBL drives master IRQ via any-slot");

            // ROM ack: write 0x40 to reg 0x02 -> OR sets the bit -> negated. (pseudovia.cpp:259)
            WriteVia(rbv, 0x02, 0x40);
            Assert.That(rbv.SlotIRQStatus & 0x40, Is.EqualTo(0x40), "VBL negated after ack write");
            Assert.That(state, Is.False, "master IRQ cleared after VBL ack");
        }

        /// <summary>
        /// pseudovia.cpp:147-148 — slot IRQ gating: <c>slot_irqs = (~regs[2]) &amp; 0x78;
        /// slot_irqs &amp;= (regs[0x12] &amp; 0x78);</c>. With reg 0x12 (slot enable) at the
        /// reset value 0, an asserted VBL/slot is masked out of the "any slot" bit and
        /// no master IRQ fires even with IER any-slot enabled.
        /// </summary>
        [Test]
        public void SlotIrq_GatedByReg0x12_DisabledSlotDoesNotAssert()
        {
            RBV rbv = CreateRbv();
            bool asserted = false;
            rbv.OnInterruptChanged += s => { if (s) asserted = true; };

            rbv.WriteByte(IerHighOffset, 0x82); // IER any-slot enabled — only the 0x12 gate under test
            // reg 0x12 stays 0 (reset). Assert VBL via tick.
            for (int i = 0; i < 20000; i++) rbv.Tick();

            Assert.That(asserted, Is.False,
                "slot disabled in reg 0x12 masks the any-slot bit (pseudovia.cpp:147-148)");
        }

        // ════════════════════════════════════════════════════════════════════
        //  Video config (reg 0x10) — read overlays montype, non-sense bits survive
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// pseudovia.cpp:202-206 — reg 0x10 read: <c>data &amp;= ~0x38; data |= m_in_video_handler();</c>.
        /// rbv.cpp:176-179 via2_video_config_r returns <c>m_montype</c> (sense &lt;&lt; 3).
        /// So the non-sense bits (depth bits 2-0, disable bit 6) of the last-written
        /// config survive readback, and the sense bits (mask 0x38) are replaced by montype.
        /// Write 0x43 (depth 3 + disable) with montype 6 (stored 0x30):
        /// (0x43 &amp; ~0x38) | 0x30 = 0x43 | 0x30 = 0x73.
        /// </summary>
        [Test]
        public void VideoConfig_Reg0x10_Read_OverlaysMontype_NonSenseBitsSurvive()
        {
            RBV rbv = CreateRbv(6); // montype 6 -> stored 0x30
            WriteVia(rbv, 0x10, 0x43); // depth 3 (bits 2-0) + video disable (bit 6)
            byte read = ReadVia(rbv, 0x10);
            Assert.That(read, Is.EqualTo((byte)0x73),
                "(written & ~0x38) | montype: 0x43 sense-overlaid with 0x30 = 0x73 (pseudovia.cpp:202-206, rbv.cpp:178)");
        }

        /// <summary>
        /// rbv.cpp:181-184 via2_video_config_w stores the written byte; the depth/disable
        /// decode is driven from the write side. Confirms the write path still updates the
        /// RBV's depth + disable state (independent of the read overlay above).
        /// </summary>
        [Test]
        public void VideoConfig_Reg0x10_Write_DrivesDepthAndDisable()
        {
            RBV rbv = CreateRbv(6);
            WriteVia(rbv, 0x10, 0x43); // depth 3 (8bpp) + disable
            Assert.That(rbv.Depth, Is.EqualTo(RBV.ColorDepth.EightBit), "depth bits 2-0 = 3");
            Assert.That(rbv.VideoDisabled, Is.True, "disable bit 6 set");
        }

        /// <summary>
        /// pseudovia.cpp:202-206 + rbv.cpp:178 — with nothing written to 0x10 the read
        /// returns just the montype in the sense bits. montype 2 (12") -> stored 0x10;
        /// (0 &amp; ~0x38) | 0x10 = 0x10.
        /// </summary>
        [Test]
        public void VideoConfig_Reg0x10_Read_MontypeOnly_WhenConfigUnwritten()
        {
            RBV rbv12 = CreateRbv(2); // 12" RGB, stored montype 0x10
            Assert.That(ReadVia(rbv12, 0x10), Is.EqualTo((byte)0x10), "montype 2 -> 0x10 (rbv.cpp:178)");

            RBV rbv1 = CreateRbv(1); // 15" portrait, stored montype 0x08
            Assert.That(ReadVia(rbv1, 0x10), Is.EqualTo((byte)0x08), "montype 1 -> 0x08 (rbv.cpp:178)");
        }

        // ════════════════════════════════════════════════════════════════════
        //  Port B (0x00) / config (0x01) — unbound read handlers return 0 on IIci
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// rbv.cpp:64-67 device_add_mconfig binds ONLY readvideo/writevideo/irq on the
        /// pseudo-VIA; the Port-B (0x00) and config (0x01) read handlers are left
        /// UNBOUND. pseudovia.cpp:33-38 default-constructs <c>m_in_b_handler</c> /
        /// <c>m_in_config_handler</c> with a 0 return. pseudovia.cpp:192-200 therefore
        /// returns 0 for offset 0 and 1 regardless of any prior write.
        /// </summary>
        [Test]
        public void PortB_0x00_And_Config_0x01_Read_ReturnZeroOnIIci()
        {
            RBV rbv = CreateRbv();
            // Even after writing Port B (which only affects the NuBus overlay side-channel),
            // the READ must still return the unbound-handler value 0.
            WriteVia(rbv, 0x00, 0x55);
            Assert.That(ReadVia(rbv, 0x00), Is.EqualTo((byte)0x00),
                "Port B read uses unbound m_in_b_handler -> 0 (pseudovia.cpp:192-195, rbv.cpp:64-67)");
            Assert.That(ReadVia(rbv, 0x01), Is.EqualTo((byte)0x00),
                "config read uses unbound m_in_config_handler -> 0 (pseudovia.cpp:197-200, rbv.cpp:64-67)");
        }

        /// <summary>
        /// Port B (0x00) write bit 7 toggles the RBV NuBus overlay side-channel.
        /// (Our RBV exposes this via <c>NuBusOverlay</c>; the bit is the standard
        /// pseudo-VIA Port B bit 7 the IIci ROM uses to gate the boot ROM overlay.)
        /// </summary>
        [Test]
        public void PortB_0x00_Bit7_Write_TogglesNuBusOverlay()
        {
            RBV rbv = CreateRbv();
            Assert.That(rbv.NuBusOverlay, Is.False, "overlay off after reset");

            WriteVia(rbv, 0x00, 0x80); // bit 7 set
            Assert.That(rbv.NuBusOverlay, Is.True, "bit 7 set enables overlay");

            WriteVia(rbv, 0x00, 0x00); // bit 7 clear
            Assert.That(rbv.NuBusOverlay, Is.False, "bit 7 clear disables overlay");
        }

        // ════════════════════════════════════════════════════════════════════
        //  Address decode — high-offset (offset>>9) vs low-offset (<0x100)
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// pseudovia.cpp:188 — the decode split: <c>if (offset &lt; 0x100)</c> hits the
        /// 256-entry register file; otherwise pseudovia.cpp:219-221 does
        /// <c>offset &gt;&gt;= 9</c> and switches on the high register number.
        /// Confirm the SAME logical IER lives behind BOTH the low-offset 0x12 path
        /// (slot IER backing store) and the high-offset reg-14 path (the 6522 IER),
        /// and that they are DISTINCT registers (writing one does not change the other).
        /// </summary>
        [Test]
        public void Decode_HighOffset_Reg14_Ier_IsDistinctFrom_LowOffset_0x12()
        {
            RBV rbv = CreateRbv();

            // Write the high-offset 6522 IER (reg 14).
            rbv.WriteByte(IerHighOffset, 0x83); // W1S bits 0,1 -> _ier = 0x03
            Assert.That(rbv.ReadByte(IerHighOffset), Is.EqualTo((byte)0x03), "high IER set");

            // The low-offset slot-IER (reg 0x12) is a SEPARATE register; still 0.
            Assert.That(ReadVia(rbv, 0x12), Is.EqualTo((byte)0x00),
                "low-offset 0x12 untouched by high-offset IER write (separate regs, pseudovia.cpp:282 vs 335)");

            // Now write low-offset 0x12 and confirm the high IER did not change.
            WriteVia(rbv, 0x12, 0xC0); // W1S bit6 -> reg[0x12]=0x40
            Assert.That(ReadVia(rbv, 0x12), Is.EqualTo((byte)0x40), "low slot-IER set");
            Assert.That(rbv.ReadByte(IerHighOffset), Is.EqualTo((byte)0x03), "high IER unchanged");
        }

        /// <summary>
        /// pseudovia.cpp:223-225 — the high-offset Port A (register 1, offset>>9==1)
        /// read goes through <c>m_in_a_handler</c>, which rbv.cpp never binds, so it
        /// returns 0. Confirms our high-offset reg-1 read path returns 0 and the write
        /// path is a harmless no-op (does not bleed into the low register file).
        /// </summary>
        [Test]
        public void Decode_HighOffset_Reg1_PortA_ReadsZero_WriteIsNoOp()
        {
            RBV rbv = CreateRbv();
            rbv.WriteByte(PortAHighOffset, 0xAB); // Port A write -> unbound handler, no-op
            Assert.That(rbv.ReadByte(PortAHighOffset), Is.EqualTo((byte)0x00),
                "Port A read uses unbound handler -> 0 (pseudovia.cpp:223-225)");

            // The low-offset registers that share the same byte index must be unaffected:
            // PortAHighOffset low byte is 0x00, but the high path must NOT write _regs[0x00].
            Assert.That(rbv.NuBusOverlay, Is.False, "high Port A write must not touch low Port B / overlay");
        }
    }
}
