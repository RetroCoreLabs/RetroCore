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
    /// Behavioural tests for the MOS 6522 VIA. The chip is mapped at base 0x0000
    /// with a 16-byte window so register offsets equal the absolute address.
    ///
    /// Register offsets:
    ///   0=RB  1=RA  2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR  B=ACR  C=PCR  D=IFR  E=IER  F=RANoHandshake
    /// </summary>
    [TestFixture]
    public class MOS6522VIATests
    {
        // Register offsets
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

        // Common IER bit patterns (bit 7 set → "set the masked bits")
        private const byte SetEnables = 0x80;
        private const byte ClearEnables = 0x00;

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        // ─────────────────────────────────────────────────────────────────────
        // Register I/O
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void DDRA_WriteThenRead_RoundTrips()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xA5);
            byte v = via.ReadByte(DDRA);
            Assert.That(v, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void DDRB_WriteThenRead_RoundTrips()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRB, 0x5A);
            byte v = via.ReadByte(DDRB);
            Assert.That(v, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void WriteORA_FullOutputDDR_FiresPortAOutput_WithFullMask()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xFF);
            byte gotData = 0;
            byte gotMask = 0;
            int count = 0;
            via.OnPortAOutput += (data, mask) => { gotData = data; gotMask = mask; count++; };

            via.WriteByte(RA, 0x42);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(gotData, Is.EqualTo((byte)0x42));
            Assert.That(gotMask, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void WriteORA_MixedDDR_FiresPortAOutput_WithThatMask()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x0F);
            byte gotMask = 0;
            via.OnPortAOutput += (data, mask) => { gotMask = mask; };

            via.WriteByte(RA, 0xAB);

            Assert.That(gotMask, Is.EqualTo((byte)0x0F));
        }

        [Test]
        public void ReadIRA_DDRZero_ReturnsPortAInput()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0x00); // All inputs
            via.SetPortAInput(0x77);

            byte v = via.ReadByte(RA);

            Assert.That(v, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void ReadIRA_MixedDDR_CombinesORA_AndPortAInput()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xF0); // High nibble = output, low nibble = input
            via.WriteByte(RA, 0xA5);   // ORA = 0xA5; only high nibble drives pins
            via.SetPortAInput(0x5A);   // Input pins read 0x5A on low nibble

            byte v = via.ReadByte(RA);

            // Outputs read the pin too. The board pulls PA7 and PA5 low, and low wins.
            Assert.That(v, Is.EqualTo((byte)0x0A));

            // A board that does not pull at the four outputs.
            via.SetPortAInput(0xFA);
            Assert.That(via.ReadByte(RA), Is.EqualTo((byte)0xAA));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Timer1_OneShot_UnderflowSetsIfrAndAssertsIrq()
        {
            MOS6522VIA via = NewChip();
            int trueEdges = 0;
            via.OnInterruptChanged += asserted => { if (asserted) trueEdges++; };

            // Enable Timer 1 in IER (bit 7 set + Timer1 mask)
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            // ACR = 0 (one-shot, no PB7 output)
            via.WriteByte(ACR, 0x00);
            // Load latch low + start with high write: count = 0x0002
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00);

            // The counter shows 2, 1, 0, $FFFF: the time-out is N+2 clocks after the write (R6522 data sheet, Figure 15).
            via.Tick();
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0), "Timer1 IFR bit must be set after underflow");
            Assert.That(trueEdges, Is.GreaterThanOrEqualTo(1), "OnInterruptChanged(true) must fire");
        }

        [Test]
        public void Timer1_OneShot_ReportsOneTimeOut()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.WriteByte(ACR, 0x00); // One-shot
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);

            // First underflow
            via.Tick();
            via.Tick();
            via.Tick();
            // Clear the IFR bit by writing 1 to it
            via.WriteByte(IFR, (byte)IrqFlags.Timer1);

            // Continue ticking many times — no further IFR.T1 should appear in one-shot
            for (int i = 0; i < 100; i++) via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.EqualTo(0), "One-shot must not re-fire");
        }

        [Test]
        public void Timer1_FreeRun_RepeatedlySetsIfr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            // ACR bit 6 = free-run
            via.WriteByte(ACR, 0x40);
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);

            // First underflow
            via.Tick();
            via.Tick();
            via.Tick();
            byte ifr1 = via.ReadByte(IFR);
            Assert.That((ifr1 & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0), "First underflow must set IFR.T1");

            // Acknowledge by writing IFR
            via.WriteByte(IFR, (byte)IrqFlags.Timer1);

            // Reload happened automatically. Tick enough cycles to hit a second underflow:
            // 1, 0, $FFFF again, N+2 clocks (R6522 data sheet, Figure 16)
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr2 = via.ReadByte(IFR);
            Assert.That((ifr2 & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0), "Free-run must re-fire");
        }

        [Test]
        public void Timer1_Pb7Output_TogglesOnUnderflow_InFreeRun()
        {
            MOS6522VIA via = NewChip();
            // ACR bit 7 = PB7 output, bit 6 = free-run → square wave
            via.WriteByte(ACR, 0xC0);
            // Set DDRB so bit 7 reads from PB7State (PB7 output overrides DDRB anyway)
            via.WriteByte(DDRB, 0x80);
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);

            // PB7 is initialised high in Reset, but T1CH write sets PB7State = false.
            byte pb_before = via.ReadByte(RB);
            // Provoke underflow
            via.Tick();
            via.Tick();
            via.Tick();
            byte pb_after_first = via.ReadByte(RB);

            // Provoke another underflow
            via.Tick();
            via.Tick();
            via.Tick();
            byte pb_after_second = via.ReadByte(RB);

            // Square-wave mode toggles PB7 on each underflow.
            Assert.That((pb_after_first & 0x80), Is.Not.EqualTo(pb_before & 0x80),
                "PB7 must toggle on first underflow");
            Assert.That((pb_after_second & 0x80), Is.Not.EqualTo(pb_after_first & 0x80),
                "PB7 must toggle again on second underflow");
        }

        [Test]
        public void Timer1_Ifr_ClearedByReadingT1CL()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);

            via.Tick();
            via.Tick();
            via.Tick();
            byte ifrBefore = via.ReadByte(IFR);
            Assert.That((ifrBefore & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0));

            // Read T1CL — should clear IFR.T1
            via.ReadByte(T1CL);

            byte ifrAfter = via.ReadByte(IFR);
            Assert.That((ifrAfter & (byte)IrqFlags.Timer1), Is.EqualTo(0), "Reading T1C-L must clear IFR.T1");
        }

        [Test]
        public void Timer1_Ifr_ClearedByWritingT1CH()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x00);
            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0));

            // Writing T1C-H restarts the timer and clears IFR.T1
            via.WriteByte(T1CH, 0xFF);

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.EqualTo(0));
        }

        [Test]
        public void Timer1_WritingT1LH_DoesNotStartTimer()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.WriteByte(ACR, 0x00);

            // Load latches but do NOT write T1C-H
            via.WriteByte(T1LL, 0x01);
            via.WriteByte(T1LH, 0x00);

            for (int i = 0; i < 10; i++) via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.EqualTo(0), "Latch-only write must not start timer");
        }

        [Test]
        public void Timer1_WritingT1CH_LoadsAndStartsTimer()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T1CL, 0x02);
            via.WriteByte(T1CH, 0x00); // Loads counter from latches, starts timer

            via.Tick();
            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 2
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Timer2_OneShot_UnderflowSetsIfr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00); // T2 timed mode
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x00);

            via.Tick();
            via.Tick();
            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0));
        }

        [Test]
        public void Timer2_Ifr_ClearedByReadingT2CL()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x00);
            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0));

            via.ReadByte(T2CL);

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.EqualTo(0));
        }

        [Test]
        public void Timer2_Ifr_ClearedByWritingT2CH()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x00);
            via.Tick();
            via.Tick();
            via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0));

            // Writing T2C-H restarts and clears IFR.T2
            via.WriteByte(T2CH, 0xFF);

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.EqualTo(0));
        }

        [Test]
        public void Timer2_PulseCounting_IgnoresTick_DecrementsOnPb6Edge()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer2));
            // ACR bit 5 = pulse counting
            via.WriteByte(ACR, 0x20);
            via.WriteByte(T2CL, 0x02);
            via.WriteByte(T2CH, 0x00);

            // Tick 50 times — counter should NOT decrement
            for (int i = 0; i < 50; i++) via.Tick();
            Assert.That((via.ReadByte(IFR) & (byte)IrqFlags.Timer2), Is.EqualTo(0),
                "Tick must not decrement T2 in pulse-counting mode");

            // Pulse PB6 three times: counter 2 → 1 → 0 → underflow on third
            via.PulsePb6Negative();
            via.PulsePb6Negative();
            via.PulsePb6Negative();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0),
                "Three PB6 negative edges from counter=2 must underflow T2");
        }

        [Test]
        public void Timer2_ReportsOneTimeOut()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer2));
            via.WriteByte(ACR, 0x00);
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x00);
            via.Tick();
            via.Tick();
            via.Tick();
            // Ack
            via.WriteByte(IFR, (byte)IrqFlags.Timer2);

            // Continue ticking — T2 must not re-fire
            for (int i = 0; i < 100; i++) via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // IFR / IER
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ier_WriteWithBit7Set_SetsMaskedBits()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1 | (byte)IrqFlags.Timer2));

            byte ier = via.ReadByte(IER);
            // Bit 7 always reads as 1
            Assert.That((ier & 0x80), Is.EqualTo(0x80));
            Assert.That((ier & (byte)IrqFlags.Timer1), Is.Not.EqualTo(0));
            Assert.That((ier & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0));
        }

        [Test]
        public void Ier_WriteWithBit7Clear_ClearsMaskedBits()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1 | (byte)IrqFlags.Timer2));
            // Now clear Timer1 only
            via.WriteByte(IER, (byte)(ClearEnables | (byte)IrqFlags.Timer1));

            byte ier = via.ReadByte(IER);
            Assert.That((ier & (byte)IrqFlags.Timer1), Is.EqualTo(0), "Timer1 IER bit must be cleared");
            Assert.That((ier & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0), "Timer2 IER bit must remain set");
        }

        [Test]
        public void Ier_ReadAlwaysReturnsBit7Set()
        {
            MOS6522VIA via = NewChip();
            // Even with no enabled bits, bit 7 of IER reads back as 1
            byte ier = via.ReadByte(IER);
            Assert.That((ier & 0x80), Is.EqualTo(0x80));
        }

        [Test]
        public void Ifr_Bit7_ReadsOne_OnlyWhenAnyEnabledFlagSet()
        {
            MOS6522VIA via = NewChip();
            // Force-set IFR.Timer1 but DON'T enable in IER → bit 7 must be 0
            via.TriggerIrq(IrqFlags.Timer1);
            byte ifr1 = via.ReadByte(IFR);
            Assert.That((ifr1 & 0x80), Is.EqualTo(0), "Bit 7 must be 0 when IFR bit is not enabled in IER");

            // Now enable Timer1
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            byte ifr2 = via.ReadByte(IFR);
            Assert.That((ifr2 & 0x80), Is.EqualTo(0x80), "Bit 7 must be 1 when an enabled IFR bit is set");
        }

        [Test]
        public void Ifr_Write_ClearsBitsThatAreSetInWrittenValue()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1 | IrqFlags.Timer2);
            // Clear Timer1 only by writing bit 6 set
            via.WriteByte(IFR, (byte)IrqFlags.Timer1);

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.Timer1), Is.EqualTo(0));
            Assert.That((ifr & (byte)IrqFlags.Timer2), Is.Not.EqualTo(0));
        }

        [Test]
        public void OnInterruptChanged_FiresOnly_OnEnabledBitTransitions()
        {
            MOS6522VIA via = NewChip();
            int trueEdges = 0;
            via.OnInterruptChanged += asserted => { if (asserted) trueEdges++; };

            // Set IFR bit that is NOT enabled in IER → no IRQ edge
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That(trueEdges, Is.EqualTo(0), "Disabled IFR bit must not raise IRQ");

            // Enable Timer1 in IER → IRQ should now assert (CheckIrq runs on IER write)
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            Assert.That(trueEdges, Is.EqualTo(1), "Enabling already-set IFR bit must raise IRQ once");
        }

        [Test]
        public void OnInterruptChanged_DeAssertsWhenLastEnabledFlagClears()
        {
            MOS6522VIA via = NewChip();
            int falseEdges = 0;
            via.OnInterruptChanged += asserted => { if (!asserted) falseEdges++; };

            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.TriggerIrq(IrqFlags.Timer1); // assert

            // Clear IFR.Timer1
            via.WriteByte(IFR, (byte)IrqFlags.Timer1);

            Assert.That(falseEdges, Is.GreaterThanOrEqualTo(1), "IRQ must de-assert when last enabled flag clears");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Handshakes / control lines
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Ca1_ActiveEdge_PerPcr_SetsIfrCa1()
        {
            MOS6522VIA via = NewChip();
            // PCR bit 0 = 1 → CA1 active edge is RISING
            via.WriteByte(PCR, 0x01);
            via.SetCa1(false); // set baseline
            via.SetCa1(true);  // rising → active

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.CA1), Is.Not.EqualTo(0));
        }

        [Test]
        public void Ca2_PulseOutputMode_PulsesLowOnOraWrite()
        {
            MOS6522VIA via = NewChip();
            // PCR bits 3:1 = 101 → CA2 pulse mode (PCR & 0x0E == 0x0A)
            via.WriteByte(PCR, 0x0A);
            int low = 0, high = 0;
            via.OnCa2Output += s => { if (s) high++; else low++; };

            via.WriteByte(RA, 0x00);

            // The pulse is one clock long.
            Assert.That(high, Is.EqualTo(0), "still low");
            via.Tick();
            Assert.That(low, Is.GreaterThanOrEqualTo(1), "CA2 must pulse low on ORA write");
            Assert.That(high, Is.GreaterThanOrEqualTo(1), "CA2 must return high after pulse");
        }

        [Test]
        public void Cb1_ActiveEdge_SetsIfrCb1()
        {
            MOS6522VIA via = NewChip();
            // PCR bit 4 = 0 → CB1 falling edge active (default)
            via.WriteByte(PCR, 0x00);
            via.SetCb1(true);  // baseline high
            via.SetCb1(false); // falling → active

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.CB1), Is.Not.EqualTo(0));
        }

        [Test]
        public void Cb2_InputEdge_SetsIfrCb2()
        {
            MOS6522VIA via = NewChip();
            // PCR bits 7:5 = 010 (CB2 input, positive edge): 0x40
            via.WriteByte(PCR, 0x40);
            via.SetCb2Input(false); // baseline
            via.SetCb2Input(true);  // rising → active

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.CB2), Is.Not.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Shift Register
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Sr_Disabled_WriteHasNoEffect()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.ShiftRegister));
            via.WriteByte(ACR, 0x00); // SRC = 000 = disabled

            int outCount = 0;
            via.OnCb2Output += level => outCount++;

            via.WriteByte(SR, 0x55);

            // Tick a bunch — shift register must remain idle
            for (int i = 0; i < 100; i++) via.Tick();

            Assert.That(outCount, Is.EqualTo(0));
            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.ShiftRegister), Is.EqualTo(0));
        }

        [Test]
        public void Sr_ShiftOutPhi2_ClocksEightBits_AndSetsIfrSr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.ShiftRegister));
            // ACR SRC = 110 (Shift out under PHI2): 0b110 << 2 = 0x18
            via.WriteByte(ACR, 0x18);

            via.WriteByte(SR, 0xAA);

            // PHI2 mode shifts on every Tick (two phases per bit, 8 bits → 16 ticks).
            for (int i = 0; i < 32; i++) via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0),
                "After 8 shifts, IFR.ShiftRegister must be set");
        }

        [Test]
        public void Sr_ShiftIn_ByteFromOutside_FiresIfr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.ShiftRegister));
            // ACR SRC = 011 (Shift in external clock): 0b011 << 2 = 0x0C
            via.WriteByte(ACR, 0x0C);

            via.ReadByte(SR); // asks for eight bits
            for (int bit = 7; bit >= 0; bit--)
            {
                via.SetCb1(false);
                via.SetCb2Input(((0x5A >> bit) & 1) != 0);
                via.Tick();
                via.SetCb1(true);
                via.Tick();
            }

            via.Tick();

            byte ifr = via.ReadByte(IFR);
            Assert.That((ifr & (byte)IrqFlags.ShiftRegister), Is.Not.EqualTo(0));

            // SR holds the byte.
            // Reading SR will start a new shift if active+IFR set; but reading also clears IFR.
            byte sr = via.ReadByte(SR);
            Assert.That(sr, Is.EqualTo((byte)0x5A));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsCorePortRegisters_AndStopsTimers()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(DDRA, 0xFF);
            via.WriteByte(DDRB, 0xFF);
            via.WriteByte(RA, 0xAA);
            via.WriteByte(RB, 0x55);
            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.TriggerIrq(IrqFlags.Timer1);
            via.WriteByte(ACR, 0x40);
            via.WriteByte(T1CL, 0x10);
            via.WriteByte(T1CH, 0x00); // start a free-running timer

            via.Reset();

            Assert.That(via.ReadByte(DDRA), Is.EqualTo((byte)0x00));
            Assert.That(via.ReadByte(DDRB), Is.EqualTo((byte)0x00));
            // IFR mask bits all zero (only bit 7 may be set if any enabled flag — but IER cleared too)
            byte ifr = via.ReadByte(IFR);
            Assert.That((byte)(ifr & (byte)IrqFlags.AllSources), Is.EqualTo((byte)0));
            // IER cleared (bit 7 still reads as 1, but mask bits = 0)
            byte ier = via.ReadByte(IER);
            Assert.That((byte)(ier & (byte)IrqFlags.AllSources), Is.EqualTo((byte)0));

            // Tick many times — timer must stay stopped
            for (int i = 0; i < 200; i++) via.Tick();
            byte ifrPostTick = via.ReadByte(IFR);
            Assert.That((ifrPostTick & (byte)IrqFlags.Timer1), Is.EqualTo(0), "Reset must stop timers");
        }

        [Test]
        public void Reset_DeAssertsInterrupt_IfPreviouslyAsserted()
        {
            MOS6522VIA via = NewChip();
            int falseEdges = 0;
            via.OnInterruptChanged += asserted => { if (!asserted) falseEdges++; };

            via.WriteByte(IER, (byte)(SetEnables | (byte)IrqFlags.Timer1));
            via.TriggerIrq(IrqFlags.Timer1); // IRQ asserted

            via.Reset();

            Assert.That(falseEdges, Is.GreaterThanOrEqualTo(1), "Reset must release the IRQ line");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Chip-browser decoration (retrocore-chip-cli-decoration)
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void ChipRegisterMap_DeclaresSixteenRegistersWithDescriptions()
        {
            RetroCore.Abstractions.Chips.ChipRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(MOS6522VIA),
                    typeof(RetroCore.Abstractions.Chips.ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "MOS6522VIA must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(Register)));

            System.Reflection.FieldInfo[] fields =
                typeof(Register).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.That(fields.Length, Is.EqualTo(16), "6522 has 16 register selectors");

            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? desc =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(desc, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        [Test]
        public void Peek_OnT1CL_DoesNotClearTimer1Flag_ButLiveReadDoes()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);

            // Peek must NOT clear the Timer 1 IFR flag.
            via.PeekByte(T1CL);
            byte ifrAfterPeek = via.PeekByte(IFR);
            Assert.That(ifrAfterPeek & (byte)IrqFlags.Timer1, Is.Not.EqualTo(0),
                "PeekByte(T1CL) must NOT clear the Timer 1 IFR flag");

            // A live read DOES clear it.
            via.ReadByte(T1CL);
            byte ifrAfterRead = via.PeekByte(IFR);
            Assert.That(ifrAfterRead & (byte)IrqFlags.Timer1, Is.EqualTo(0),
                "ReadByte(T1CL) must clear the Timer 1 IFR flag");
        }
    }
}
