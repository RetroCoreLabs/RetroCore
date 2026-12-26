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
    /// cross-checked against BOTH the Rockwell R6522 datasheet AND MAME
    /// (src/devices/machine/6522via.cpp).
    ///
    /// Authoritative references used for each assertion:
    ///   • Datasheet "Writing the Timer 1 Register" table (page 2): writing T1C-H
    ///     transfers the low latch into the low counter and RESETS the T1 interrupt
    ///     flag; writing T1L-H ALSO resets the T1 interrupt flag; writing T1L-L does
    ///     NOT touch the flag and does NOT start the timer.
    ///   • Datasheet "Reading the Timer 1 Registers" table (page 2): reading T1C-L
    ///     RESETS the T1 interrupt flag; reading the latches does not.
    ///   • Datasheet "Timer 2 Control" table (page 2): writing T2C-H transfers
    ///     T2L-L → T2C-L and CLEARS the T2 interrupt flag; reading T2C-L clears it.
    ///   • Datasheet "Timer 1 Operating Modes" table (page 4): ACR7/ACR6 select
    ///     one-shot vs free-run and PB7 disabled vs square-wave.
    ///   • Datasheet "T2 Control" (page 4): ACR5=0 → one-shot interval timer,
    ///     ACR5=1 → count PB6 pulses.
    ///   • MAME t1_tick (6522via.cpp:528-550): one-shot clears m_t1_active (stops),
    ///     drives PB7 high; continuous toggles PB7 and re-arms. Both raise INT_T1.
    ///   • MAME write T1CH (6522via.cpp:919-935): clears INT_T1, PB7→0, arms timer.
    ///   • MAME write T1LH (6522via.cpp:913-917): clears INT_T1 only.
    ///
    /// IMPORTANT TIMING MODEL: our implementation is a per-tick counter that
    /// decrements first and tests for &lt; 0 (Timer.Clock()). Loading the counter
    /// with value N therefore underflows on the (N+1)-th Tick():
    ///   N → N-1 → ... → 0 → -1 (=underflow). The tests below measure the exact
    /// number of ticks to underflow rather than asserting an a-priori period, so
    /// they validate the counter/latch/reload semantics independent of the exact
    /// off-by-one period convention.
    ///
    /// Register offsets (chip mapped at base 0x0000, 16-byte window):
    ///   0=RB  1=RA  2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR  B=ACR  C=PCR  D=IFR  E=IER  F=RA_ALT
    /// </summary>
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
        private const byte ACR_T1_ONESHOT = 0x00; // ACR7=0 ACR6=0 → single timed interrupt, PB7 disabled
        private const byte ACR_T1_FREERUN = 0x40; // ACR7=0 ACR6=1 → continuous interrupts, PB7 disabled
        private const byte ACR_T1_PB7_ONESHOT = 0x80; // ACR7=1 ACR6=0 → one-shot + PB7 output pulse
        private const byte ACR_T1_PB7_SQUARE = 0xC0; // ACR7=1 ACR6=1 → continuous + PB7 square wave
        private const byte ACR_T2_PB6_COUNT = 0x20; // ACR5=1 → count PB6 pulses

        // ── IER bit-7 "set the masked bits" convention ──
        private const byte IER_SET = 0x80;

        private const byte T1_FLAG = (byte)IrqFlags.Timer1; // 0x40
        private const byte T2_FLAG = (byte)IrqFlags.Timer2; // 0x20

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-timer-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        /// <summary>
        /// Tick the chip until the given IFR flag becomes set, up to a sane cap.
        /// Returns the number of Tick() calls required (0 if already set, -1 if it
        /// never set within the cap).
        /// </summary>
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
            via.WriteByte(ACR, ACR_T1_ONESHOT);

            // Pre-stage a stale T1 flag so we can prove the T1CH write clears it.
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "precondition: T1 flag staged");

            via.WriteByte(T1CL, 0x34); // low latch
            via.WriteByte(T1CH, 0x12); // high byte → load counter 0x1234, start, clear T1 IFR

            // Counter reads back the loaded value (before the first decrement).
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x12), "T1C-H high counter == loaded high byte");
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0x34), "T1C-L low counter == loaded low byte");

            // Datasheet: write T1C-H resets the T1 interrupt flag.
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0), "T1CH write must clear the T1 IFR flag");
        }

        /// <summary>
        /// One-shot: the T1 interrupt flag sets on underflow. With our decrement-first
        /// model, counter N underflows on the (N+1)-th Tick(). Verify exact tick count.
        /// </summary>
        [Test]
        public void T1_OneShot_SetsT1FlagOnUnderflow_AtExpectedTick()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_ONESHOT);
            via.WriteByte(T1CL, 0x05);
            via.WriteByte(T1CH, 0x00); // counter = 5, start

            int ticks = TicksUntilFlag(via, T1_FLAG, 64);
            // 5 → 4 → 3 → 2 → 1 → 0 → underflow: 6 ticks (N+1).
            Assert.That(ticks, Is.EqualTo(6), "one-shot T1 underflows on the (N+1)-th tick");
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "T1 IFR set on underflow");
        }

        /// <summary>
        /// One-shot: after underflow the timer STOPS — it does NOT reload from the
        /// latch and must not raise a second interrupt. MAME t1_tick sets
        /// m_t1_active = 0 in the non-continuous branch.
        /// </summary>
        [Test]
        public void T1_OneShot_DoesNotReload_NoSecondInterrupt()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(IER, (byte)(IER_SET | T1_FLAG));
            via.WriteByte(ACR, ACR_T1_ONESHOT);

            int asserts = 0;
            via.OnInterruptChanged += a => { if (a) asserts++; };

            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // counter = 3

            // Reach the underflow (3 → 2 → 1 → 0 → underflow = 4 ticks).
            int ticks = TicksUntilFlag(via, T1_FLAG, 32);
            Assert.That(ticks, Is.EqualTo(4), "T1 underflow at N+1 ticks");

            // Acknowledge by reading T1CL (clears the flag) and keep ticking a full
            // period more. One-shot must NOT reload → no second interrupt.
            via.ReadByte(T1CL);
            for (int i = 0; i < 64; i++) via.Tick();

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0),
                "one-shot T1 must NOT re-fire after a single underflow (no reload)");
            Assert.That(asserts, Is.EqualTo(1), "exactly one T1 interrupt edge in one-shot mode");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 1 — FREE-RUN mode (ACR6 = 1)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Free-run: on underflow the counter reloads from the latch and re-asserts
        /// the T1 flag each period (continuous interrupts). MAME t1_tick re-arms in
        /// the T1_CONTINUOUS branch.
        /// </summary>
        [Test]
        public void T1_FreeRun_ReloadsFromLatch_ReassertsEachPeriod()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_FREERUN);
            via.WriteByte(T1CL, 0x04);
            via.WriteByte(T1CH, 0x00); // counter = 4, free-run

            // First underflow at N+1 = 5 ticks.
            int first = TicksUntilFlag(via, T1_FLAG, 32);
            Assert.That(first, Is.EqualTo(5), "first free-run underflow at N+1 ticks");

            // Acknowledge by reading T1CL — clears the T1 flag but the timer keeps
            // running because it reloaded from the latch on the underflow.
            via.ReadByte(T1CL);
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0), "T1 flag cleared by reading T1CL");

            // Second underflow comes after another full latch period (= latch+1 ticks).
            int second = TicksUntilFlag(via, T1_FLAG, 32);
            Assert.That(second, Is.EqualTo(5), "free-run reloads from latch → same period repeats");
        }

        /// <summary>
        /// REGRESSION (BBC Exile raster roll): the one-shot vs free-run reload decision
        /// is made at UNDERFLOW from the LIVE ACR bit 6 — NOT the value latched when the
        /// timer was armed. A T1 armed in free-run mode must STOP reloading once the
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
        public void T1_AcrSwitchedToOneShotWhileRunning_StopsReloading()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_FREERUN);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // arm continuous, counter = 3

            // Prove it is genuinely free-running: underflow, reload, underflow again.
            Assert.That(TicksUntilFlag(via, T1_FLAG, 32), Is.EqualTo(4), "first free-run underflow at N+1 ticks");
            via.ReadByte(T1CL); // ack
            Assert.That(TicksUntilFlag(via, T1_FLAG, 32), Is.GreaterThan(0), "free-run reloads + re-fires");
            via.ReadByte(T1CL); // ack

            // Switch to one-shot WHILE running, WITHOUT re-arming (the Exile scenario).
            via.WriteByte(ACR, ACR_T1_ONESHOT);

            // The in-flight period completes once more, then the timer must STOP.
            TicksUntilFlag(via, T1_FLAG, 32);
            via.ReadByte(T1CL); // ack the final in-flight underflow
            for (int i = 0; i < 256; i++) via.Tick();

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0),
                "after ACR switched to one-shot, T1 must stop reloading — no further interrupt " +
                "(was: kept free-running at 100 Hz, rolling Exile's raster split)");
        }

        /// <summary>
        /// Free-run with PB7 output (ACR = 0xC0): PB7 toggles on each underflow,
        /// producing a square wave. MAME t1_tick toggles m_t1_pb7 in continuous mode.
        /// </summary>
        [Test]
        public void T1_FreeRun_Pb7_TogglesEachUnderflow_SquareWave()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_PB7_SQUARE); // ACR7=1 ACR6=1
            via.WriteByte(DDRB, 0x80);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00); // PB7 driven low by the T1CH write

            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x00), "T1CH write drives PB7 low");

            // First underflow → PB7 toggles HIGH.
            TicksUntilFlag(via, T1_FLAG, 32);
            Assert.That((via.ReadByte(RB) & 0x80), Is.EqualTo(0x80), "PB7 toggles high on 1st underflow");
            via.ReadByte(T1CL); // ack

            // Second underflow → PB7 toggles back LOW (square wave).
            TicksUntilFlag(via, T1_FLAG, 32);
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

            via.WriteByte(ACR, ACR_T1_PB7_SQUARE);
            via.WriteByte(T1CL, 0x03);
            via.WriteByte(T1CH, 0x00);
            Assert.That(via.PortBPin7, Is.False, "the T1CH write drives the pin low whatever the register holds");
            TicksUntilFlag(via, T1_FLAG, 32);
            Assert.That(via.PortBPin7, Is.True, "first underflow: the pin toggles high");
            via.ReadByte(T1CL);
            TicksUntilFlag(via, T1_FLAG, 32);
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
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.ReadByte(T1CL); // side-effecting read

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0), "reading T1C-L must clear the T1 IFR flag");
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
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1CH, 0x00);

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0), "writing T1C-H must clear the T1 IFR flag");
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
            via.WriteByte(ACR, ACR_T1_ONESHOT);

            via.WriteByte(T1LL, 0x02); // low latch only
            via.WriteByte(T1LH, 0x00); // high latch only — NO counter load, NO start

            // No T1C-H write happened, so the timer must be idle: no underflow ever.
            for (int i = 0; i < 256; i++) via.Tick();
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0),
                "latch writes (T1LL/T1LH) must NOT start the timer");
        }

        /// <summary>
        /// Datasheet "Writing the Timer 1 Register": writing T1L-L does NOT reset the
        /// T1 interrupt flag (only T1C-H and T1L-H do). MAME write T1LL
        /// (6522via.cpp:909-911) only stores m_t1ll.
        /// </summary>
        [Test]
        public void T1_WritingT1ll_DoesNotClearT1Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1LL, 0x55); // low-order latch write

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0),
                "writing T1L-L must NOT clear the T1 IFR flag");
        }

        /// <summary>
        /// DATASHEET-CORRECT (and MAME-correct) behavior: writing T1L-H (the
        /// high-order latch, register offset 7) RESETS the T1 interrupt flag.
        ///
        /// NOTE: the task brief claimed "T1LH does NOT clear IFR" — that claim is
        /// WRONG. The Rockwell datasheet "Writing the Timer 1 Register" table
        /// (page 2) lists, for the T1L-H address: "Write high order latch / Reset T1
        /// interrupt flag". MAME write T1LH (6522via.cpp:913-917) calls
        /// clear_int(INT_T1). Our implementation (MOS6522VIA.cs:511) also clears it.
        /// This test therefore asserts the datasheet/MAME truth, not the brief's
        /// mistaken claim.
        /// </summary>
        [Test]
        public void T1_WritingT1lh_ClearsT1Ifr_PerDatasheetAndMame()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer1);
            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.Not.EqualTo(0), "precondition: T1 flag set");

            via.WriteByte(T1LH, 0x00); // high-order latch write

            Assert.That((via.PeekByte(IFR) & T1_FLAG), Is.EqualTo(0),
                "writing T1L-H MUST clear the T1 IFR flag (datasheet page 2 + MAME clear_int)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Timer 2 — ONE-SHOT timed mode (ACR5 = 0)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// T2 timed mode: counter counts down from {T2CH,T2CL}; underflow sets the
        /// T2 interrupt flag at the (N+1)-th tick.
        /// </summary>
        [Test]
        public void T2_TimedMode_CountsDown_SetsT2FlagOnUnderflow()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, 0x00); // ACR5 = 0 → timed mode
            via.WriteByte(T2CL, 0x06);
            via.WriteByte(T2CH, 0x00); // counter = 6, start

            int ticks = TicksUntilFlag(via, T2_FLAG, 64);
            Assert.That(ticks, Is.EqualTo(7), "T2 timed-mode underflow at N+1 ticks");
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.Not.EqualTo(0), "T2 IFR set on underflow");
        }

        /// <summary>
        /// Datasheet "Timer 2 Control": reading T2C-L clears the T2 interrupt flag.
        /// </summary>
        [Test]
        public void T2_ReadingT2cl_ClearsT2Ifr()
        {
            MOS6522VIA via = NewChip();
            via.TriggerIrq(IrqFlags.Timer2);
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.Not.EqualTo(0), "precondition: T2 flag set");

            via.ReadByte(T2CL); // side-effecting read

            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.EqualTo(0), "reading T2C-L must clear the T2 IFR flag");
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
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.Not.EqualTo(0), "precondition: T2 flag set");

            via.WriteByte(T2CL, 0x78); // low latch
            via.WriteByte(T2CH, 0x56); // load counter 0x5678, clear T2 IFR

            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.EqualTo(0), "writing T2C-H must clear the T2 IFR flag");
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
            via.WriteByte(ACR, ACR_T2_PB6_COUNT); // ACR5 = 1 → count PB6 pulses
            via.WriteByte(T2CL, 0x03);
            via.WriteByte(T2CH, 0x00); // counter = 3

            // System Tick() must NOT decrement T2 in pulse-count mode.
            for (int i = 0; i < 50; i++) via.Tick();
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.EqualTo(0),
                "T2 must not count system ticks in PB6 pulse-count mode");

            // Each PB6 negative edge decrements: 3 → 2 → 1 → 0 → underflow on the 4th.
            via.PulsePb6Negative(); // 3 → 2
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.EqualTo(0), "no underflow after 1 edge");
            via.PulsePb6Negative(); // 2 → 1
            via.PulsePb6Negative(); // 1 → 0
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.EqualTo(0), "no underflow after 3 edges");
            via.PulsePb6Negative(); // 0 → underflow
            Assert.That((via.PeekByte(IFR) & T2_FLAG), Is.Not.EqualTo(0),
                "T2 underflows on the (N+1)-th PB6 negative edge");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Counter read-back values after load / after N ticks
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// After loading T1 with 0x00FF and ticking 3 times, the counter must read
        /// 0x00FC (each Tick() decrements by exactly one).
        /// </summary>
        [Test]
        public void T1_CounterValue_DecrementsByOnePerTick()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_ONESHOT);
            via.WriteByte(T1CL, 0xFF);
            via.WriteByte(T1CH, 0x00); // counter = 0x00FF

            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFF), "low counter right after load");
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high counter right after load");

            via.Tick();
            via.Tick();
            via.Tick();

            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFC), "3 ticks → 0xFF - 3 = 0xFC");
            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high byte unchanged for small decrement");
        }

        /// <summary>
        /// High-byte borrow: loading 0x0100 and ticking once decrements to 0x00FF,
        /// exercising the borrow from the high counter byte into the low byte.
        /// </summary>
        [Test]
        public void T1_CounterValue_BorrowsAcrossHighByte()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_T1_ONESHOT);
            via.WriteByte(T1CL, 0x00);
            via.WriteByte(T1CH, 0x01); // counter = 0x0100

            via.Tick(); // 0x0100 → 0x00FF

            Assert.That(via.ReadByte(T1CH), Is.EqualTo((byte)0x00), "high byte borrowed down to 0x00");
            Assert.That(via.PeekByte(T1CL), Is.EqualTo((byte)0xFF), "low byte rolled to 0xFF");
        }
    }
}
