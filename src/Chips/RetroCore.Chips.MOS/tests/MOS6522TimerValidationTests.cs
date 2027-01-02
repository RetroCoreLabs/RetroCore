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
    /// Deep validation of the MOS 6522 VIA TIMER subsystem (Timer 1 + Timer 2),
    /// checked against the Rockwell R6522 data sheet.
    /// </summary>
    /// <remarks>
    /// Authoritative references used for each assertion:
    ///   - Datasheet "Writing the Timer 1 Register" table (page 2): writing T1C-H
    ///     transfers the low latch into the low counter and RESETS the T1 interrupt
    ///     flag; writing T1L-H ALSO resets the T1 interrupt flag; writing T1L-L does
    ///     NOT touch the flag and does NOT start the timer.
    ///   - Datasheet "Reading the Timer 1 Registers" table (page 2): reading T1C-L
    ///     RESETS the T1 interrupt flag; reading the latches does not.
    ///   - Datasheet "Timer 2 Control" table (page 2): writing T2C-H transfers
    ///     T2L-L → T2C-L and CLEARS the T2 interrupt flag; reading T2C-L clears it.
    ///   - Datasheet "Timer 1 Operating Modes" table (page 4): ACR7/ACR6 select
    ///     one-shot vs free-run and PB7 disabled vs square-wave.
    ///   - Datasheet "T2 Control" (page 4): ACR5=0 → one-shot interval timer,
    ///     ACR5=1 → count PB6 pulses.
    ///   - Datasheet Figures 15 and 16: one-shot gives one interrupt for each write of T1C-H and
    ///     PB7 is low from that write to the time-out; free-run toggles PB7 and gives an interrupt
    ///     at each time-out.
    ///
    /// Clocks: the counter still shows N in the clock after the write, and times out when it goes from 0 to
    /// $FFFF, N+2 clocks after the write (data sheet, Figures 15, 16 and 18). Real 1541 drives read the same
    /// (via1 to via5 programs of the C64 test collection).
    ///
    /// Register offsets (chip mapped at base 0x0000, 16-byte window):
    ///   0=RB  1=RA  2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR  B=ACR  C=PCR  D=IFR  E=IER  F=RANoHandshake
    /// </remarks>
    [TestFixture]
    public class MOS6522TimerValidationTests
    {
        // ── Register offsets ──
        private const uint RB = 0x0;
        private const uint DDRB = 0x2;
        private const uint T1CL = 0x4;
        private const uint T1CH = 0x5;
        private const uint T1LL = 0x6;
        private const uint T1LH = 0x7;
        private const uint T2CL = 0x8;
        private const uint T2CH = 0x9;
        private const uint ACR = 0xB;
        private const uint IFR = 0xD;
        private const uint IER = 0xE;

        // ── ACR timer-mode bits ──
        private const byte Timer1OneShot = 0x00; // ACR7=0 ACR6=0 → single timed interrupt, PB7 disabled
        private const byte Timer1FreeRunning = 0x40; // ACR7=0 ACR6=1 → continuous interrupts, PB7 disabled
        private const byte Timer1OneShotOnPb7 = 0x80; // ACR7=1 ACR6=0 → one-shot + PB7 output pulse
        private const byte Timer1SquareWaveOnPb7 = 0xC0; // ACR7=1 ACR6=1 → continuous + PB7 square wave
        private const byte Timer2CountsPulses = 0x20; // ACR5=1 → count PB6 pulses

        // ── IER bit-7 "set the masked bits" convention ──
        private const byte SetEnables = 0x80;

        private const byte Timer1Flag = (byte)IrqFlags.Timer1; // 0x40
        private const byte Timer2Flag = (byte)IrqFlags.Timer2; // 0x20

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-timer-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        /// <summary>
        /// Tick the chip until the given IFR flag becomes set, up to a sane cap.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="flag">
        /// The flag to wait for, as its bit in the IFR.
        /// </param>
        /// <param name="cap">
        /// The most ticks to wait.
        /// </param>
        /// <returns>
        /// The number of Tick() calls required (0 if already set, -1 if it never set within the cap).
        /// </returns>
        private static int TicksUntilFlag(MOS6522VIA via, byte flag, int cap)
        {
            for (int i = 0; i < cap; i++)
            {
                // Peek the raw IFR (no side effects) so the measurement does not
                // clear the very flag we are waiting on.
                if ((via.PeekByte(IFR) & flag) != 0)
                    return i;
                via.Tick();
            }
            return ((via.PeekByte(IFR) & flag) != 0) ? cap : -1;
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1 — ONE-SHOT mode (ACR6 = 0)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Datasheet: writing T1C-H transfers the low latch into the low counter,
        /// starts the count, and resets the T1 interrupt flag. After loading {hi,lo}
        /// the low/high counter reads back the loaded value before any Tick().
        /// </summary>
        [Test]
        public void T1_OneShot_WriteT1ch_LoadsCounterFromLatch_AndClearsIfr()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);

            // Pre-stage a stale T1 flag so we can prove the T1CH write clears it.
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "precondition: T1 flag staged");

            via.WriteByte(T1CL, 0x34); // low latch
            via.WriteByte(T1CH, 0x12); // high byte → load counter 0x1234, start, clear T1 IFR

            // Counter reads back the loaded value (before the first decrement).
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x12), "T1C-H high counter == loaded high byte");
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0x34), "T1C-L low counter == loaded low byte");

            // Datasheet: write T1C-H resets the T1 interrupt flag.
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0), "T1CH write must clear the T1 IFR flag");
        }

        /// <summary>
        /// Timer 1 started before anything wrote its low latch counts from $xxFF: that is what the latch holds
        /// at power-on, and a reset leaves it (R6522 data sheet, RES). Read from a real 1541C, whose ROM does not
        /// write it either (timera program of the C64 test collection).
        /// </summary>
        [Test]
        public void T1_LowLatch_IsFF_FromPowerOn_AndSurvivesReset()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T1CH, 0x12);
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFF));

            via.WriteByte(T1CL, 0x34);
            via.Reset();
            via.WriteByte(T1CH, 0x12);
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0x34));
        }

        /// <summary>
        /// One-shot: the T1 interrupt flag sets on underflow. The
        /// counter N times out N+2 clocks after the write (data sheet, Figure 15).
        /// </summary>
        [Test]
        public void T1_OneShot_SetsT1FlagOnUnderflow_AtExpectedTick()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);
            via.WriteByte(T1CL, 0x05);
            via.WriteByte(T1CH, 0x00); // counter = 5, start

            int ticks = TicksUntilFlag(via, Timer1Flag, 64);
            // 5, 4, 3, 2, 1, 0, $FFFF
            Assert.That(ticks, Is.EqualTo(7), "one-shot T1 times out after N+2 clocks");
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "T1 IFR set on underflow");
        }

        /// <summary>
        /// One-shot: the counter goes on after the time-out, but raises no second interrupt until T1C-H is
        /// written (data sheet, "Timer 1 One-Shot Mode").
        /// </summary>
        [Test]
        public void T1_OneShot_NoSecondInterrupt()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(SetEnables | Timer1Flag));
            via.WriteByte(ACR, Timer1OneShot);

            int asserts = 0;
            via.OnInterruptChanged += a => { if (a) asserts++; };

            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // counter = 3

            // 3, 2, 1, 0, $FFFF
            int ticks = TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That(ticks, Is.EqualTo(5), "T1 times out after N+2 clocks");

            // Acknowledge by reading T1CL (clears the flag) and keep ticking a full
            // period more.
            via.ReadByte(T1CL);
            for (int i = 0; i < 64; i++) via.Tick();

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0),
                "one-shot T1 must NOT re-fire after a single underflow");
            Assert.That(asserts, Is.EqualTo(1), "exactly one T1 interrupt edge in one-shot mode");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1 — FREE-RUN mode (ACR6 = 1)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Free-run: on underflow the counter reloads from the latch and re-asserts
        /// the T1 flag each period of N+2 clocks (data sheet, Figure 16).
        /// </summary>
        [Test]
        public void T1_FreeRun_ReloadsFromLatch_ReassertsEachPeriod()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1FreeRunning);
            via.WriteByte(T1CL, 0x04);
            via.WriteByte(T1CH, 0x00); // counter = 4, free-run

            // 4, 3, 2, 1, 0, $FFFF
            int first = TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That(first, Is.EqualTo(6), "first time-out after N+2 clocks");

            // Acknowledge by reading T1CL — clears the T1 flag but the timer keeps
            // running because it reloaded from the latch on the underflow.
            via.ReadByte(T1CL);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0), "T1 flag cleared by reading T1CL");

            // Second underflow comes after another full latch period (latch+2 clocks).
            int second = TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That(second, Is.EqualTo(6), "free-run reloads from latch → same period repeats");
        }

        /// <summary>
        /// REGRESSION (BBC Exile raster roll): the one-shot vs free-run decision
        /// is made at UNDERFLOW from the LIVE ACR bit 6 — NOT the value latched when the
        /// timer was armed. A T1 armed in free-run mode must stop its interrupts once the
        /// program switches ACR to one-shot, even without re-arming.
        /// </summary>
        /// <remarks>
        /// Exile: the OS armed System-VIA T1 in continuous mode for its 100 Hz clock,
        /// then the game switched ACR to one-shot (without re-arming). The timer kept
        /// free-running at 100 Hz, and the game's raster-split interrupt beat the 50 Hz
        /// field, so the water-line palette split rolled slowly down the screen. With the
        /// live-ACR decision the timer stops, killing the spurious 100 Hz fires.
        /// </remarks>
        [Test]
        public void T1_AcrSwitchedToOneShotWhileRunning_StopsInterrupts()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1FreeRunning);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // arm continuous, counter = 3

            // Prove it is genuinely free-running: underflow, reload, underflow again.
            Assert.That(TicksUntilFlag(via, Timer1Flag, 32), Is.EqualTo(5), "first time-out after N+2 clocks");
            via.ReadByte(T1CL); // ack
            Assert.That(TicksUntilFlag(via, Timer1Flag, 32), Is.GreaterThan(0), "free-run reloads + re-fires");
            via.ReadByte(T1CL); // ack

            // Switch to one-shot WHILE running, WITHOUT re-arming (the Exile scenario).
            via.WriteByte(ACR, Timer1OneShot);

            // The period under way completes once more, then the interrupts must stop.
            TicksUntilFlag(via, Timer1Flag, 32);
            via.ReadByte(T1CL); // ack the final in-flight underflow
            for (int i = 0; i < 256; i++) via.Tick();

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0),
                "after ACR switched to one-shot, no further interrupt from T1 " +
                "(was: kept free-running at 100 Hz, rolling Exile's raster split)");
        }

        /// <summary>
        /// Free-run with PB7 output (ACR = 0xC0): PB7 toggles on each underflow,
        /// producing a square wave (data sheet, Figure 16).
        /// </summary>
        [Test]
        public void T1_FreeRun_Pb7_TogglesEachUnderflow_SquareWave()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1SquareWaveOnPb7); // ACR7=1 ACR6=1
            via.WriteByte(DDRB, 0x80);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // PB7 driven low by the T1CH write

            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00), "T1CH write drives PB7 low");

            // First underflow → PB7 toggles HIGH.
            TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x80), "PB7 toggles high on 1st underflow");
            via.ReadByte(T1CL); // ack

            // Second underflow → PB7 toggles back LOW (square wave).
            TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00), "PB7 toggles low on 2nd underflow");
        }

        /// <summary>
        /// The PB7 pin level a machine samples: the output register's bit while PB7 is a plain
        /// output, high while it is an input (pulled up), and timer 1's square wave while ACR bit
        /// 7 hands the pin to the timer. The compact Macintosh's sound enable is this pin.
        /// </summary>
        [Test]
        public void PortBPin7_FollowsTheRegister_ThenTimer1_WhenAcrBit7IsSet()
        {
            MOS6522VIA via = NewChip();
            Assert.That(via.PortBPin7, Is.True, "an input pin reads high: pulled up, nothing drives it");

            via.WriteByte(DDRB, 0x80);
            via.WriteByte(RB, 0x00);
            Assert.That(via.PortBPin7, Is.False, "an output pin follows the output register");
            via.WriteByte(RB, 0x80);
            Assert.That(via.PortBPin7, Is.True);

            via.WriteByte(ACR, Timer1SquareWaveOnPb7);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00);
            Assert.That(via.PortBPin7, Is.False, "the T1CH write drives the pin low whatever the register holds");
            TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That(via.PortBPin7, Is.True, "first underflow: the pin toggles high");
            via.ReadByte(T1CL);
            TicksUntilFlag(via, Timer1Flag, 32);
            Assert.That(via.PortBPin7, Is.False, "second underflow: and low again");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1 — IFR flag clear semantics (datasheet read/write tables)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Datasheet "Reading the Timer 1 Registers": reading T1C-L resets the T1
        /// interrupt flag.
        /// </summary>
        [Test]
        public void T1_ReadingT1cl_ClearsT1Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.ReadByte(T1CL); // side-effecting read

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0), "reading T1C-L must clear the T1 IFR flag");
        }

        /// <summary>
        /// Datasheet "Writing the Timer 1 Register": writing T1C-H resets the T1
        /// interrupt flag.
        /// </summary>
        [Test]
        public void T1_WritingT1ch_ClearsT1Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1CH, 0x00);

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0), "writing T1C-H must clear the T1 IFR flag");
        }

        /// <summary>
        /// Datasheet: writing T1L-L (low-order latch) does NOT start the timer and
        /// does NOT touch the interrupt flag. We prove "does not start" by showing no
        /// underflow occurs over a long run after only a T1L-L (and T1L-H) write.
        /// </summary>
        [Test]
        public void T1_WritingLatches_DoesNotStartTimer()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);

            via.WriteByte(T1LL, 0x02); // low latch only
            via.WriteByte(T1LH, 0x00); // high latch only — NO counter load, NO start

            // No T1C-H write happened, so the timer must be idle: no underflow ever.
            for (int i = 0; i < 256; i++) via.Tick();
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0),
                "latch writes (T1LL/T1LH) must NOT start the timer");
        }

        /// <summary>
        /// Datasheet "Writing the Timer 1 Register": writing T1L-L does NOT reset the
        /// T1 interrupt flag (only T1C-H and T1L-H do).
        /// </summary>
        [Test]
        public void T1_WritingT1ll_DoesNotClearT1Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1LL, 0x55); // low-order latch write

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0),
                "writing T1L-L must NOT clear the T1 IFR flag");
        }

        /// <summary>
        /// Writing T1L-H (the high-order latch, register offset 7) RESETS the T1 interrupt flag.
        /// </summary>
        /// <remarks>
        /// The Rockwell datasheet "Writing the Timer 1 Register" table (page 2) lists, for the T1L-H
        /// address: "Write high order latch / Reset T1 interrupt flag". MOS Technology's data sheet of
        /// 1977 (pages 6 and 13) says the same. Synertek's application note AN5 (page 2) says that it
        /// does not clear the flag; chips of MOS and Synertek clear it (test program via_t1irqack).
        /// </remarks>
        [Test]
        public void T1_WritingT1lh_ClearsT1Ifr_PerDatasheet()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1LH, 0x00); // high-order latch write

            Assert.That((via.PeekByte(IFR) & Timer1Flag), Is.EqualTo(0),
                "writing T1L-H MUST clear the T1 IFR flag (datasheet page 2)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 2 — ONE-SHOT timed mode (ACR5 = 0)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// T2 timed mode: counter counts down from {T2CH,T2CL}; underflow sets the
        /// T2 interrupt flag N+2 clocks after the write (data sheet, Figure 18).
        /// </summary>
        [Test]
        public void T2_TimedMode_CountsDown_SetsT2FlagOnUnderflow()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00); // ACR5 = 0 → timed mode
            via.WriteByte(T2CL, 0x06);
            via.WriteByte(T2CH, 0x00); // counter = 6, start

            int ticks = TicksUntilFlag(via, Timer2Flag, 64);
            Assert.That(ticks, Is.EqualTo(8), "T2 times out after N+2 clocks");
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.Not.EqualTo(0), "T2 IFR set on underflow");
        }

        /// <summary>
        /// Datasheet "Timer 2 Control": reading T2C-L clears the T2 interrupt flag.
        /// </summary>
        [Test]
        public void T2_ReadingT2cl_ClearsT2Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer2);
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.Not.EqualTo(0), "precondition: T2 flag set");

            via.ReadByte(T2CL); // side-effecting read

            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.EqualTo(0), "reading T2C-L must clear the T2 IFR flag");
        }

        /// <summary>
        /// Datasheet "Timer 2 Control": writing T2C-H transfers T2L-L → T2C-L and
        /// clears the T2 interrupt flag, loading the counter from {value, latched-low}.
        /// </summary>
        [Test]
        public void T2_WritingT2ch_ClearsT2Ifr_AndLoadsCounter()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00); // timed mode
            via.TriggerIrq(IrqFlags.Timer2);
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.Not.EqualTo(0), "precondition: T2 flag set");

            via.WriteByte(T2CL, 0x78); // low latch
            via.WriteByte(T2CH, 0x56); // load counter 0x5678, clear T2 IFR

            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.EqualTo(0), "writing T2C-H must clear the T2 IFR flag");
            // Counter loaded from {0x56, 0x78}.
            Assert.That(via.ReadByte(T2CH), Is.EqualTo((byte)0x56), "T2C-H high counter == loaded high byte");
            Assert.That(via.PeekByte(T2CL), Is.EqualTo((byte)0x78), "T2C-L low counter == transferred low latch");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 2 — PB6 pulse-counting mode (ACR5 = 1)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Datasheet "T2 Control": with ACR5 = 1, Timer 2 decrements on PB6 negative
        /// edges (not on the system clock). Verify the counter decrements one per
        /// PB6 negative edge and underflows after N+1 edges.
        /// </summary>
        [Test]
        public void T2_PulseCount_DecrementsOnPb6NegativeEdges()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer2CountsPulses); // ACR5 = 1 → count PB6 pulses
            via.WriteByte(T2CL, 0x03);
            via.WriteByte(T2CH, 0x00); // counter = 3

            // System Tick() must NOT decrement T2 in pulse-count mode.
            for (int i = 0; i < 50; i++) via.Tick();
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.EqualTo(0),
                "T2 must not count system ticks in PB6 pulse-count mode");

            // Each PB6 negative edge decrements: 3 → 2 → 1 → 0 → underflow on the 4th.
            via.PulsePb6Negative(); // 3 → 2
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.EqualTo(0), "no underflow after 1 edge");
            via.PulsePb6Negative(); // 2 → 1
            via.PulsePb6Negative(); // 1 → 0
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.EqualTo(0), "no underflow after 3 edges");
            via.PulsePb6Negative(); // 0 → underflow
            Assert.That((via.PeekByte(IFR) & Timer2Flag), Is.Not.EqualTo(0),
                "T2 underflows on the (N+1)-th PB6 negative edge");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Counter read-back values after load / after N ticks
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// After loading T1 with 0x00FF the counter must read 0x00FC four clocks after the write: it shows the
        /// loaded value for one clock and then counts down (data sheet, Figure 15).
        /// </summary>
        [Test]
        public void T1_CounterValue_DecrementsByOnePerTick()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);
            via.WriteByte(T1CL, 0xFF);
            via.WriteByte(T1CH, 0x00); // counter = 0x00FF

            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFF), "low counter right after load");
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high counter right after load");

            via.Tick(); // still 0xFF
            via.Tick();
            via.Tick();
            via.Tick();

            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFC), "one clock at 0xFF, then 3 down");
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high byte unchanged for small decrement");
        }

        /// <summary>
        /// High-byte borrow: loading 0x0100 gives 0x00FF two clocks after the write,
        /// exercising the borrow from the high counter byte into the low byte.
        /// </summary>
        [Test]
        public void T1_CounterValue_BorrowsAcrossHighByte()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);
            via.WriteByte(T1CL, 0x00);
            via.WriteByte(T1CH, 0x01); // counter = 0x0100

            via.Tick(); // still 0x0100
            via.Tick(); // 0x0100 → 0x00FF

            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high byte borrowed down to 0x00");
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFF), "low byte rolled to 0xFF");
        }

        // ─────────────────────────────────────────────────────────────────────
        // What the counters do after the time-out. Read from real 1541 drives by the programs named here,
        // which are part of the C64 test collection.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Timer 1 goes on from its latch in one-shot mode as well (via1 and via2 programs).
        /// </summary>
        /// <param name="mode">
        /// The ACR.
        /// </param>
        [TestCase(Timer1OneShot)]
        [TestCase(Timer1FreeRunning)]
        public void T1_AfterTheTimeOut_CountsDownFromTheLatchAgain(byte mode)
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, mode);
            via.WriteByte(T1CL, 0x01);
            via.WriteByte(T1CH, 0x02);
            via.WriteByte(T1LH, 0x00); // the next turn is from 0x0001
            for (int i = 0; i < 0x0201 + 1; i++) via.Tick();

            ushort[] expected = { 0x0000, 0xFFFF, 0x0001, 0x0000, 0xFFFF, 0x0001 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(Counter(via, T1CL, T1CH), Is.EqualTo(expected[i]), $"clock {i}");
                via.Tick();
            }
        }

        /// <summary>
        /// Timer 2 counts on from $FFFF; it has no latch to go back to (data sheet, "the counter will continue
        /// to decrement").
        /// </summary>
        [Test]
        public void T2_AfterTheTimeOut_CountsOnFromFFFF()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x00);
            for (int i = 0; i < 5; i++) via.Tick(); // 1, 0, $FFFF, $FFFE, $FFFD

            Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(0xFFFD));
        }

        /// <summary>
        /// The high latch shows what the write to T1C-H put there (data sheet, "Writing the Timer 1
        /// Registers": T1C-H writes into the high order latch too).
        /// </summary>
        [Test]
        public void T1_WritingT1ch_AlsoWritesTheHighLatch()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T1LH, 0x11);
            via.WriteByte(T1CH, 0x22);

            Assert.That(via.ReadByte(T1LH), Is.EqualTo((byte)0x22));
        }

        /// <summary>
        /// A timer whose one interrupt is spent stays quiet when it is switched to free-running; T1C-H has to
        /// be written first (via3a program, tests F and H).
        /// </summary>
        [Test]
        public void T1_SwitchedToFreeRunAfterItsOneInterrupt_StaysQuiet()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, Timer1OneShot);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00);
            Assert.That(TicksUntilFlag(via, Timer1Flag, 32), Is.EqualTo(5));
            via.ReadByte(T1CL);

            via.WriteByte(ACR, Timer1FreeRunning);
            Assert.That(TicksUntilFlag(via, Timer1Flag, 64), Is.EqualTo(-1), "quiet without a write to T1C-H");

            via.WriteByte(T1CH, 0x00);
            Assert.That(TicksUntilFlag(via, Timer1Flag, 32), Is.EqualTo(5));
        }

        /// <summary>
        /// PB7 turns over at the time-out in one-shot mode too: high from before the output was switched on,
        /// so low after it, and high again when the output is switched off (via10 to via13 programs, test D).
        /// </summary>
        [Test]
        public void T1_OneShot_Pb7SwitchedOnWhileCounting_GoesLowAtTheTimeOut()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00);
            via.WriteByte(ACR, Timer1OneShotOnPb7);
            Assert.That(via.PortBPin7, Is.True, "the write to T1C-H came before the output was on");

            Assert.That(TicksUntilFlag(via, Timer1Flag, 32), Is.EqualTo(5));
            Assert.That(via.PortBPin7, Is.False);

            via.WriteByte(ACR, Timer1OneShot);
            via.WriteByte(ACR, Timer1OneShotOnPb7);
            Assert.That(via.PortBPin7, Is.True);
        }

        /// <summary>
        /// Timer 2 sees ACR bit 5 a clock late, when it stops counting clocks and when it begins again (via9
        /// program, which switches it over and over).
        /// </summary>
        [Test]
        public void T2_SeesTheChoiceOfClocksOrPulsesOneClockLate()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T2CL, 0x00);
            via.WriteByte(T2CH, 0x01);
            via.Tick(); // 0x0100
            via.Tick(); // 0x00FF
            via.WriteByte(ACR, Timer2CountsPulses);
            via.Tick();
            Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(0x00FE), "one more clock is counted");
            via.Tick();
            via.Tick();
            Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(0x00FE), "then it waits for pulses");

            via.WriteByte(ACR, 0x00);
            via.Tick();
            Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(0x00FE), "the first clock is not counted");
            via.Tick();
            Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(0x00FD));
        }

        /// <summary>
        /// As the clock of the shift register the low byte of timer 2 goes back to its latch after $FF, and the
        /// high byte goes down by one each time (via20 and via21 programs).
        /// </summary>
        [Test]
        public void T2_AsTheShiftRegistersClock_ReloadsItsLowByte()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x10); // free-running shift register
            via.WriteByte(T2CL, 0x01);
            via.WriteByte(T2CH, 0x01);

            ushort[] expected = { 0x0101, 0x0101, 0x0100, 0x00FF, 0x0001, 0x0000, 0xFFFF, 0xFF01 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(Counter(via, T2CL, T2CH), Is.EqualTo(expected[i]), $"clock {i}");
                Assert.That((via.PeekByte(IFR) & Timer2Flag) != 0, Is.EqualTo(i >= 6), $"flag in clock {i}");
                via.Tick();
            }
        }

        private static ushort Counter(MOS6522VIA via, uint low, uint high)
        {
            return (ushort)((via.PeekByte(high) << 8) | via.PeekByte(low));
        }
    }
}
