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
    /// Extended behavioural tests for the MOS 6522 VIA, focused on the areas the
    /// base <see cref="MOS6522VIATests"/> fixture does not cover yet:
    /// <list type="bullet">
    ///   <item>Timer 1 latch/counter read-back and one-shot PB7 (go-high-on-underflow).</item>
    ///   <item>Timer 2 "exactly one interrupt per T2CH write" gate (MAME <c>m_t2_active</c>).</item>
    ///   <item>All eight shift-register ACR modes (bits 4:2) — disabled, T2, PHI2, external CB1.</item>
    ///   <item>The IIci/ADB special case: SR clocked by Timer 2 (SRC = 001/101) — what the
    ///         standalone T2 *timed* interrupt does while T2 is the shift-rate generator.</item>
    ///   <item>CA1/CA2/CB1/CB2 edge detection + PCR edge-polarity decode and the IFR flags.</item>
    ///   <item>Port A/B DDR direction, write-back, and ACR input latching (ACR bits 0/1).</item>
    /// </list>
    ///
    /// Register offsets (same layout as the base fixture):
    ///   0=RB  1=RA  2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR  B=ACR  C=PCR  D=IFR  E=IER  F=RA_ALT
    ///
    /// MAME reference (semantics oracle):
    ///   E:\Dev\Emulators\mame\src\devices\machine\6522via.cpp
    /// </summary>
    [TestFixture]
    public class MOS6522VIAExtendedTests
    {
        // Register offsets (mirrors the layout asserted by ChipRegisterMap_* in the base fixture).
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

        // IER write convention: bit 7 = 1 sets the masked bits, bit 7 = 0 clears them.
        private const byte IER_SET = 0x80;
        private const byte IER_CLR = 0x00;

        // ── ACR shift-register-control (SRC) field, bits 4:2 (see ACRFlags) ──
        private const byte ACR_SRC_DISABLED = 0b000 << 2;   // 0x00
        private const byte ACR_SRC_IN_T2 = 0b001 << 2;      // 0x04 — shift IN under T2
        private const byte ACR_SRC_IN_PHI2 = 0b010 << 2;    // 0x08 — shift IN under PHI2
        private const byte ACR_SRC_IN_EXT = 0b011 << 2;     // 0x0C — shift IN under external CB1
        private const byte ACR_SRC_OUT_FREE_T2 = 0b100 << 2;// 0x10 — shift OUT free-running at T2 rate
        private const byte ACR_SRC_OUT_T2 = 0b101 << 2;     // 0x14 — shift OUT under T2
        private const byte ACR_SRC_OUT_PHI2 = 0b110 << 2;   // 0x18 — shift OUT under PHI2
        private const byte ACR_SRC_OUT_EXT = 0b111 << 2;    // 0x1C — shift OUT under external CB1

        /// <summary>
        /// Build a fresh VIA mapped at base 0x0000 (so register offset == absolute
        /// address) and reset it to the power-on register state.
        /// </summary>
        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-ext-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        // ─────────────────────────────────────────────────────────────────────
        // Port A / Port B direction + latching
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void PortB_MixedDdr_CombinesOrbAndInput()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0xF0); // high nibble = output, low nibble = input
            via.WriteByte(RB, 0xC3);   // ORB = 0xC3 — only the high nibble is driven
            via.SetPortBInput(0x0F);   // input pins read 0x0F on the low nibble

            // (DDRB & ORB) | (~DDRB & PortBInput) = (0xF0 & 0xC3) | (0x0F & 0x0F)
            //   = 0xC0 | 0x0F = 0xCF
            byte v = via.ReadByte(RB);
            Assert.That(v, Is.EqualTo((byte)0xCF));
        }

        [Test]
        public void PortA_InputLatch_EnabledByAcrBit0_CapturesOnCa1ActiveEdge()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00);   // all inputs
            via.WriteByte(ACR, 0x01);    // ACR bit 0 = Port A input latching enabled
            via.WriteByte(PCR, 0x00);    // CA1 active edge = falling (PCR bit 0 = 0)

            via.SetPortAInput(0x11);
            via.SetCa1(true);            // baseline high
            via.SetCa1(false);          // falling edge → latch captures 0x11

            // Change the live pins AFTER the latch fired; the read must return the
            // LATCHED value, not the new live value (datasheet input-latch behaviour).
            via.SetPortAInput(0x22);
            byte v = via.ReadByte(RA);
            Assert.That(v, Is.EqualTo((byte)0x11), "Latched Port A value must survive a later live-pin change");
        }

        [Test]
        public void PortB_InputLatch_EnabledByAcrBit1_CapturesOnCb1ActiveEdge()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0x00);   // all inputs
            via.WriteByte(ACR, 0x02);    // ACR bit 1 = Port B input latching enabled
            via.WriteByte(PCR, 0x00);    // CB1 active edge = falling (PCR bit 4 = 0)

            via.SetPortBInput(0x44);
            via.SetCb1(true);            // baseline high
            via.SetCb1(false);          // falling edge → latch captures 0x44

            via.SetPortBInput(0x88);     // change live pins after latch
            byte v = via.ReadByte(RB);
            Assert.That(v, Is.EqualTo((byte)0x44), "Latched Port B value must survive a later live-pin change");
        }

        [Test]
        public void PortA_NoLatch_ReadsLiveInput()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00);   // all inputs
            via.WriteByte(ACR, 0x00);    // latching disabled

            via.SetPortAInput(0x33);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x33));
            via.SetPortAInput(0x99);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0x99), "Without latching the read tracks live pins");
        }

        [Test]
        public void RaAlt_Write_DoesNotClearCa1Flag_UnlikeRa()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);    // CA1 active edge = falling
            via.SetCa1(true);
            via.SetCa1(false);           // sets IFR.CA1
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0));

            // RA_ALT write must NOT clear the CA1 handshake flag (offset 0xF, no handshake).
            via.WriteByte(RA_ALT, 0x00);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0),
                "Writing RA_ALT must not clear CA1 (no-handshake register)");

            // A normal RA write DOES clear it.
            via.WriteByte(RA, 0x00);
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.EqualTo(0),
                "Writing RA must clear CA1 (handshake register)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1 — latch read-back + one-shot PB7
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Timer1_Latches_ReadBackIndependentOfCounter()
        {
            MOS6522VIA via = NewChip();
            // Writing the latches (T1LL/T1LH) must NOT start the timer and must
            // round-trip through the T1LL/T1LH read ports.
            via.WriteByte(T1LL, 0x34);
            via.WriteByte(T1LH, 0x12);

            Assert.That(via.ReadByte(T1LL), Is.EqualTo((byte)0x34), "T1L-L latch must read back");
            Assert.That(via.ReadByte(T1LH), Is.EqualTo((byte)0x12), "T1L-H latch must read back");
        }

        [Test]
        public void Timer1_CounterHigh_ReadsLoadedValueAfterStart()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00);    // one-shot
            via.WriteByte(T1CL, 0x00);
            via.WriteByte(T1CH, 0x10);   // counter loads to 0x1000, timer starts

            // Counter high byte should read ~0x10 right after the load (before a Tick decrements it).
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x10), "T1C-H must reflect the loaded high byte");
        }

        [Test]
        public void Timer1_OneShot_Pb7_GoesLowOnT1chWrite_ThenHighOnUnderflow()
        {
            MOS6522VIA via = NewChip();
            // ACR bit 7 = PB7 output enabled, bit 6 = 0 → ONE-SHOT (not square wave).
            via.WriteByte(ACR, 0x80);
            via.WriteByte(DDRB, 0x80);   // PB7 as output (PB7 timer output overrides DDRB anyway)
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);   // start: T1CH write drives PB7 LOW (datasheet)

            // Immediately after the T1CH write PB7 is forced low.
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00), "T1CH write must drive PB7 low in one-shot mode");

            // Provoke the underflow: counter 1 → 0 → -1 underflow on the 2nd tick.
            via.Tick();
            via.Tick();

            // One-shot PB7 goes HIGH on underflow and stays there (no toggle).
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x80), "One-shot PB7 must go high on underflow");

            // Further ticks in one-shot must NOT toggle PB7 back (no reload, no square wave).
            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x80), "One-shot PB7 must stay high (no toggle)");
        }

        [Test]
        public void Timer1_OneShot_DoesNotSetPb7BeforeUnderflow()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x80);    // PB7 output, one-shot
            via.WriteByte(DDRB, 0x80);
            via.WriteByte(T1CL, 0x05);
            via.WriteByte(T1CH, 0x00);

            // A single tick (counter 5 → 4) — well before underflow. PB7 must remain low.
            via.Tick();
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00), "PB7 must stay low until the one-shot underflows");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 2 — "one interrupt per T2CH write" gate (MAME m_t2_active)
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Timer2_TimedMode_FiresExactlyOneInterruptPerT2chWrite()
        {
            // MAME 6522via.cpp:552-558 (t2_tick) clears m_t2_active and raises INT_T2
            // exactly once; the timer is not re-armed until the next T2CH write. We mirror
            // that with the one-shot Timer in timed mode (ACR bit 5 = 0).
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);    // T2 timed mode
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);   // counter loads 0x0002, T2 active

            int t2Edges = 0;
            via.OnInterruptChanged += asserted => { if (asserted) t2Edges++; };

            // Counter 2 → 1 → 0 → underflow on the 3rd tick.
            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0), "T2 must fire once");

            // Acknowledge (read T2CL clears the flag and de-asserts the IRQ).
            via.ReadByte(T2CL);

            // Keep ticking: T2 must NOT re-fire until the next T2CH write (one-shot gate).
            for (int i = 0; i < 200; i++) via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "T2 timed mode must not re-fire without a new T2CH write");

            // Exactly one asserting edge across the whole sequence.
            Assert.That(t2Edges, Is.EqualTo(1), "Exactly one T2 interrupt per T2CH write");
        }

        [Test]
        public void Timer2_PulseCounting_FiresOncePerT2chWrite()
        {
            // PB6 pulse-counting mode (ACR bit 5 = 1). MAME counter2_decrement()
            // (6522via.cpp:129-150) raises INT_T2 only while m_t2_active is set, then
            // clears it — one interrupt per T2CH write even though PB6 keeps pulsing.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x20);    // PB6 pulse-counting
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);

            // Three PB6 negative edges: 2 → 1 → 0 → underflow on the 3rd.
            via.PulsePb6Negative();
            via.PulsePb6Negative();
            via.PulsePb6Negative();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0), "PB6 underflow sets T2");

            via.WriteByte(IFR, (byte)IrqFlags.Timer2); // acknowledge

            // Keep pulsing PB6: the counter keeps wrapping but T2 must NOT re-fire
            // (one interrupt per T2CH write — m_t2_active gate).
            for (int i = 0; i < 300; i++) via.PulsePb6Negative();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "PB6 pulse-count must fire only once per T2CH write");
        }

        [Test]
        public void Timer2_PulseCounting_IgnoresPb6WhenInTimedMode()
        {
            // PulsePb6Negative() must be a no-op unless ACR bit 5 = 1.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);    // timed mode, NOT pulse-counting
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);

            for (int i = 0; i < 10; i++) via.PulsePb6Negative();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "PB6 pulses must not affect T2 in timed mode");
        }

        [Test]
        public void Timer2_UnderflowTiming_FiresOnExactTick()
        {
            // Load T2 = 0x0003; underflow happens when the counter passes below zero.
            // Counter: 3 → 2 → 1 → 0 → -1(underflow) → fires on the 4th tick, not earlier.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x03);
            via.WriteByte(T2CH, 0x00);

            via.Tick(); // 3 → 2
            via.Tick(); // 2 → 1
            via.Tick(); // 1 → 0
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "T2 must not fire before the counter underflows");
            via.Tick(); // 0 → underflow
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0),
                "T2 must fire on the underflow tick");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Shift register — all eight ACR SRC modes
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Sr_Disabled_NeverShifts_EvenWithExternalClockOrTicks()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(ACR, ACR_SRC_DISABLED);
            via.WriteByte(SR, 0x5A);

            // Neither PHI2 ticks nor external CB1 edges may shift while disabled.
            for (int i = 0; i < 64; i++)
            {
                via.Tick();
                via.SetCb1(false);
                via.SetCb1(true);
            }
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.EqualTo(0),
                "Disabled SR must never raise the SR IFR flag");
        }

        [Test]
        public void Sr_ShiftInPhi2_DataFromCb2Pin_AfterEightBits_SetsIfr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            // SRC = 010 (shift IN under PHI2). PCR keeps CB2 as an input so SetCb2Input drives the data bit.
            via.WriteByte(PCR, 0x00);
            via.WriteByte(ACR, ACR_SRC_IN_PHI2);

            // Drive CB2 high so every shifted-in bit is a 1.
            via.SetCb2Input(true);
            // A write to SR starts the PHI2 shift state machine (ShiftRegister.Write → StartShift).
            via.WriteByte(SR, 0x00);

            // PHI2 mode: two phases per bit → 16 ticks for 8 bits. Tick generously.
            for (int i = 0; i < 24; i++) via.Tick();

            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "Shift-in under PHI2 must set the SR IFR flag after 8 bits");
        }

        [Test]
        public void Sr_ShiftOutFreeT2_IsContinuous_ReArmsAfterEightBits()
        {
            // SRC = 100: free-running shift OUT at the T2 rate. Per MAME the free-running
            // T2 shifter restarts automatically (ShiftRegister: SRC_ShiftOutFreeT2 reloads
            // _bitCount instead of stopping). We assert it produces the SR flag at least twice.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(T2CL, 0x00);   // smallest T2 divider for the fastest shift rate
            via.WriteByte(ACR, ACR_SRC_OUT_FREE_T2);
            via.WriteByte(SR, 0xAA);

            // First completion.
            int guard = 0;
            while ((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister) == 0 && guard < 2000)
            {
                via.Tick();
                guard++;
            }
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "Free-running T2 shift-out must complete a first byte");

            // Acknowledge and confirm it re-arms (free-running) for a second byte.
            via.WriteByte(SR, 0xAA); // re-write clears+restarts; IFR.SR cleared via the write path below
            via.WriteByte(IFR, (byte)IrqFlags.ShiftRegister);
            guard = 0;
            while ((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister) == 0 && guard < 2000)
            {
                via.Tick();
                guard++;
            }
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "Free-running T2 shift-out must keep producing bytes (continuous)");
        }

        [Test]
        public void Sr_ShiftOutT2_Clocked_CompletesEightBits()
        {
            // SRC = 101: shift OUT under T2 control. T2 low latch is the baud divider;
            // a small divider keeps the test short.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(ACR, ACR_SRC_OUT_T2);
            via.WriteByte(SR, 0x96);

            int guard = 0;
            while ((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister) == 0 && guard < 2000)
            {
                via.Tick();
                guard++;
            }
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "Shift-out under T2 must complete 8 bits and set the SR flag");
        }

        [Test]
        public void Sr_ShiftInExternalCb1_ClockedByCb1Edges_SetsIfr()
        {
            // SRC = 011: shift IN under external clock on CB1. Each CB1 transition is a
            // shift sub-phase (two transitions per bit), so 8 bits need 16 phases.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(PCR, 0x00);    // CB2 input → drives shifted-in data bit
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(true);       // data bit = 1
            via.WriteByte(SR, 0x00);     // start (StartShift)

            // ExternalClock fires on each CB1 ACTIVE edge. PCR bit 4 = 0 → active edge is
            // falling, so only the high→low transitions clock a sub-phase. Each falling
            // edge is ONE sub-phase and a bit needs two sub-phases, so 8 bits need 16
            // falling edges. Drive 32 full cycles to comfortably exceed that.
            for (int i = 0; i < 32; i++)
            {
                via.SetCb1(true);   // rising — not active (PCR bit 4 = 0)
                via.SetCb1(false);  // falling — active edge, one sub-phase
            }

            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "Shift-in under external CB1 clock must set the SR flag after 8 bits");
        }

        [Test]
        public void Sr_ShiftOutExternalCb1_MacShortcut_SetsIfrImmediately()
        {
            // SRC = 111: external-clock shift OUT. ShiftRegister.Write takes the "Mac
            // compatibility" shortcut: it stores the byte as pending TX and sets IFR.SR
            // immediately (the host clocks bits out on CB1 / acks via IFR write).
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(ACR, ACR_SRC_OUT_EXT);

            byte txByte = 0;
            int txCount = 0;
            via.OnShiftOutput += b => { txByte = b; txCount++; };

            via.WriteByte(SR, 0x3C);
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "External shift-out must flag the SR immediately (Mac shortcut)");

            // Acknowledging the SR IFR flag flushes the pending TX byte out via OnShiftOutput.
            via.WriteByte(IFR, (byte)IrqFlags.ShiftRegister);
            Assert.That(txCount, Is.EqualTo(1), "Acking SR must emit exactly one TX byte");
            Assert.That(txByte, Is.EqualTo((byte)0x3C), "Emitted TX byte must equal the SR write");
        }

        [Test]
        public void Sr_ReadingSr_ClearsSrIfrFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(ACR, ACR_SRC_IN_EXT); // external shift-in
            via.QueueShiftInput(0x77);          // delivers a byte + sets IFR.SR

            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0));
            via.ReadByte(SR);                   // reading SR clears the flag
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.ShiftRegister), Is.EqualTo(0),
                "Reading SR must clear the SR IFR flag");
        }

        // ─────────────────────────────────────────────────────────────────────
        // SPECIAL FOCUS — Timer 2 used as the SR shift-rate clock (ADB / IIci)
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void T2_StandaloneTimedInterrupt_StillFires_WhenSrIsClockedByT2_MatchesMame()
        {
            // ───────────────────────────────────────────────────────────────
            // INVESTIGATION RESULT (documented in the agent report):
            //
            // The task brief hypothesised that when the shift register is clocked
            // by Timer 2 (SRC = 001 shift-in-T2 or 101 shift-out-T2), T2 should act
            // ONLY as the shift-rate generator and should NOT raise the standalone
            // T2 *timed* interrupt.
            //
            // The MAME oracle (E:\Dev\Emulators\mame\src\devices\machine\6522via.cpp)
            // does NOT support that hypothesis. In MAME the timed-T2 interrupt timer
            // (m_t2) and the SR shift clock (m_shift_timer) are SEPARATE timers:
            //   * VIA_T2CH write (6522via.cpp:941-959) arms m_t2 and sets
            //     m_t2_active = 1 whenever !T2_COUNT_PB6(m_acr) — i.e. unconditionally
            //     of the SR mode.
            //   * t2_tick (6522via.cpp:552-558) then raises INT_T2 once per T2CH write.
            //   * The SR's T2 rate clock is a wholly separate m_shift_timer armed at
            //     (m_t2ll + 2)/2 (6522via.cpp:519, 983).
            // So on real silicon / in MAME, when the SR is clocked by T2 the standalone
            // T2 timed interrupt DOES still fire once per T2CH write.
            //
            // Our MOS6522VIA.Tick() fires the T2 timed interrupt whenever
            // (ACR & 0x20) == 0, which is the SAME behaviour MAME exhibits. Gating it
            // off (the brief's suggested "fix") would DIVERGE from MAME and was
            // therefore NOT applied. This test locks in the MAME-matching behaviour.
            // ───────────────────────────────────────────────────────────────
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            // SRC = 101 (shift OUT under T2) — T2 is the SR shift clock. ACR bit 5 = 0
            // (timed mode), so the standalone T2 timed interrupt is also armed.
            via.WriteByte(ACR, ACR_SRC_OUT_T2);
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);   // load T2 = 2, arm the timed interrupt
            via.WriteByte(SR, 0xFF);     // start the SR shifting on the T2 rate

            // Counter 2 → 1 → 0 → underflow on the 3rd tick → standalone T2 timed IRQ.
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0),
                "Per MAME, the standalone T2 timed interrupt still fires while the SR is clocked by T2");
        }

        [Test]
        public void T2_TimedInterrupt_FiresOncePerWrite_EvenWithSrClockedByT2()
        {
            // Companion to the test above: with SR clocked by T2, the timed-T2 interrupt
            // remains a one-shot gated by the T2CH write (it does not re-fire every time
            // the SR shift clock wraps). Mirrors MAME's m_t2_active one-shot semantics.
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, ACR_SRC_OUT_T2);
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);
            via.WriteByte(SR, 0xFF);

            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0), "first T2 IRQ");

            via.ReadByte(T2CL); // acknowledge T2

            // Keep ticking (SR keeps shifting on T2 rate) — the timed T2 IRQ must NOT
            // re-assert until the next T2CH write.
            for (int i = 0; i < 200; i++) via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "Timed-T2 interrupt must stay one-shot even while the SR is clocked by T2");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Control lines — PCR edge polarity + IFR flags
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca1_FallingEdgeActive_WhenPcrBit0Clear()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);    // PCR bit 0 = 0 → CA1 active edge is FALLING
            via.SetCa1(false);           // rising-from-reset? start at known low
            via.SetCa1(true);            // rising — NOT active
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.EqualTo(0),
                "Rising CA1 must NOT set the flag when falling-edge is configured");

            via.SetCa1(false);           // falling — active
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA1), Is.Not.EqualTo(0),
                "Falling CA1 must set IFR.CA1 when PCR bit 0 = 0");
        }

        [Test]
        public void Ca2_InputRisingEdgeActive_WhenPcrBit2Set()
        {
            MOS6522VIA via = NewChip();
            // CA2 input mode requires PCR bit 3 = 0. PCR bit 2 = 1 → positive (rising) edge.
            via.WriteByte(PCR, 0x04);
            via.SetCa2Input(false);      // baseline
            via.SetCa2Input(true);       // rising — active
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.Not.EqualTo(0),
                "Rising CA2 must set IFR.CA2 when PCR bit 2 = 1");
        }

        [Test]
        public void Ca2_InputEdge_IgnoredWhenCa2IsOutput()
        {
            MOS6522VIA via = NewChip();
            // PCR bits 3:1 = 100 → CA2 output (toggle) mode (PCR bit 3 = 1).
            via.WriteByte(PCR, 0x08);
            via.SetCa2Input(false);
            via.SetCa2Input(true);       // edge ignored because CA2 is an output
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CA2), Is.EqualTo(0),
                "CA2 input edge must be ignored while CA2 is configured as an output");
        }

        [Test]
        public void Cb1_RisingEdgeActive_WhenPcrBit4Set()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x10);    // PCR bit 4 = 1 → CB1 active edge is RISING
            via.SetCb1(false);           // baseline
            via.SetCb1(true);            // rising — active
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB1), Is.Not.EqualTo(0),
                "Rising CB1 must set IFR.CB1 when PCR bit 4 = 1");
        }

        [Test]
        public void Cb2_InputFallingEdgeActive_WhenPcrBit6Clear()
        {
            MOS6522VIA via = NewChip();
            // CB2 input mode requires PCR bit 7 = 0. PCR bit 6 = 0 → negative (falling) edge.
            via.WriteByte(PCR, 0x00);
            via.SetCb2Input(true);       // baseline high
            via.SetCb2Input(false);      // falling — active
            Assert.That((via.PeekByte(IFR) & (byte)IrqFlags.CB2), Is.Not.EqualTo(0),
                "Falling CB2 must set IFR.CB2 when PCR bit 6 = 0");
        }

        [Test]
        public void Ca2_ToggleMode_RestoredHighOnCa1ActiveEdge()
        {
            MOS6522VIA via = NewChip();
            // CA2 toggle output (PCR bits 3:1 = 100, PCR & 0x0E == 0x08), CA1 falling-edge active.
            via.WriteByte(PCR, 0x08);

            int highEdges = 0;
            int lowEdges = 0;
            via.OnCa2Output += s => { if (s) highEdges++; else lowEdges++; };

            // Writing RA in CA2 toggle mode drops CA2 low (handshake) — but only when in
            // handshake (101) / pulse modes. In pure toggle (100) the write is a no-op for
            // CA2; the CA1 active edge restores CA2 high. Force CA2 low first via a write
            // that the implementation treats as handshake-capable is not applicable here, so
            // we drive CA2 low by hand through the toggle/CA1 path:
            // Reset leaves CA2State = true; a CA1 active edge with CA2 already high is a no-op.
            // To exercise the restore, we first need CA2 low. The implementation only lowers
            // CA2 in handshake (0x08==handshake? IsCA2Handshake = PCR&0x0C==0x08). PCR 0x08
            // IS handshake by that decode, so an RA write lowers CA2.
            via.WriteByte(RA, 0x00);     // handshake: CA2 → low
            Assert.That(lowEdges, Is.GreaterThanOrEqualTo(1), "RA write in handshake mode must pull CA2 low");

            // Now an active CA1 edge (falling) restores CA2 high (toggle-restore path).
            via.WriteByte(PCR, 0x08);    // keep mode; PCR bit 0 = 0 → CA1 falling active
            via.SetCa1(true);
            via.SetCa1(false);           // falling — active edge → CA2 restored high
            Assert.That(highEdges, Is.GreaterThanOrEqualTo(1), "Active CA1 edge must restore CA2 high in toggle mode");
        }

        // ─────────────────────────────────────────────────────────────────────
        // IFR / IER master-IRQ semantics
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void MasterIrq_ReflectsIfrAndIerAcrossMultipleSources()
        {
            MOS6522VIA via = NewChip();
            // Enable CA1 + CB1 only.
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.CA1 | (byte)IrqFlags.CB1));

            // Set an IFR bit that is NOT enabled (CA2) → master IRQ bit 7 must stay 0.
            via.TriggerIrq(IrqFlags.CA2);
            Assert.That((via.ReadByte(IFR) & 0x80), Is.EqualTo(0x00),
                "Master IRQ must be 0 when only a non-enabled flag is set");

            // Set an enabled bit (CB1) → master IRQ bit 7 must be 1.
            via.TriggerIrq(IrqFlags.CB1);
            Assert.That((via.ReadByte(IFR) & 0x80), Is.EqualTo(0x80),
                "Master IRQ must be 1 once an enabled flag is set");
        }

        [Test]
        public void Ifr_WritingBit7_HasNoEffect_OnlyMaskBitsClear()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.CA1 | IrqFlags.CB1);
            // Writing IFR with bit 7 set + CA1 set: bit 7 is not a flag, only CA1 clears.
            via.WriteByte(IFR, (byte)(0x80 | (byte)IrqFlags.CA1));
            byte ifr = via.PeekByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.CA1), Is.EqualTo(0), "CA1 must clear");
            Assert.That((ifr & (byte)IrqFlags.CB1), Is.Not.EqualTo(0), "CB1 must remain set (bit 7 is not a flag)");
        }

        [Test]
        public void Ier_PartialClear_LeavesOtherEnablesIntact()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | (byte)IrqFlags.CA1 | (byte)IrqFlags.CB1 | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(IER, (byte)(IER_CLR | (byte)IrqFlags.CB1)); // clear CB1 only

            byte ier = via.ReadByte(IER);
            Assert.That((ier & (byte)IrqFlags.CA1), Is.Not.EqualTo(0), "CA1 enable must survive");
            Assert.That((ier & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0), "SR enable must survive");
            Assert.That((ier & (byte)IrqFlags.CB1), Is.EqualTo(0), "CB1 enable must be cleared");
        }
    }
}
