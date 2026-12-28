//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Deep validation of the MOS 6522 VIA INTERRUPT subsystem (IFR register 13 +
    /// IER register 14), checked against the Rockwell R6522 data sheet
    /// (Document 29000 D47, Rev 1, Oct 1978) and MAME's
    /// <c>src/devices/machine/6522via.cpp</c>.
    ///
    /// Authoritative bit layout (matches both our <see cref="IrqFlags"/> enum and
    /// MAME's INT_* constants in 6522via.cpp:90-97):
    ///   bit0 = CA2 (0x01), bit1 = CA1 (0x02), bit2 = SR (0x04), bit3 = CB2 (0x08),
    ///   bit4 = CB1 (0x10), bit5 = T2 (0x20), bit6 = T1 (0x40), bit7 = IRQ/ANY (0x80).
    ///
    /// Canonical interrupt semantics asserted here:
    ///   * IER write: bit7=1 SETS the named enable bits, bit7=0 CLEARS them; bit7
    ///     itself is never stored (MAME 6522via.cpp:1052-1063).
    ///   * IER read: returns enables in bits 0-6 with bit7 ALWAYS 1
    ///     (MAME 6522via.cpp:807-809 `val = m_ier | 0x80`).
    ///   * IFR read: a source bit is set when its event occurred; bit7 reads 1 iff
    ///     (IFR &amp; IER &amp; 0x7F) != 0 (MAME output_irq 6522via.cpp:365-385).
    ///   * IFR write: writing 1 to a bit CLEARS that flag (write-1-to-clear); bit7
    ///     in written data is masked off — it cannot be written
    ///     (MAME 6522via.cpp:1065-1068 `clear_int(data &amp; 0x7f)`).
    ///   * The IRQ line (OnInterruptChanged) asserts only when an ENABLED flag is
    ///     pending (MAME output_irq).
    ///
    /// The chip is mapped at base 0x0000 with a 16-byte window so register offsets
    /// equal the absolute address (same convention as MOS6522VIATests).
    /// </summary>
    [TestFixture]
    public class MOS6522InterruptValidationTests
    {
        // Register offsets (low 4 bits of the bus address).
        private const uint RB = 0x0;
        private const uint RA = 0x1;
        private const uint DDRB = 0x2;
        private const uint DDRA = 0x3;
        private const uint T1CL = 0x4;
        private const uint T1CH = 0x5;
        private const uint T1LL = 0x6;
        private const uint T1LH = 0x7;
        private const uint T2CL = 0x8;
        private const uint T2CH = 0x9;
        private const uint SR = 0xA;
        private const uint ACR = 0xB;
        private const uint PCR = 0xC;
        private const uint IFR = 0xD;
        private const uint IER = 0xE;
        private const uint RA_ALT = 0xF;

        // Bit values for the seven interrupt sources + the IRQ status bit.
        private const byte BIT_CA2 = 0x01;
        private const byte BIT_CA1 = 0x02;
        private const byte BIT_SR = 0x04;
        private const byte BIT_CB2 = 0x08;
        private const byte BIT_CB1 = 0x10;
        private const byte BIT_T2 = 0x20;
        private const byte BIT_T1 = 0x40;
        private const byte BIT_IRQ = 0x80;

        // IER write helper bits: bit7 set → "set the named bits", clear → "clear them".
        private const byte IER_SET = 0x80;

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-irq-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        // ─────────────────────────────────────────────────────────────────────
        // IER write — bit7 set/clear semantics
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// IER write with bit7=1 ORs the named bits into the enable register
        /// (MAME 6522via.cpp:1055 `m_ier |= data &amp; 0x7f`).
        /// </summary>
        [Test]
        public void IER_WriteBit7Set_SetsNamedEnableBits()
        {
            MOS6522VIA via = NewChip();

            via.WriteByte(IER, (byte)(IER_SET | BIT_T1 | BIT_CA1));

            byte ier = via.ReadByte(IER);
            // Read returns enables in bits 0-6 (bit7 always 1, asserted separately below).
            Assert.That((byte)(ier & 0x7F), Is.EqualTo((byte)(BIT_T1 | BIT_CA1)));
        }

        /// <summary>
        /// A second IER write with bit7=1 is additive — it ORs new bits in without
        /// disturbing previously-enabled sources.
        /// </summary>
        [Test]
        public void IER_WriteBit7Set_IsAdditive()
        {
            MOS6522VIA via = NewChip();

            via.WriteByte(IER, (byte)(IER_SET | BIT_T1));
            via.WriteByte(IER, (byte)(IER_SET | BIT_CB1));

            byte ier = via.ReadByte(IER);
            Assert.That((byte)(ier & 0x7F), Is.EqualTo((byte)(BIT_T1 | BIT_CB1)));
        }

        /// <summary>
        /// IER write with bit7=0 clears exactly the named bits, leaving others set
        /// (MAME 6522via.cpp:1059 `m_ier &amp;= ~(data &amp; 0x7f)`).
        /// </summary>
        [Test]
        public void IER_WriteBit7Clear_ClearsOnlyNamedBits()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | BIT_T1 | BIT_T2 | BIT_CB1));

            // Clear only T2 (bit7 = 0 in the written data).
            via.WriteByte(IER, BIT_T2);

            byte ier = via.ReadByte(IER);
            Assert.That((byte)(ier & 0x7F), Is.EqualTo((byte)(BIT_T1 | BIT_CB1)));
        }

        /// <summary>
        /// Bit7 of the IER value written is a command bit only and must never be
        /// stored in the enable register. We verify this indirectly: writing 0x80
        /// with bit7 set but no source bits enables nothing, so a pending+otherwise
        /// matching flag must NOT assert IRQ.
        /// </summary>
        [Test]
        public void IER_Bit7_NotStoredAsEnable()
        {
            MOS6522VIA via = NewChip();
            bool asserted = false;
            via.OnInterruptChanged += s => asserted = s;

            // Write IER = 0x80 → set bit7, but no source bits → IER stays 0.
            via.WriteByte(IER, 0x80);
            // Raise a Timer1 flag via the IFR-less path: trigger then read.
            via.TriggerIrq(IrqFlags.Timer1);

            byte ier = via.ReadByte(IER);
            Assert.That((byte)(ier & 0x7F), Is.EqualTo((byte)0x00), "No enable bit must be stored");
            Assert.That(asserted, Is.False, "IRQ must stay low: Timer1 is not enabled");
        }

        // ─────────────────────────────────────────────────────────────────────
        // IER read — bit7 always 1
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// IER read after reset returns 0x80: no enables set, but bit7 reads 1
        /// (MAME 6522via.cpp:808 `val = m_ier | 0x80`).
        /// </summary>
        [Test]
        public void IER_Read_AfterReset_Bit7SetRestZero()
        {
            MOS6522VIA via = NewChip();

            byte ier = via.ReadByte(IER);

            Assert.That(ier, Is.EqualTo((byte)0x80));
        }

        /// <summary>
        /// IER read always has bit7 = 1 regardless of which sources are enabled.
        /// </summary>
        [Test]
        public void IER_Read_Bit7AlwaysOne()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | BIT_SR | BIT_CB2));

            byte ier = via.ReadByte(IER);

            Assert.That((byte)(ier & 0x80), Is.EqualTo((byte)0x80), "IER bit7 must always read 1");
            Assert.That((byte)(ier & 0x7F), Is.EqualTo((byte)(BIT_SR | BIT_CB2)));
        }

        // ─────────────────────────────────────────────────────────────────────
        // IFR read — source bits + bit7 = (IFR & IER) != 0
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// IFR read after reset is 0x00 (no flags, no IRQ).
        /// </summary>
        [Test]
        public void IFR_Read_AfterReset_Zero()
        {
            MOS6522VIA via = NewChip();
            Assert.That(via.ReadByte(IFR), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// A pending flag whose source is NOT enabled in IER shows in bits 0-6 but
        /// does NOT set bit7 (MAME output_irq: bit7 = `m_ier &amp; m_ifr &amp; 0x7f`).
        /// </summary>
        [Test]
        public void IFR_Read_PendingButDisabled_Bit7Clear()
        {
            MOS6522VIA via = NewChip();
            // IER left at 0 (T1 disabled). Raise a Timer1 flag.
            via.TriggerIrq(IrqFlags.Timer1);

            byte ifr = via.ReadByte(IFR);

            Assert.That((byte)(ifr & BIT_T1), Is.EqualTo(BIT_T1), "T1 source flag must be visible");
            Assert.That((byte)(ifr & BIT_IRQ), Is.EqualTo((byte)0x00), "bit7 must be clear: T1 not enabled");
        }

        /// <summary>
        /// A pending flag whose source IS enabled in IER sets bit7 on IFR read.
        /// </summary>
        [Test]
        public void IFR_Read_PendingAndEnabled_Bit7Set()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | BIT_T1));
            via.TriggerIrq(IrqFlags.Timer1);

            byte ifr = via.ReadByte(IFR);

            Assert.That((byte)(ifr & BIT_T1), Is.EqualTo(BIT_T1));
            Assert.That((byte)(ifr & BIT_IRQ), Is.EqualTo(BIT_IRQ), "bit7 must set: enabled flag pending");
        }

        /// <summary>
        /// Enabling a source AFTER its flag is already pending must immediately make
        /// bit7 read 1 (bit7 is a live AND of IFR &amp; IER, not latched at set time).
        /// </summary>
        [Test]
        public void IFR_Bit7_TracksLateEnable()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);     // flag pending, disabled
            byte before = via.ReadByte(IFR);
            Assert.That((byte)(before & BIT_IRQ), Is.EqualTo((byte)0x00));

            via.WriteByte(IER, (byte)(IER_SET | BIT_T1)); // now enable

            byte after = via.ReadByte(IFR);
            Assert.That((byte)(after & BIT_IRQ), Is.EqualTo(BIT_IRQ), "bit7 must follow live IFR&IER");
        }

        // ─────────────────────────────────────────────────────────────────────
        // IFR write — write-1-to-clear; bit7 cannot be written
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Writing 1 to an IFR bit CLEARS that flag (write-1-to-clear); writing 0
        /// leaves it alone (MAME 6522via.cpp:1067 `clear_int(data &amp; 0x7f)`).
        /// </summary>
        [Test]
        public void IFR_Write_OneClearsThatFlag_ZeroPreserves()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1 | IrqFlags.CB1);

            // Clear only T1; CB1 written as 0 must survive.
            via.WriteByte(IFR, BIT_T1);

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_T1), Is.EqualTo((byte)0x00), "T1 must be cleared");
            Assert.That((byte)(ifr & BIT_CB1), Is.EqualTo(BIT_CB1), "CB1 (written 0) must survive");
        }

        /// <summary>
        /// IFR bit7 is not a flag and cannot be cleared by writing 1 to it; it is
        /// cleared only by clearing all pending enabled flags. Datasheet IrqFlags
        /// XML doc + MAME masks bit7 out before clear_int.
        /// </summary>
        [Test]
        public void IFR_Write_Bit7_DoesNotClearIrqWhileEnabledFlagPending()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | BIT_T1));
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((byte)(via.ReadByte(IFR) & BIT_IRQ), Is.EqualTo(BIT_IRQ));

            // Attempt to clear bit7 directly by writing 0x80 (no source bits).
            via.WriteByte(IFR, 0x80);

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_T1), Is.EqualTo(BIT_T1), "T1 flag must remain (0x80 has no T1 bit)");
            Assert.That((byte)(ifr & BIT_IRQ), Is.EqualTo(BIT_IRQ), "bit7 must remain: enabled flag still pending");
        }

        /// <summary>
        /// Clearing the last pending enabled flag drops bit7 (IRQ) to 0.
        /// </summary>
        [Test]
        public void IFR_Write_ClearingLastEnabledFlag_DropsBit7()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | BIT_T1));
            via.TriggerIrq(IrqFlags.Timer1);

            via.WriteByte(IFR, BIT_T1); // write-1-to-clear T1

            byte ifr = via.ReadByte(IFR);
            Assert.That(ifr, Is.EqualTo((byte)0x00), "IFR fully clear → bit7 = 0");
        }

        // ─────────────────────────────────────────────────────────────────────
        // IRQ line (OnInterruptChanged) — asserts only on enabled pending flag
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A pending flag with its source disabled must NOT assert the IRQ line.
        /// </summary>
        [Test]
        public void Irq_DisabledFlag_DoesNotAssertLine()
        {
            MOS6522VIA via = NewChip();
            int assertCount = 0;
            via.OnInterruptChanged += s => { if (s) assertCount++; };

            via.TriggerIrq(IrqFlags.CA1); // CA1 not enabled in IER

            Assert.That(assertCount, Is.EqualTo(0), "IRQ must not assert for a disabled source");
        }

        /// <summary>
        /// Enabling a source that already has a pending flag must assert the IRQ
        /// line via OnInterruptChanged (MAME output_irq is called from IER write).
        /// </summary>
        [Test]
        public void Irq_EnablingPendingSource_AssertsLine()
        {
            MOS6522VIA via = NewChip();
            bool? lastState = null;
            via.OnInterruptChanged += s => lastState = s;

            via.TriggerIrq(IrqFlags.CA1);                  // pending, disabled → no edge
            Assert.That(lastState, Is.Null, "no IRQ edge while disabled");

            via.WriteByte(IER, (byte)(IER_SET | BIT_CA1)); // enable → IRQ asserts

            Assert.That(lastState, Is.True, "enabling a pending source must assert IRQ");
        }

        /// <summary>
        /// Disabling the only enabled pending source releases the IRQ line.
        /// </summary>
        [Test]
        public void Irq_DisablingActiveSource_ReleasesLine()
        {
            MOS6522VIA via = NewChip();
            bool? lastState = null;
            via.OnInterruptChanged += s => lastState = s;

            via.WriteByte(IER, (byte)(IER_SET | BIT_T1));
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That(lastState, Is.True, "IRQ asserted while enabled+pending");

            // Disable Timer1 (bit7 = 0 → clear).
            via.WriteByte(IER, BIT_T1);

            Assert.That(lastState, Is.False, "disabling the only active source must release IRQ");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Each of the 7 sources sets the right IFR bit
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// CA1 active edge sets IFR.CA1 (bit1). PCR=0 → negative-edge active.
        /// </summary>
        [Test]
        public void Source_CA1_ActiveEdge_SetsBit1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);   // CA1 active edge = negative
            via.SetCa1(true);           // establish high
            via.SetCa1(false);          // falling edge = active

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_CA1), Is.EqualTo(BIT_CA1));
        }

        /// <summary>
        /// CA2 active edge (input mode) sets IFR.CA2 (bit0). PCR bits 3:1 = 010
        /// (PCR=0x04) → CA2 input, positive-edge active, non-independent.
        /// </summary>
        [Test]
        public void Source_CA2_ActiveEdge_SetsBit0()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x04);   // CA2 input, positive edge
            via.SetCa2Input(false);     // establish low
            via.SetCa2Input(true);      // rising edge = active

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_CA2), Is.EqualTo(BIT_CA2));
        }

        /// <summary>
        /// CB1 active edge sets IFR.CB1 (bit4). PCR=0 → negative-edge active.
        /// </summary>
        [Test]
        public void Source_CB1_ActiveEdge_SetsBit4()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);   // CB1 active edge = negative (PCR bit4=0)
            via.SetCb1(true);
            via.SetCb1(false);          // falling = active

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_CB1), Is.EqualTo(BIT_CB1));
        }

        /// <summary>
        /// CB2 active edge (input mode) sets IFR.CB2 (bit3). PCR bits 7:5 = 010
        /// (PCR=0x40) → CB2 input, positive-edge active, non-independent.
        /// </summary>
        [Test]
        public void Source_CB2_ActiveEdge_SetsBit3()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x40);   // CB2 input, positive edge
            via.SetCb2Input(false);
            via.SetCb2Input(true);      // rising = active

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_CB2), Is.EqualTo(BIT_CB2));
        }

        /// <summary>
        /// Timer 2 time-out sets IFR.T2 (bit5). One-shot mode (ACR bit5=0).
        /// </summary>
        [Test]
        public void Source_T2_Timeout_SetsBit5()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);   // T2 timed (one-shot) mode
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);  // start, count = 0x0002

            via.Tick();
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_T2), Is.EqualTo(BIT_T2));
        }

        /// <summary>
        /// Timer 1 time-out sets IFR.T1 (bit6). One-shot mode (ACR=0).
        /// </summary>
        [Test]
        public void Source_T1_Timeout_SetsBit6()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00);

            via.Tick();
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & BIT_T1), Is.EqualTo(BIT_T1));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Flag-clear side effects on register access (per datasheet)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Reading Port A (RA, reg 1) clears the CA1 IFR flag (datasheet: "Cleared
        /// by reading or writing ORA"; MAME CLR_PA_INT at 6522via.cpp:668).
        /// </summary>
        [Test]
        public void Clear_ReadPortA_ClearsCA1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCa1(true);
            via.SetCa1(false);          // set CA1 flag
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo(BIT_CA1));

            via.ReadByte(RA);           // read ORA/IRA clears CA1

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Writing Port A (RA) clears the CA1 IFR flag (datasheet: "reading or
        /// writing ORA"; MAME write path also calls CLR_PA_INT).
        /// </summary>
        [Test]
        public void Clear_WritePortA_ClearsCA1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCa1(true);
            via.SetCa1(false);
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo(BIT_CA1));

            via.WriteByte(RA, 0x00);    // write ORA clears CA1

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// RA_ALT (reg 15, "ORA no handshake") must NOT clear CA1/CA2 flags
        /// (datasheet operation summary: "ORA — No Effect on Handshake";
        /// MAME VIA_PANH path at 6522via.cpp:682 has no CLR_PA_INT).
        /// </summary>
        [Test]
        public void Clear_ReadPortA_NoHandshake_DoesNotClearCA1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCa1(true);
            via.SetCa1(false);
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo(BIT_CA1));

            via.ReadByte(RA_ALT);       // no-handshake read must NOT clear

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA1), Is.EqualTo(BIT_CA1),
                "RA_ALT must not clear CA1");
        }

        /// <summary>
        /// In CA2 independent-input mode (PCR bits 3:1 = 001, PCR=0x02) reading ORA
        /// clears CA1 but NOT CA2 (datasheet PCR table: "Reading or writing ORA
        /// does not clear the CA2 interrupt flag"; MAME CLR_PA_INT excludes CA2
        /// when CA2_IND_IRQ).
        /// </summary>
        [Test]
        public void Clear_ReadPortA_CA2Independent_DoesNotClearCA2()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x02);   // CA2 independent input, negative edge
            via.SetCa2Input(true);
            via.SetCa2Input(false);     // active negative edge → CA2 flag
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA2), Is.EqualTo(BIT_CA2));

            via.ReadByte(RA);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CA2), Is.EqualTo(BIT_CA2),
                "CA2 independent-input flag must survive an ORA read");
        }

        /// <summary>
        /// Reading Port B (RB, reg 0) clears the CB1 IFR flag (datasheet; MAME
        /// CLR_PB_INT at 6522via.cpp:650).
        /// </summary>
        [Test]
        public void Clear_ReadPortB_ClearsCB1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCb1(true);
            via.SetCb1(false);
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CB1), Is.EqualTo(BIT_CB1));

            via.ReadByte(RB);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CB1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Writing Port B (RB) clears the CB1 IFR flag.
        /// </summary>
        [Test]
        public void Clear_WritePortB_ClearsCB1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCb1(true);
            via.SetCb1(false);
            Assert.That((byte)(via.ReadByte(IFR) & BIT_CB1), Is.EqualTo(BIT_CB1));

            via.WriteByte(RB, 0x00);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_CB1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Reading T1C-L (reg 4) clears the Timer 1 IFR flag (datasheet "Reading
        /// the Timer 1 Registers: Read T1 low order counter / Reset T1 interrupt
        /// flag"; MAME clear_int(INT_T1) at 6522via.cpp:706).
        /// </summary>
        [Test]
        public void Clear_ReadT1CL_ClearsT1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00);
            via.Tick(); via.Tick(); via.Tick();
            via.Tick();
            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo(BIT_T1));

            via.ReadByte(T1CL);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Writing T1C-H (reg 5) clears the Timer 1 IFR flag (datasheet "Writing
        /// the Timer 1 Register: Write into high order counter ... Reset T1
        /// interrupt flag").
        /// </summary>
        [Test]
        public void Clear_WriteT1CH_ClearsT1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00);
            via.Tick(); via.Tick(); via.Tick();
            via.Tick();
            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo(BIT_T1));

            via.WriteByte(T1CH, 0x10);  // re-load/start → resets T1 flag

            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Writing T1L-H (reg 7) clears the Timer 1 IFR flag (datasheet "Write high
        /// order latch / Reset T1 interrupt flag", RS=x,H,H,H).
        /// </summary>
        [Test]
        public void Clear_WriteT1LH_ClearsT1()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00);
            via.Tick(); via.Tick(); via.Tick();
            via.Tick();
            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo(BIT_T1));

            via.WriteByte(T1LH, 0x10);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_T1), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Reading T2C-L (reg 8) clears the Timer 2 IFR flag (datasheet Timer 2
        /// Control: "Read T2C-L / Clear Interrupt flag"; MAME clear_int(INT_T2) at
        /// 6522via.cpp:727).
        /// </summary>
        [Test]
        public void Clear_ReadT2CL_ClearsT2()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);
            via.Tick(); via.Tick(); via.Tick();
            via.Tick();
            Assert.That((byte)(via.ReadByte(IFR) & BIT_T2), Is.EqualTo(BIT_T2));

            via.ReadByte(T2CL);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_T2), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// Writing T2C-H (reg 9) clears the Timer 2 IFR flag (datasheet Timer 2
        /// Control: "Write T2C-H ... Clear Interrupt flag").
        /// </summary>
        [Test]
        public void Clear_WriteT2CH_ClearsT2()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);
            via.Tick(); via.Tick(); via.Tick();
            via.Tick();
            Assert.That((byte)(via.ReadByte(IFR) & BIT_T2), Is.EqualTo(BIT_T2));

            via.WriteByte(T2CH, 0x10);

            Assert.That((byte)(via.ReadByte(IFR) & BIT_T2), Is.EqualTo((byte)0x00));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Walking-bit classifier probe (the Mac IIci POST pattern)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The IIci POST classifier writes 0xFF to IER (with bit7) to enable all
        /// seven sources, then reads back. The readback must be 0xFF: bits 0-6 all
        /// enabled, bit7 always 1.
        /// </summary>
        [Test]
        public void Walking_IER_WriteAll_ReadsBackFF()
        {
            MOS6522VIA via = NewChip();

            via.WriteByte(IER, 0xFF);   // bit7=1 → enable all seven sources

            Assert.That(via.ReadByte(IER), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// Writing 0x7F to IER (bit7=0) DISABLES all seven sources. Readback = 0x80
        /// (no enables, bit7 still 1). This is the "clear all" half of the probe.
        /// </summary>
        [Test]
        public void Walking_IER_ClearAll_ReadsBack80()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, 0xFF);   // enable all
            Assert.That(via.ReadByte(IER), Is.EqualTo((byte)0xFF));

            via.WriteByte(IER, 0x7F);   // bit7=0 → clear all named bits

            Assert.That(via.ReadByte(IER), Is.EqualTo((byte)0x80));
        }

        /// <summary>
        /// Walking-1 IER probe: starting from all-enabled, walk a single 0 through
        /// bits 0-6 by writing (bit) with bit7=0 (clear just that source) and verify
        /// only that bit drops out of the readback while bit7 stays 1.
        /// </summary>
        [Test]
        public void Walking_IER_WalkingZero_ClearsExactlyOneBit()
        {
            for (int bit = 0; bit < 7; bit++)
            {
                MOS6522VIA via = NewChip();
                via.WriteByte(IER, 0xFF);                       // all enabled
                byte mask = (byte)(1 << bit);

                via.WriteByte(IER, mask);                       // bit7=0 → clear this one

                byte expected = (byte)(0x80 | (0x7F & ~mask));  // that bit gone, bit7 set
                byte actual = via.ReadByte(IER);
                Assert.That(actual, Is.EqualTo(expected),
                    $"Walking-0 IER bit {bit}: expected 0x{expected:X2}, got 0x{actual:X2}");
            }
        }

        /// <summary>
        /// Walking-1 IFR probe: the ROM raises one source flag at a time and reads
        /// IFR back. With that one source enabled, the readback must be exactly
        /// (sourceBit | 0x80): the source bit plus the IRQ bit, nothing else.
        /// This is the classifier probe that decides which interrupt fired.
        /// </summary>
        [Test]
        public void Walking_IFR_SingleSourceEnabled_ReadsBitPlusBit7()
        {
            // (sourceBit) pairs walked across the seven real flag positions.
            byte[] sources = new byte[] { BIT_CA2, BIT_CA1, BIT_SR, BIT_CB2, BIT_CB1, BIT_T2, BIT_T1 };

            for (int i = 0; i < sources.Length; i++)
            {
                byte src = sources[i];
                MOS6522VIA via = NewChip();
                via.WriteByte(IER, (byte)(IER_SET | src));      // enable just this source

                via.TriggerIrq((IrqFlags)src);                  // raise just this flag

                byte ifr = via.ReadByte(IFR);
                byte expected = (byte)(src | BIT_IRQ);
                Assert.That(ifr, Is.EqualTo(expected),
                    $"IFR walking-1 source 0x{src:X2}: expected 0x{expected:X2}, got 0x{ifr:X2}");
            }
        }

        /// <summary>
        /// Walking-1 IFR write-1-to-clear: after raising all seven flags, walking a
        /// single 1 through IFR write must clear exactly that bit and leave the
        /// other six pending.
        /// </summary>
        [Test]
        public void Walking_IFR_WriteOne_ClearsExactlyThatBit()
        {
            byte[] sources = new byte[] { BIT_CA2, BIT_CA1, BIT_SR, BIT_CB2, BIT_CB1, BIT_T2, BIT_T1 };
            byte allFlags = 0x7F;

            for (int i = 0; i < sources.Length; i++)
            {
                byte src = sources[i];
                MOS6522VIA via = NewChip();
                via.TriggerIrq((IrqFlags)allFlags);             // all seven pending (IER=0, no IRQ)

                via.WriteByte(IFR, src);                        // write-1-to-clear this one

                byte ifr = via.ReadByte(IFR);
                byte expected = (byte)(allFlags & ~src);        // that bit gone; IER=0 → bit7 clear
                Assert.That(ifr, Is.EqualTo(expected),
                    $"IFR walking write-1 0x{src:X2}: expected 0x{expected:X2}, got 0x{ifr:X2}");
            }
        }
    }
}
