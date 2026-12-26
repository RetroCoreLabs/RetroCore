//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Core validation of the MOS 6526 CIA: parallel ports (DDR masking, output and
    /// pull-style input), Timer A/B countdown and underflow flags, the interrupt
    /// control register (mask set/clear, read-clears, IRQ output line), and the
    /// time-of-day clock (BCD increment, read/write latch, alarm), checked against
    /// the 6526 datasheet. The chip is mapped at base 0x0000 with a 16-byte window
    /// so register offsets equal the absolute address.
    /// </summary>
    [TestFixture]
    public class MOS6526CoreTests
    {
        // Register offsets (low 4 bits of the bus address).
        private const uint PRA = 0x00;
        private const uint PRB = 0x01;
        private const uint DDRA = 0x02;
        private const uint DDRB = 0x03;
        private const uint TALO = 0x04;
        private const uint TAHI = 0x05;
        private const uint TBLO = 0x06;
        private const uint TBHI = 0x07;
        private const uint TOD10TH = 0x08;
        private const uint TODSEC = 0x09;
        private const uint TODMIN = 0x0A;
        private const uint TODHR = 0x0B;
        private const uint ICR = 0x0D;
        private const uint CRA = 0x0E;
        private const uint CRB = 0x0F;

        // ICR / control bits.
        private const byte ICR_TA = 0x01;
        private const byte ICR_ALRM = 0x04;
        private const byte ICR_FLG = 0x10;
        private const byte ICR_IR = 0x80;
        private const byte ICR_SET = 0x80;   // write: bit7=1 sets named mask bits
        private const byte CRA_START = 0x01;
        private const byte CRB_ALARM = 0x80;

        private static MOS6526 NewChip()
        {
            MOS6526 cia = new MOS6526("CIA-Test");
            cia.SetAddressRange(0x0000, 0x000F);
            cia.Reset();
            return cia;
        }

        // ── Ports ──

        /// <summary>Writing a port with DDR = all-output raises OnPortWrite with the value.</summary>
        [Test]
        public void PortA_Output_RaisesPortWrite()
        {
            MOS6526 cia = NewChip();
            byte lastValue = 0;
            PortType lastPort = PortType.PORT_B;
            cia.OnPortWrite += (p, v) => { lastPort = p; lastValue = v; };

            cia.WriteByte(DDRA, 0xFF);   // all output
            cia.WriteByte(PRA, 0x55);

            Assert.That(lastPort, Is.EqualTo(PortType.PORT_A));
            Assert.That(lastValue, Is.EqualTo((byte)0x55));
        }

        /// <summary>The board can tell a peek at a port from a register read.</summary>
        [Test]
        public void Peek_IsMarkedAsAPeek_AndAReadIsNot()
        {
            MOS6526 cia = NewChip();
            int peeks = 0;
            int reads = 0;
            cia.OnPortRead += (PortType p, ref byte v) => { if (cia.IsPeeking) peeks++; else reads++; };

            cia.PeekByte(PRA);
            cia.PeekByte(PRB);
            cia.PeekPortB();
            Assert.That(peeks, Is.EqualTo(3));
            Assert.That(reads, Is.EqualTo(0));

            cia.ReadByte(PRB);
            Assert.That(peeks, Is.EqualTo(3));
            Assert.That(reads, Is.EqualTo(1));
        }

        /// <summary>Reading an all-input port returns the host-supplied pin levels.</summary>
        [Test]
        public void PortA_Input_ReturnsExternalPins()
        {
            MOS6526 cia = NewChip();
            cia.OnPortRead += (PortType p, ref byte v) => { if (p == PortType.PORT_A) v = 0x42; };

            cia.WriteByte(DDRA, 0x00);   // all input
            Assert.That(cia.ReadByte(PRA), Is.EqualTo((byte)0x42));
        }

        /// <summary>
        /// DDR masking: output bits come from the latch, input bits from the pins —
        /// read = (input &amp; ~DDR) | (latch &amp; DDR).
        /// </summary>
        [Test]
        public void PortB_DdrMasking_MergesLatchAndPins()
        {
            MOS6526 cia = NewChip();
            cia.OnPortRead += (PortType p, ref byte v) => { if (p == PortType.PORT_B) v = 0x0F; };

            cia.WriteByte(DDRB, 0xF0);   // high nibble output, low nibble input
            cia.WriteByte(PRB, 0xAA);    // latch

            // (0x0F & 0x0F) | (0xAA & 0xF0) = 0x0F | 0xA0 = 0xAF
            Assert.That(cia.ReadByte(PRB), Is.EqualTo((byte)0xAF));
        }

        /// <summary>DDR registers read back what was written.</summary>
        [Test]
        public void Ddr_ReadsBackWrittenValue()
        {
            MOS6526 cia = NewChip();
            cia.WriteByte(DDRA, 0x3C);
            cia.WriteByte(DDRB, 0xC3);
            Assert.That(cia.ReadByte(DDRA), Is.EqualTo((byte)0x3C));
            Assert.That(cia.ReadByte(DDRB), Is.EqualTo((byte)0xC3));
        }

        // ── Timers ──

        /// <summary>Timer A underflow sets ICR bit 0 (TA).</summary>
        [Test]
        public void TimerA_Underflow_SetsIcrTaFlag()
        {
            MOS6526 cia = NewChip();

            cia.WriteByte(TALO, 0x05);
            cia.WriteByte(TAHI, 0x00);
            cia.WriteByte(CRA, CRA_START);   // start, continuous, count φ2

            bool seen = false;
            for (int i = 0; i < 200 && !seen; i++)
            {
                cia.Tick();
                if ((cia.PeekByte(ICR) & ICR_TA) != 0) seen = true;
            }
            Assert.That(seen, Is.True, "Timer A underflow must set ICR bit 0");
        }

        /// <summary>A stopped Timer A does not count down.</summary>
        [Test]
        public void TimerA_Stopped_DoesNotUnderflow()
        {
            MOS6526 cia = NewChip();
            cia.WriteByte(TALO, 0x02);
            cia.WriteByte(TAHI, 0x00);   // loads latch, but timer not started

            for (int i = 0; i < 100; i++) cia.Tick();

            Assert.That(cia.PeekByte(ICR) & ICR_TA, Is.EqualTo(0), "stopped timer must not underflow");
        }

        // ── Interrupts ──

        /// <summary>
        /// The IRQ output line (OnInterruptChanged) asserts only when an enabled
        /// source fires; reading the ICR returns the flags and de-asserts the line.
        /// </summary>
        [Test]
        public void Interrupt_EnabledFlagSource_AssertsIrqLine()
        {
            MOS6526 cia = NewChip();

            bool irqState = false;
            int irqChanges = 0;
            cia.OnInterruptChanged += s => { irqState = s; irqChanges++; };

            // Enable the FLAG interrupt source in the mask.
            cia.WriteByte(ICR, (byte)(ICR_SET | ICR_FLG));

            // Trigger a negative edge on the FLAG pin.
            cia.SetFlagInput(true);
            cia.SetFlagInput(false);

            for (int i = 0; i < 8; i++) cia.Tick();

            Assert.That(irqState, Is.True, "IRQ line should assert for an enabled FLAG interrupt");
            Assert.That(irqChanges, Is.GreaterThanOrEqualTo(1));

            byte icr = cia.ReadByte(ICR);
            Assert.That(icr & ICR_FLG, Is.EqualTo(ICR_FLG), "FLG flag should be set");
            Assert.That(icr & ICR_IR, Is.EqualTo(ICR_IR), "IR (bit 7) should be set while pending");

            // Reading the ICR clears it; a subsequent peek is clean.
            Assert.That(cia.PeekByte(ICR), Is.EqualTo(0), "ICR read must clear pending flags");
        }

        /// <summary>A FLAG edge with the source masked off must NOT assert the IRQ line.</summary>
        [Test]
        public void Interrupt_MaskedSource_DoesNotAssertIrq()
        {
            MOS6526 cia = NewChip();
            bool irqState = false;
            cia.OnInterruptChanged += s => irqState = s;

            // Mask is clear by default — do not enable FLG.
            cia.SetFlagInput(true);
            cia.SetFlagInput(false);
            for (int i = 0; i < 8; i++) cia.Tick();

            Assert.That(irqState, Is.False, "masked source must not assert IRQ");
            // The flag bit is still recorded in the ICR data register though.
            Assert.That(cia.PeekByte(ICR) & ICR_FLG, Is.EqualTo(ICR_FLG));
        }

        // ── Time of day ──

        /// <summary>TOD increments tenths with BCD carry into seconds.</summary>
        [Test]
        public void Tod_TenthsCarryIntoSeconds()
        {
            MOS6526 cia = NewChip();
            cia.SetTodCyclesPerTenth(1);   // one φ2 tick == one tenth, for fast testing

            cia.WriteByte(TOD10TH, 0x00);  // writing tenths starts the clock

            for (int i = 0; i < 10; i++) cia.Tick();   // ten tenths == one second

            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x00), "tenths wrap back to 0");
            Assert.That(cia.ReadByte(TODSEC), Is.EqualTo((byte)0x01), "seconds advance to 1 (BCD)");
        }

        /// <summary>Writing the HOURS register stops the clock until TENTHS is written.</summary>
        [Test]
        public void Tod_WriteHours_StopsClock_TenthsRestarts()
        {
            MOS6526 cia = NewChip();
            cia.SetTodCyclesPerTenth(1);

            cia.WriteByte(TOD10TH, 0x00);   // start
            for (int i = 0; i < 5; i++) cia.Tick();
            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x05));

            cia.WriteByte(TODHR, 0x01);     // writing hours stops the clock
            for (int i = 0; i < 20; i++) cia.Tick();
            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x05), "clock halted while stopped");

            cia.WriteByte(TOD10TH, 0x00);   // writing tenths restarts
            for (int i = 0; i < 3; i++) cia.Tick();
            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x03), "clock running again");
        }

        /// <summary>
        /// Reading HOURS latches all four registers; reads stay frozen until TENTHS
        /// is read, which releases the latch.
        /// </summary>
        [Test]
        public void Tod_ReadHours_LatchesUntilTenthsRead()
        {
            MOS6526 cia = NewChip();
            cia.SetTodCyclesPerTenth(1);
            cia.WriteByte(TOD10TH, 0x00);

            for (int i = 0; i < 3; i++) cia.Tick();   // tenths = 3

            // Reading hours arms the latch.
            cia.ReadByte(TODHR);

            // Advance the live clock while latched.
            for (int i = 0; i < 4; i++) cia.Tick();   // live tenths now 7

            // A latched read of tenths returns the frozen value (3) and releases the latch.
            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x03), "latched tenths frozen at read-hours time");

            // After release, the live value is visible again.
            Assert.That(cia.ReadByte(TOD10TH), Is.EqualTo((byte)0x07), "latch released — live value visible");
        }

        /// <summary>An alarm match raises ICR bit 2 (ALRM).</summary>
        [Test]
        public void Tod_AlarmMatch_RaisesAlarmInterrupt()
        {
            MOS6526 cia = NewChip();
            cia.SetTodCyclesPerTenth(1);

            // Program the alarm (CRB bit 7 routes TOD writes to the alarm registers).
            cia.WriteByte(CRB, CRB_ALARM);
            cia.WriteByte(TODHR, 0x01);     // the clock starts at 1:00:00.0, the alarm at 0:00:00.0
            cia.WriteByte(TODMIN, 0x00);
            cia.WriteByte(TODSEC, 0x00);
            cia.WriteByte(TOD10TH, 0x03);   // alarm tenths = 3 (does not start the clock)
            cia.WriteByte(CRB, 0x00);

            // Start the running clock from 0.
            cia.WriteByte(TOD10TH, 0x00);

            bool alarm = false;
            for (int i = 0; i < 10 && !alarm; i++)
            {
                cia.Tick();
                if ((cia.PeekByte(ICR) & ICR_ALRM) != 0) alarm = true;
            }

            Assert.That(alarm, Is.True, "alarm interrupt (ICR bit 2) must fire when TOD == alarm");
        }

        /// <summary>
        /// The alarm is 0:00:00.0 after a reset and the clock 1:00:00.0, so a clock set to zero meets
        /// the alarm at once (CIA/tod/hammerfist0 of the C64 test programs).
        /// </summary>
        [Test]
        public void Tod_AlarmAfterReset_IsAllZeros()
        {
            MOS6526 cia = NewChip();
            cia.WriteByte(TODMIN, 0x00);
            cia.WriteByte(TODSEC, 0x00);
            cia.WriteByte(TOD10TH, 0x00);
            for (int i = 0; i < 4; i++)
            {
                cia.Tick();
            }
            Assert.That(cia.PeekByte(ICR) & ICR_ALRM, Is.EqualTo(0), "1:00:00.0 is not the alarm");

            cia.WriteByte(TODHR, 0x00);
            for (int i = 0; i < 4; i++)
            {
                cia.Tick();
            }
            Assert.That(cia.PeekByte(ICR) & ICR_ALRM, Is.EqualTo((int)ICR_ALRM), "0:00:00.0 is");
        }

        // ── Reset / debug ──

        /// <summary>Both timers read $FFFF after a reset (C64/autostart/defaults of the C64 test programs).</summary>
        [Test]
        public void Timers_AfterReset_ReadAllOnes()
        {
            MOS6526 cia = NewChip();
            for (uint register = TALO; register <= TBHI; register++)
            {
                Assert.That(cia.ReadByte(register), Is.EqualTo((byte)0xFF), $"register {register}");
            }
        }

        /// <summary>PeekByte never clears the ICR (unlike a real read).</summary>
        [Test]
        public void PeekByte_Icr_IsSideEffectFree()
        {
            MOS6526 cia = NewChip();
            cia.WriteByte(ICR, (byte)(ICR_SET | ICR_FLG));
            cia.SetFlagInput(true);
            cia.SetFlagInput(false);
            for (int i = 0; i < 8; i++) cia.Tick();

            byte peek1 = cia.PeekByte(ICR);
            byte peek2 = cia.PeekByte(ICR);
            Assert.That(peek1, Is.EqualTo(peek2), "peek must not clear the ICR");
            Assert.That(peek1 & ICR_FLG, Is.EqualTo(ICR_FLG));
        }
    }
}
