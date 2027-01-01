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
    /// Deep validation of the MOS 6522 VIA PORTS + HANDSHAKE behaviour against
    /// BOTH the Rockwell R6522 datasheet AND MAME (the semantics oracle).
    ///
    /// Scope (datasheet/MAME-correct behaviour only — every Assert encodes what
    /// the silicon does, NOT what our implementation currently does):
    /// <list type="bullet">
    ///   <item>DDR direction: output bits drive ORB/ORA, input bits read the pin.</item>
    ///   <item>Port read mixing: <c>(DDR &amp; OR) | (~DDR &amp; pin)</c> for A and B.</item>
    ///   <item>RA (handshake, reg 1) vs RA_ALT (no handshake, reg F) difference.</item>
    ///   <item>Input latching: ACR0 (PA) / ACR1 (PB) capture the pin on the CA1/CB1
    ///         active edge; the port read returns the latched value.</item>
    ///   <item>CA1/CB1 active edge sets IFR; reading OR writing the matching port
    ///         clears it; RA_ALT does NOT.</item>
    ///   <item>CA2/CB2 output modes (PCR): handshake, pulse, manual high/low —
    ///         OnCa2Output/OnCb2Output must fire with the correct level/timing.</item>
    ///   <item>The CA2 "read OR write of ORA" rule (datasheet PCR table, MAME
    ///         read()/write() VIA_PA cases) vs CB2 "write of ORB only".</item>
    /// </list>
    ///
    /// Reference oracles:
    ///   Datasheet : $RETRO_EMULATORS\Apple\docs\Rockwell_6522_VIA_datasheet.pdf
    ///   MAME      : mame/src/devices/machine/6522via.cpp
    ///
    /// DATASHEET PCR table (CA2 control, PCR3:PCR1):
    ///   100 Handshake : CA2 → LOW on a READ OR WRITE of ORA; restored HIGH by an
    ///                   active CA1 transition.
    ///   101 Pulse     : CA2 → LOW for one cycle following a READ OR WRITE of ORA.
    ///   110 Manual    : CA2 held LOW.
    ///   111 Manual    : CA2 held HIGH.
    /// (CB2 control PCR7:PCR5 is symmetric over ORB, but the auto handshake/pulse
    ///  fires only on a WRITE of ORB — MAME read() VIA_PB does not pulse CB2.)
    ///
    /// Register offsets (chip mapped at base 0):
    ///   0=RB 1=RA 2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR B=ACR C=PCR D=IFR E=IER F=RA_ALT
    /// </summary>
    [TestFixture]
    public class MOS6522PortHandshakeValidationTests
    {
        // Register offsets.
        private const uint RB = 0x0;
        private const uint RA = 0x1;
        private const uint DDRB = 0x2;
        private const uint DDRA = 0x3;
        private const uint SR = 0xA;
        private const uint ACR = 0xB;
        private const uint PCR = 0xC;
        private const uint IFR = 0xD;
        private const uint IER = 0xE;
        private const uint RA_ALT = 0xF;

        // ── PCR CA2 control field (bits 3:1) — values written to the WHOLE PCR ──
        // (CA1 control = bit 0, left at 0 = falling-edge active throughout.)
        private const byte PCR_CA2_IN_NEG = 0x00;        // 000: input, falling-edge IRQ
        private const byte PCR_CA2_HANDSHAKE = 0x08;     // 100: handshake output
        private const byte PCR_CA2_PULSE = 0x0A;         // 101: pulse output
        private const byte PCR_CA2_MANUAL_LOW = 0x0C;    // 110: manual output held LOW
        private const byte PCR_CA2_MANUAL_HIGH = 0x0E;   // 111: manual output held HIGH

        // ── PCR CB2 control field (bits 7:5) — values written to the WHOLE PCR ──
        // (CB1 control = bit 4, left at 0 = falling-edge active throughout.)
        private const byte PCR_CB2_IN_NEG = 0x00;        // 000: input, falling-edge IRQ
        private const byte PCR_CB2_HANDSHAKE = 0x80;     // 100: handshake output
        private const byte PCR_CB2_PULSE = 0xA0;         // 101: pulse output
        private const byte PCR_CB2_MANUAL_LOW = 0xC0;    // 110: manual output held LOW
        private const byte PCR_CB2_MANUAL_HIGH = 0xE0;   // 111: manual output held HIGH

        private const byte IER_SET = 0x80;

        /// <summary>Build a fresh VIA at base 0 (offset == address) and reset it.</summary>
        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-port-hs-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        // ─────────────────────────────────────────────────────────────────────
        // DDR direction — output bits drive OR, input bits read the pin
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ddr_AllOutput_PortReadsOrRegister_NotPins()
        {
            // MAME read_pb (6522via.cpp:615): (m_out_b & m_ddr_b) | ~m_ddr_b.
            // With DDR = 0xFF every bit is an output → read returns ORB regardless
            // of the external pin levels.
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0xFF);
            via.WriteByte(RB, 0x5A);
            via.SetPortBInput(0xA5);     // pins are the opposite — must be ignored
            Assert.That(via.ReadByte(RB), Is.EqualTo((byte)0x5A),
                "All-output Port B read must return ORB, ignoring the input pins");
        }

        [Test]
        public void Ddr_AllInput_PortReadsPins_NotOr()
        {
            // DDR = 0x00 → all inputs → read returns the live pin levels, ORB ignored.
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00);
            via.WriteByte(RA, 0xFF);     // ORA set, but all bits are inputs
            via.SetPortAInput(0x3C);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x3C),
                "All-input Port A read must return the pin levels, ignoring ORA");
        }

        [Test]
        public void Ddr_MixedDirection_MixesOrAndPins_PortA()
        {
            // Inputs read the pin. Outputs read the pin too, which has the level of the output
            // register as long as the board does not pull it low (Rockwell R6522, Figure 6).
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xF0);   // high nibble output, low nibble input
            via.WriteByte(RA, 0xCC);     // ORA = 0xCC, only high nibble driven
            via.SetPortAInput(0xFF);     // nothing pulls a pin low
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0xCF),
                "Mixed-direction Port A read must mix ORA (outputs) and pins (inputs)");
        }

        [Test]
        public void Ddr_OutputWrite_RaisesPortOutputCallback_WithDdrMask()
        {
            // Writing ORA fires OnPortAOutput(data, DDRA mask).
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xF0);

            byte cbData = 0;
            byte cbMask = 0;
            int calls = 0;
            via.OnPortAOutput += (d, m) => { cbData = d; cbMask = m; calls++; };

            via.WriteByte(RA, 0x99);
            Assert.That(calls, Is.GreaterThanOrEqualTo(1), "Port A write must raise OnPortAOutput");
            Assert.That(cbData, Is.EqualTo((byte)0x99), "Callback data must equal the ORA write");
            Assert.That(cbMask, Is.EqualTo((byte)0xF0), "Callback mask must equal DDRA");
        }

        // ─────────────────────────────────────────────────────────────────────
        // RA (handshake) vs RA_ALT (no handshake) — register read mixing parity
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void RaAlt_ReadsSamePortValueAsRa()
        {
            // RA_ALT (reg F) reads the port identically to RA — it only differs in
            // the handshake/IFR side effects, not the data path.
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xF0);
            via.WriteByte(RA, 0xCC);
            via.SetPortAInput(0xFF);
            Assert.That(via.ReadByte(RA_ALT), Is.EqualTo((byte)0xCF),
                "RA_ALT must read the same mixed port value as RA");
        }

        [Test]
        public void RaAlt_Read_DoesNotClearCa1Flag_UnlikeRa()
        {
            // Datasheet OPERATION SUMMARY: ORA reg 1 "Controls Handshake";
            // ORA reg F (RA_ALT) "No Effect on Handshake".
            // MAME read() VIA_PANH (6522via.cpp:682-692) does NOT call CLR_PA_INT().
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);    // CA1 falling-edge active
            via.SetCa1(true);
            via.SetCa1(false);           // active edge → IFR.CA1 set
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0));

            via.ReadByte(RA_ALT);        // must NOT clear CA1
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0),
                "Reading RA_ALT must not clear CA1 (no-handshake register)");

            via.ReadByte(RA);            // normal RA read DOES clear CA1
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.EqualTo(0),
                "Reading RA must clear CA1");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Input latching (ACR0 / ACR1) — capture on CA1/CB1 active edge
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void PortA_Latch_CapturesPinOnCa1ActiveEdge_ReadReturnsLatched()
        {
            // MAME write_ca1 (6522via.cpp:1099-1101): on the active edge, if
            // PA_LATCH_ENABLE, m_latch_a = input_pa(). read() VIA_PA then returns
            // m_latch_a while INT_CA1 is pending.
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00);   // all inputs
            via.WriteByte(ACR, 0x01);    // ACR0 = PA latch enable
            via.WriteByte(PCR, 0x00);    // CA1 falling-edge active

            via.SetPortAInput(0x5A);
            via.SetCa1(true);
            via.SetCa1(false);           // active edge → latch captures 0x5A

            via.SetPortAInput(0xA5);     // change live pins AFTER the latch fired
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x5A),
                "Latched Port A read must return the value captured on the CA1 edge");
        }

        [Test]
        public void PortB_Latch_CapturesPinOnCb1ActiveEdge_ReadReturnsLatched()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0x00);
            via.WriteByte(ACR, 0x02);    // ACR1 = PB latch enable
            via.WriteByte(PCR, 0x00);    // CB1 falling-edge active

            via.SetPortBInput(0x3C);
            via.SetCb1(true);
            via.SetCb1(false);           // active edge → latch captures 0x3C

            via.SetPortBInput(0xC3);
            Assert.That(via.ReadByte(RB), Is.EqualTo((byte)0x3C),
                "Latched Port B read must return the value captured on the CB1 edge");
        }

        [Test]
        public void PortA_LatchDisabled_TracksLivePins()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00);
            via.WriteByte(ACR, 0x00);    // latching off
            via.SetPortAInput(0x11);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x11));
            via.SetPortAInput(0x22);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x22),
                "With latching off the read must track the live pins");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CA1/CB1 active edge sets IFR; read OR write of the port clears it
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca1_ActiveEdge_SetsIfr_ReadRaClears()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);    // CA1 falling-edge active
            via.SetCa1(true);
            via.SetCa1(false);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0),
                "CA1 active edge must set IFR.CA1");
            via.ReadByte(RA);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.EqualTo(0),
                "Reading RA must clear IFR.CA1");
        }

        [Test]
        public void Ca1_ActiveEdge_SetsIfr_WriteRaClears()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCa1(true);
            via.SetCa1(false);
            via.WriteByte(RA, 0x00);     // writing the port also clears CA1
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.EqualTo(0),
                "Writing RA must clear IFR.CA1");
        }

        [Test]
        public void Cb1_ActiveEdge_SetsIfr_WriteRbClears()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);    // CB1 falling-edge active (PCR bit 4 = 0)
            via.SetCb1(true);
            via.SetCb1(false);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB1), Is.Not.EqualTo(0),
                "CB1 active edge must set IFR.CB1");
            via.WriteByte(RB, 0x00);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB1), Is.EqualTo(0),
                "Writing RB must clear IFR.CB1");
        }

        [Test]
        public void Cb1_ActiveEdge_SetsIfr_ReadRbClears()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.SetCb1(true);
            via.SetCb1(false);
            via.ReadByte(RB);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB1), Is.EqualTo(0),
                "Reading RB must clear IFR.CB1");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CA2 output — HANDSHAKE mode (PCR3:1 = 100)
        //   datasheet: CA2 → LOW on READ OR WRITE of ORA, restored HIGH by CA1 edge
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca2_Handshake_WriteRa_PullsCa2Low()
        {
            // MAME write() VIA_PA (6522via.cpp:869-873): on ORA write, if AUTO_HS,
            // m_out_ca2 → 0 and the handler fires.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_HANDSHAKE);

            bool sawLow = false;
            via.OnCa2Output += s => { if (!s) sawLow = true; };

            via.WriteByte(RA, 0x00);     // ORA write → CA2 low
            Assert.That(sawLow, Is.True, "Handshake CA2 must go LOW on an ORA write");
        }

        [Test]
        public void Ca2_Handshake_ReadRa_PullsCa2Low()
        {
            // DATASHEET: handshake CA2 goes low on a READ *or* write of ORA.
            // MAME read() VIA_PA (6522via.cpp:670-674) lowers CA2 on the read too.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_HANDSHAKE);

            // First restore CA2 high via a CA1 active edge so we can observe the
            // subsequent read pulling it low (reset already leaves CA2 high).
            bool sawLow = false;
            via.OnCa2Output += s => { if (!s) sawLow = true; };

            via.ReadByte(RA);            // ORA read → CA2 must go LOW (datasheet)
            Assert.That(sawLow, Is.True,
                "Handshake CA2 must go LOW on an ORA READ (datasheet: read OR write)");
        }

        [Test]
        public void Ca2_Handshake_RestoredHighByCa1ActiveEdge()
        {
            // MAME write_ca1 (6522via.cpp:1107-1110): active CA1 edge restores CA2
            // high in AUTO_HS mode.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_HANDSHAKE);   // CA1 falling-edge active

            via.WriteByte(RA, 0x00);     // CA2 → low

            bool sawHigh = false;
            via.OnCa2Output += s => { if (s) sawHigh = true; };

            via.SetCa1(true);
            via.SetCa1(false);           // active CA1 edge → CA2 restored high
            Assert.That(sawHigh, Is.True,
                "Active CA1 edge must restore handshake CA2 HIGH");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CA2 output — PULSE mode (PCR3:1 = 101)
        //   datasheet: CA2 → LOW for one cycle following a READ OR WRITE of ORA
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca2_Pulse_WriteRa_PulsesLowThenHigh()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_PULSE);

            bool sawLow = false;
            bool sawHighAfterLow = false;
            via.OnCa2Output += s =>
            {
                if (!s) sawLow = true;
                else if (sawLow) sawHighAfterLow = true;
            };

            via.WriteByte(RA, 0x00);     // pulse: low for one clock, then high
            Assert.That(sawHighAfterLow, Is.False, "still low at the write");
            via.Tick();
            Assert.That(sawLow, Is.True, "Pulse CA2 must go LOW on ORA write");
            Assert.That(sawHighAfterLow, Is.True, "Pulse CA2 must return HIGH after the low pulse");
        }

        [Test]
        public void Ca2_Pulse_ReadRa_PulsesLow()
        {
            // DATASHEET: pulse CA2 goes low for one cycle following a READ or write of ORA.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_PULSE);

            bool sawLow = false;
            via.OnCa2Output += s => { if (!s) sawLow = true; };

            via.ReadByte(RA);            // ORA read → CA2 pulse low
            Assert.That(sawLow, Is.True,
                "Pulse CA2 must go LOW on an ORA READ (datasheet: read OR write)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CA2 output — MANUAL mode (PCR3:1 = 110 low / 111 high)
        //   datasheet: CA2 held LOW (110) / HIGH (111); set by the PCR write itself
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca2_ManualLow_PcrWriteDrivesCa2Low()
        {
            // MAME write() VIA_PCR (6522via.cpp:999-1003): CA2_FIX_OUTPUT and the
            // level changed → m_out_ca2 = level (0), handler fires.
            MOS6522VIA via = NewChip();   // reset leaves CA2 high

            bool sawLow = false;
            via.OnCa2Output += s => { if (!s) sawLow = true; };

            via.WriteByte(PCR, PCR_CA2_MANUAL_LOW);   // 110 → CA2 driven LOW now
            Assert.That(sawLow, Is.True,
                "Writing PCR=manual-low must drive CA2 LOW immediately");
        }

        [Test]
        public void Ca2_ManualHigh_PcrWriteDrivesCa2High()
        {
            MOS6522VIA via = NewChip();
            // Drive CA2 low first (manual-low) so the manual-high transition is observable.
            via.WriteByte(PCR, PCR_CA2_MANUAL_LOW);

            bool sawHigh = false;
            via.OnCa2Output += s => { if (s) sawHigh = true; };

            via.WriteByte(PCR, PCR_CA2_MANUAL_HIGH);  // 111 → CA2 driven HIGH now
            Assert.That(sawHigh, Is.True,
                "Writing PCR=manual-high must drive CA2 HIGH immediately");
        }

        [Test]
        public void Ca2_Manual_WriteRa_DoesNotPulse()
        {
            // In manual output mode an ORA write must NOT toggle CA2 (it is held).
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_MANUAL_HIGH);  // held high

            int toggles = 0;
            via.OnCa2Output += s => toggles++;

            via.WriteByte(RA, 0x00);     // must not move CA2
            Assert.That(toggles, Is.EqualTo(0),
                "ORA write must not toggle CA2 in manual output mode");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CB2 output — HANDSHAKE / PULSE / MANUAL (PCR7:5)
        //   CB2 auto handshake/pulse fires on a WRITE of ORB only (MAME read() VIA_PB
        //   does NOT pulse CB2).
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Cb2_Handshake_WriteRb_PullsCb2Low()
        {
            // MAME write() VIA_PB (6522via.cpp:846-850): ORB write → CB2 low in AUTO_HS.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CB2_HANDSHAKE);

            bool sawLow = false;
            via.OnCb2Output += s => { if (!s) sawLow = true; };

            via.WriteByte(RB, 0x00);
            Assert.That(sawLow, Is.True, "Handshake CB2 must go LOW on an ORB write");
        }

        [Test]
        public void Cb2_Handshake_RestoredHighByCb1ActiveEdge()
        {
            // MAME write_cb1 (6522via.cpp:1178-1182): active CB1 edge restores CB2 high.
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CB2_HANDSHAKE);   // CB1 falling-edge active
            via.WriteByte(RB, 0x00);     // CB2 → low

            bool sawHigh = false;
            via.OnCb2Output += s => { if (s) sawHigh = true; };

            via.SetCb1(true);
            via.SetCb1(false);           // active CB1 edge → CB2 restored high
            Assert.That(sawHigh, Is.True, "Active CB1 edge must restore handshake CB2 HIGH");
        }

        [Test]
        public void Cb2_Pulse_WriteRb_PulsesLowThenHigh()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CB2_PULSE);

            bool sawLow = false;
            bool sawHighAfterLow = false;
            via.OnCb2Output += s =>
            {
                if (!s) sawLow = true;
                else if (sawLow) sawHighAfterLow = true;
            };

            via.WriteByte(RB, 0x00);
            Assert.That(sawHighAfterLow, Is.False, "still low at the write");
            via.Tick();
            Assert.That(sawLow, Is.True, "Pulse CB2 must go LOW on ORB write");
            Assert.That(sawHighAfterLow, Is.True, "Pulse CB2 must return HIGH after the low pulse");
        }

        [Test]
        public void Cb2_Handshake_ReadRb_DoesNotPulse()
        {
            // ASYMMETRY: CB2 auto handshake fires on WRITE only — a READ of ORB must
            // NOT pulse CB2 (MAME read() VIA_PB does not touch CB2).
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CB2_HANDSHAKE);

            int toggles = 0;
            via.OnCb2Output += s => toggles++;

            via.ReadByte(RB);
            Assert.That(toggles, Is.EqualTo(0),
                "Reading RB must NOT pulse CB2 (CB2 handshake is write-ORB only)");
        }

        [Test]
        public void Cb2_ManualLow_PcrWriteDrivesCb2Low()
        {
            // MAME write() VIA_PCR (6522via.cpp:1005-1008): CB2_FIX_OUTPUT → drive level.
            MOS6522VIA via = NewChip();   // reset leaves CB2 high

            bool sawLow = false;
            via.OnCb2Output += s => { if (!s) sawLow = true; };

            via.WriteByte(PCR, PCR_CB2_MANUAL_LOW);   // 110 → CB2 driven LOW now
            Assert.That(sawLow, Is.True, "Writing PCR=manual-low must drive CB2 LOW immediately");
        }

        [Test]
        public void Cb2_ManualHigh_PcrWriteDrivesCb2High()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CB2_MANUAL_LOW);   // CB2 → low first

            bool sawHigh = false;
            via.OnCb2Output += s => { if (s) sawHigh = true; };

            via.WriteByte(PCR, PCR_CB2_MANUAL_HIGH);  // 111 → CB2 driven HIGH now
            Assert.That(sawHigh, Is.True, "Writing PCR=manual-high must drive CB2 HIGH immediately");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CA2/CB2 as INPUTS — edge sets IFR, read/write port clears it
        // (independent-IRQ modes 010/011 must NOT clear on port access)
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca2_InputMode_EdgeSetsIfr_ReadRaClears()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, PCR_CA2_IN_NEG);   // 000: input, falling-edge active
            via.SetCa2Input(true);
            via.SetCa2Input(false);               // falling edge → IFR.CA2
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.Not.EqualTo(0),
                "CA2 input falling edge must set IFR.CA2");
            via.ReadByte(RA);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.EqualTo(0),
                "Reading RA must clear IFR.CA2 in dependent input mode (000)");
        }

        [Test]
        public void Ca2_IndependentInputMode_EdgeSetsIfr_ReadRaDoesNotClear()
        {
            // PCR3:1 = 001 (independent IRQ input). Datasheet: "Reading or writing
            // ORA does not clear the CA2 interrupt flag." MAME CLR_PA_INT masks out
            // CA2 when CA2_IND_IRQ (6522via.cpp:99).
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x02);             // 001: independent IRQ, falling-edge
            via.SetCa2Input(true);
            via.SetCa2Input(false);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.Not.EqualTo(0),
                "Independent-mode CA2 falling edge must set IFR.CA2");
            via.ReadByte(RA);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.Not.EqualTo(0),
                "Reading RA must NOT clear CA2 in independent-IRQ input mode (001)");
        }

        [Test]
        public void Cb2_IndependentInputMode_EdgeSetsIfr_WriteRbDoesNotClear()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x20);             // CB2 001: independent IRQ input
            via.SetCb2Input(true);
            via.SetCb2Input(false);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB2), Is.Not.EqualTo(0),
                "Independent-mode CB2 falling edge must set IFR.CB2");
            via.WriteByte(RB, 0x00);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB2), Is.Not.EqualTo(0),
                "Writing RB must NOT clear CB2 in independent-IRQ input mode (001)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // PB7 timer output overrides DDRB bit 7 on the Port B read
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Pb7_TimerOutput_OverridesPortBBit7()
        {
            // MAME read_pb (6522via.cpp:619-620): T1_SET_PB7 forces bit 7 from m_t1_pb7.
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x80);    // ACR bit 7 → PB7 timer output enabled, one-shot
            via.WriteByte(DDRB, 0x00);   // bit 7 nominally an input
            via.SetPortBInput(0x80);     // input pin wants bit 7 high

            // After reset PB7State is high; a T1CH write forces it low (one-shot).
            via.WriteByte(0x4, 0x01);    // T1CL
            via.WriteByte(0x5, 0x00);    // T1CH → PB7 forced low
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00),
                "PB7 timer output must override the Port B input pin on bit 7");
        }
    }
}
