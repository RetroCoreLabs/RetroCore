//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.PIT;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    [TestFixture]
    public class I8253Tests
    {
        private const uint C0 = 0x40;
        private const uint Ctrl = 0x43;

        private static readonly SchedulerTick Tick = default;

        // Control word: counter 0, LSB+MSB read/load, binary, given mode (0-5).
        private static byte Ctl0LsbMsb(int mode) => (byte)(0x30 | ((mode & 0x07) << 1));

        private static void Program(I8253 pit, int mode, ushort count)
        {
            pit.WritePort(Ctrl, Ctl0LsbMsb(mode));
            pit.WritePort(C0, (byte)(count & 0xFF));
            pit.WritePort(C0, (byte)(count >> 8));
        }

        private static void ClockN(I8253 pit, int n)
        {
            for (int i = 0; i < n; i++)
                pit.Clock(Tick);
        }

        [Test]
        public void Construction_maps_four_ports()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            Assert.That(pit.StartPort, Is.EqualTo(0x40u));
            Assert.That(pit.EndPort, Is.EqualTo(0x43u));
            Assert.That(pit.IsMappedPort(0x43), Is.True);
            Assert.That(pit.IsMappedPort(0x44), Is.False);
        }

        /// <summary>
        /// IBM 5170 refresh-timer sequence: counter 1, LSB-only read/load, mode 2, count
        /// 18 written as a single low byte. The OUT must pulse (the AT POST polls port-0x61
        /// bit 4, driven by this OUT, to confirm DRAM refresh is alive). Proves the chip is
        /// correct in isolation — so an in-machine failure is a CPU-cycle/timing issue, not
        /// the PIT.
        /// </summary>
        [Test]
        public void Mode2_lsb_only_single_byte_count_pulses_out()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            int lowPulses = 0;
            pit.OnClockOut += (id, s) => { if (id == 1 && !s) lowPulses++; };
            pit.SetGate(1, true);

            pit.WritePort(Ctrl, 0x54);   // counter 1, RW=LSB-only, mode 2, binary
            pit.WritePort(0x41, 0x12);   // count = 18, written as one low byte
            ClockN(pit, 60);             // ~3 periods of 18

            Assert.That(lowPulses, Is.GreaterThan(0), "mode 2 with an LSB-only count load must pulse OUT");
        }

        /// <summary>
        /// Reproduces the IBM 5170 / Award DRAM-refresh hang: a counter running with a large
        /// value (non-zero high byte) is reloaded LSB-only with a small count and NO new
        /// control word (exactly what the AT refresh-timer reprogram does). The LSB load must
        /// clear the high byte (count = the low byte) so the counter reaches terminal count;
        /// the old code inherited the running high byte and the counter never pulsed.
        /// (Intel 8254 data sheet, page 5: the two count register bytes are cleared when the
        /// counter is programmed, so with a one-byte count "the other byte will be zero".)
        /// </summary>
        [Test]
        public void Lsb_only_reload_midcount_clears_high_byte_and_reaches_tc()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            pit.SetGate(1, true);
            pit.WritePort(Ctrl, 0x54);   // counter 1, LSB-only, mode 2
            pit.WritePort(0x41, 0x00);   // count 0 → runs as 65536, so the high byte goes non-zero
            ClockN(pit, 300);
            Assert.That(pit.GetCounterValue(1) >> 8, Is.GreaterThan(0), "precondition: counter high byte must be non-zero");

            int pulses = 0;
            pit.OnClockOut += (id, s) => { if (id == 1 && !s) pulses++; };
            pit.WritePort(0x41, 0x12);   // reload 18 LSB-only, NO control word
            ClockN(pit, 60);             // ~3 periods of 18 if the high byte was cleared
            Assert.That(pulses, Is.GreaterThan(0), "LSB-only mid-count reload must clear the high byte and reach terminal count");
        }

        /// <summary>
        /// A partial LSB+MSB count write (only the LSB byte) must NOT mutate the live running
        /// counter — the byte is staged until the MSB arrives. The old DoLatch path wrote the
        /// LSB straight into the running count, corrupting it mid-sequence. (Intel 8254 data sheet,
        /// page 5: the count is stored in the count register first, and "both bytes are transferred
        /// to the CE simultaneously".) Sibling of the LSB-only reload bug.
        /// </summary>
        [Test]
        public void LsbMsb_partial_write_does_not_mutate_the_running_counter()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.SetGate(0, true);
            pit.WritePort(Ctrl, Ctl0LsbMsb(2));   // counter 0, LSB+MSB, mode 2
            pit.WritePort(C0, 0x00);
            pit.WritePort(C0, 0xF0);              // count 0xF000
            ClockN(pit, 50);                      // run down a bit
            ushort before = pit.GetCounterValue(0);
            pit.WritePort(C0, 0x12);              // begin a NEW write — LSB only (staged)
            ushort after = pit.GetCounterValue(0);
            Assert.That(after, Is.EqualTo(before), "the staged LSB must not alter the live count");
        }

        /// <summary>
        /// The 8254 Read-Back command (counter-select field 11) with bit4=0 latches a STATUS
        /// byte the next read returns: bits5-4 = read/load field, bits3-1 = mode, bit0 = BCD.
        /// The AT BIOS issues this to confirm counter 0's mode. (Intel 8254 data sheet,
        /// page 8, Figures 10 and 11.)
        /// </summary>
        [Test]
        public void ReadBack_latches_counter0_status_byte()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.SetGate(0, true);
            pit.WritePort(Ctrl, Ctl0LsbMsb(3));   // counter 0, LSB+MSB, mode 3, binary
            pit.WritePort(C0, 0x00);
            pit.WritePort(C0, 0x10);              // count 0x1000
            ClockN(pit, 5);

            pit.WritePort(Ctrl, 0xE2);            // read-back: latch STATUS of counter 0 (bit4=0, bit1=1)
            byte status = pit.ReadPort(C0);

            Assert.That(status & 0x30, Is.EqualTo(0x30), "status RW field must read LSB+MSB");
            Assert.That(status & 0x0E, Is.EqualTo(0x06), "status mode field must read mode 3");
        }

        [Test]
        public void Mode0_raises_output_high_at_terminal_count()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            bool wentHigh = false;
            pit.OnClockOut += (id, s) => { if (id == 0 && s) wentHigh = true; };

            Program(pit, 0, 3);
            ClockN(pit, 6); // 1 load cycle + 3 counts to reach terminal count

            Assert.That(wentHigh, Is.True, "Mode 0 OUT goes high at terminal count");
        }

        [Test]
        public void Mode0_gate_low_halts_counting()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            bool wentHigh = false;
            pit.OnClockOut += (id, s) => { if (id == 0 && s) wentHigh = true; };

            Program(pit, 0, 3);
            pit.SetGate(0, false);
            ClockN(pit, 20);
            Assert.That(wentHigh, Is.False, "GATE low must hold the count");

            pit.SetGate(0, true);
            ClockN(pit, 4);
            Assert.That(wentHigh, Is.True, "counting resumes once GATE goes high");
        }

        [Test]
        public void Mode3_generates_a_square_wave()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            bool sawHigh = false;
            bool sawLow = false;
            pit.OnClockOut += (id, s) =>
            {
                if (id != 0) return;
                sawHigh |= s;
                sawLow |= !s;
            };

            Program(pit, 3, 4);
            ClockN(pit, 40);

            Assert.That(sawHigh, Is.True, "square wave has a high phase");
            Assert.That(sawLow, Is.True, "square wave has a low phase");
        }

        [Test]
        public void Mode2_pulses_output_low_then_reloads()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            bool sawLow = false;
            bool sawHighAgain = false;
            bool low = false;
            pit.OnClockOut += (id, s) =>
            {
                if (id != 0) return;
                if (!s) { sawLow = true; low = true; }
                else if (low) { sawHighAgain = true; }
            };

            Program(pit, 2, 4);
            ClockN(pit, 30);

            Assert.That(sawLow, Is.True, "rate generator pulses OUT low");
            Assert.That(sawHighAgain, Is.True, "OUT returns high and the counter reloads");
        }

        [Test]
        public void Latched_value_reads_back_the_count()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            Program(pit, 0, 0x1234);

            // Counter-latch command for counter 0 (RW = 00).
            pit.WritePort(Ctrl, 0x00);
            byte lsb = pit.ReadPort(C0);
            byte msb = pit.ReadPort(C0);

            Assert.That(lsb, Is.EqualTo(0x34));
            Assert.That(msb, Is.EqualTo(0x12));
        }

        [Test]
        public void Peek_reads_counter_without_advancing_the_read_flipflop()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            Program(pit, 0, 0xAB55);

            // Two peeks both return the low byte (no LSB→MSB toggle, no latch consume).
            Assert.That(pit.PeekPort(C0), Is.EqualTo(0x55));
            Assert.That(pit.PeekPort(C0), Is.EqualTo(0x55));
        }

        [Test]
        public void Count_of_zero_means_maximum()
        {
            I8253 pit = new I8253(0x40, 4, "8253");
            bool wentHigh = false;
            pit.OnClockOut += (id, s) => { if (id == 0 && s) wentHigh = true; };

            Program(pit, 0, 0); // 0 → 65536
            ClockN(pit, 100);   // far fewer than 65536 ticks

            Assert.That(wentHigh, Is.False, "count of 0 is the maximum period, not an immediate terminal count");
        }

        /// <summary>
        /// Reprogramming counter 0 from a SHORT mode-0 one-shot (the Award/AT BIOS uses tiny
        /// one-shots, e.g. count 8) into a mode-3 square wave must NOT emit a spurious / early
        /// OUT rising edge — the only mode-0 rising edge is the legitimate terminal-count one,
        /// and after the mode-3 reprogram the FIRST transition is the square wave's HIGH→LOW
        /// edge at the half-period, with the next RISING edge a full period later. A stray rising
        /// edge here would fire an early IRQ0 and collapse the BIOS DRAM-refresh measurement
        /// window (1372 &lt; DX &lt;= 2287). This locks the faithful behaviour.
        ///
        /// Reference: writing the control word reloads the mode's idle level WITHOUT pulsing OUT
        /// (Intel 8254 datasheet — OUT settles to the mode idle level on a mode write; it is not a
        /// clocked transition). The data sheet, page 10: in mode 0 OUT "goes high and remains high until a new
        /// count or a new Mode 0 Control Word is written", and in mode 3 "OUT will initially be high".
        /// OUT is already HIGH here (the mode-0 TC left it HIGH), so no edge is produced; OUT changes
        /// only on a real counter transition. The mode-3 square wave's first edge is the half-cycle
        /// fall (HIGH for the first half of the count, LOW for the second).
        /// </summary>
        [Test]
        public void Mode0_oneshot_then_mode3_reprogram_emits_no_spurious_rising_edge()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.SetGate(0, true);

            int risingEdges = 0;
            int fallingEdges = 0;
            int lastEdge = 0;            // +1 = last was rising, -1 = last was falling
            pit.OnClockOut += (id, s) =>
            {
                if (id != 0) return;
                if (s) { risingEdges++; lastEdge = 1; }
                else { fallingEdges++; lastEdge = -1; }
            };

            // --- Phase A: a short mode-0 one-shot, count 8 (like the BIOS calibration one-shot).
            Program(pit, 0, 8);          // mode 0, LSB+MSB, count 8
            ClockN(pit, 1 + 8);          // 1 load cycle + 8 counts → terminal count
            Assert.That(risingEdges, Is.EqualTo(1), "mode-0 one-shot produces exactly ONE rising edge at terminal count");
            Assert.That(fallingEdges, Is.EqualTo(0), "mode-0 OUT does not fall on its own (it is set low silently on load)");
            Assert.That(lastEdge, Is.EqualTo(1), "after the one-shot OUT is HIGH");

            int risingAfterOneShot = risingEdges;

            // --- Phase B: reprogram counter 0 to a mode-3 square wave, count 20.
            // Writing the control word + the first count byte must NOT emit ANY edge.
            pit.WritePort(Ctrl, Ctl0LsbMsb(3));   // mode 3 control word
            pit.WritePort(C0, 20);                // LSB (count is staged; no load yet)
            Assert.That(risingEdges, Is.EqualTo(risingAfterOneShot),
                "the mode-3 control word + partial count write must not pulse OUT (no spurious rising edge)");
            Assert.That(fallingEdges, Is.EqualTo(0), "no falling edge on the reprogram either");

            pit.WritePort(C0, 0);                 // MSB → full count 20 loaded

            // --- Phase C: clock through the first half of the square wave. The FIRST edge after the
            // reprogram must be the HIGH→LOW fall at ~the half-period — NOT an early rising edge.
            // High phase = (20+1)/2 = 10 cycles (+1 internal load), so fall lands near clock 11.
            ClockN(pit, 12);
            Assert.That(risingEdges, Is.EqualTo(risingAfterOneShot),
                "no early/spurious mode-3 rising edge in the first half-period");
            Assert.That(fallingEdges, Is.EqualTo(1), "mode-3's first transition is the half-cycle HIGH→LOW fall");
            Assert.That(lastEdge, Is.EqualTo(-1), "OUT is LOW after the first half-cycle");

            // --- Phase D: complete the low half — NOW the legitimate rising edge appears, one full
            // period after the high phase began (not early).
            ClockN(pit, 12);
            Assert.That(risingEdges, Is.EqualTo(risingAfterOneShot + 1),
                "the mode-3 rising edge arrives only after a full square-wave period, delimiting the next IRQ0");
        }

        /// <summary>
        /// A timer that sleeps over the pulses that only count gives the same OUT changes, on
        /// the same pulses, and the same counts as a timer clocked on every pulse.
        /// </summary>
        /// <remarks>
        /// Both chips get the same programming, the same GATE changes and the same count
        /// rewrites. The sleeping one is driven the way the scheduler drives it: each call
        /// stands for its answer of <see cref="I8253.ClocksUntilWork"/> plus one pulse. Every
        /// OUT change is logged with the pulse number; an OUT change inside a skipped pulse
        /// would be logged on the wrong pulse and fail the comparison. The counts are compared
        /// after every call.
        /// </remarks>
        /// <param name="mode0">
        /// Mode of counter 0 (count 100).
        /// </param>
        /// <param name="mode1">
        /// Mode of counter 1 (count 37, odd, for the uneven Mode 3 halves).
        /// </param>
        /// <param name="mode2">
        /// Mode of counter 2 (count 1000), whose GATE is lowered and raised again.
        /// </param>
        [TestCase(2, 3, 3)]
        [TestCase(3, 2, 1)]
        [TestCase(0, 4, 5)]
        [TestCase(5, 1, 0)]
        [TestCase(4, 0, 2)]
        public void Sleeping_timer_gives_the_out_changes_and_counts_of_a_timer_clocked_every_pulse(int mode0, int mode1, int mode2)
        {
            I8253 everyPulse = new I8253(0x40, 4, "8254", is8254: true);
            I8253 sleeper = new I8253(0x40, 4, "8254", is8254: true);
            long pulse = 0;
            System.Text.StringBuilder expected = new System.Text.StringBuilder();
            System.Text.StringBuilder actual = new System.Text.StringBuilder();
            everyPulse.OnClockOut += (id, s) => expected.Append(pulse).Append(':').Append(id).Append(s ? '+' : '-').Append(' ');
            long sleeperEnd = 0;
            sleeper.OnClockOut += (id, s) => actual.Append(sleeperEnd).Append(':').Append(id).Append(s ? '+' : '-').Append(' ');

            int[] modes = { mode0, mode1, mode2 };
            ushort[] counts = { 100, 37, 1000 };
            for (int i = 0; i < 3; i++)
            {
                byte control = (byte)((i << 6) | 0x30 | (modes[i] << 1));
                everyPulse.WritePort(Ctrl, control);
                sleeper.WritePort(Ctrl, control);
                everyPulse.WritePort((uint)(C0 + i), (byte)counts[i]);
                sleeper.WritePort((uint)(C0 + i), (byte)counts[i]);
                everyPulse.WritePort((uint)(C0 + i), (byte)(counts[i] >> 8));
                sleeper.WritePort((uint)(C0 + i), (byte)(counts[i] >> 8));
            }

            const long Total = 120_000;
            const long GateEvery = 7_919;   // a prime, so the GATE changes land on every phase
            long nextGate = GateEvery;
            int calls = 0;
            SchedulerTick one = new SchedulerTick(0, 0);
            while (pulse < Total)
            {
                if (pulse == nextGate)
                {
                    // GATE of counter 2 low then high (a trigger for modes 1 and 5), and a
                    // new count for counter 0 (a fresh start for the one-shot modes 0 and 4).
                    everyPulse.SetGate(2, false);
                    sleeper.SetGate(2, false);
                    everyPulse.SetGate(2, true);
                    sleeper.SetGate(2, true);
                    everyPulse.WritePort(C0, 100);
                    sleeper.WritePort(C0, 100);
                    everyPulse.WritePort(C0, 0);
                    sleeper.WritePort(C0, 0);
                    nextGate += GateEvery;
                }

                long skip = sleeper.ClocksUntilWork();
                long batch = skip >= nextGate - pulse ? nextGate - pulse : skip + 1;
                if (batch > Total - pulse) batch = Total - pulse;

                for (long i = 0; i < batch; i++)
                {
                    pulse++;
                    everyPulse.Clock(in one);
                }
                sleeperEnd = pulse;
                sleeper.Clock(new SchedulerTick(0, 0, batch));
                calls++;

                for (int c = 0; c < 3; c++)
                {
                    Assert.That(sleeper.GetCounterValue(c), Is.EqualTo(everyPulse.GetCounterValue(c)),
                        "counter " + c + " after pulse " + pulse);
                }
            }

            Assert.That(actual.ToString(), Is.EqualTo(expected.ToString()), "the OUT changes and the pulses they happen on");
            Assert.That(expected.Length, Is.GreaterThan(0), "the run changed OUT at least once");
            Assert.That(calls, Is.LessThan(Total / 4), "the timer slept between OUT changes");
        }

        /// <summary>
        /// Everything that reads a count or changes a counter wakes the timer first, so a
        /// sleeping timer is brought up to the present before it answers.
        /// </summary>
        [Test]
        public void Reads_writes_gate_changes_and_count_reads_wake_the_timer()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            int wakes = 0;
            pit.AttachWake(() => wakes++, 1_193_182.0);

            pit.ReadPort(C0);
            Assert.That(wakes, Is.EqualTo(1), "a port read");
            pit.PeekPort(C0);
            Assert.That(wakes, Is.EqualTo(2), "a debug peek");
            pit.WritePort(Ctrl, 0x34);
            Assert.That(wakes, Is.EqualTo(3), "a port write");
            pit.SetGate(2, true);
            Assert.That(wakes, Is.EqualTo(4), "a GATE change");
            pit.GetCounterValue(0);
            Assert.That(wakes, Is.EqualTo(5), "a count read by a debugger");
        }

        /// <summary>
        /// A timer with no count loaded has nothing to do until it is written.
        /// </summary>
        [Test]
        public void Timer_with_no_count_loaded_sleeps_until_woken()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.WritePort(Ctrl, 0x34);          // counter 0, mode 2, awaiting its count
            pit.WritePort(Ctrl, 0x74);          // counter 1, mode 2
            pit.WritePort(Ctrl, 0xB6);          // counter 2, mode 3
            pit.Clock(new SchedulerTick(0, 0)); // mode 2 sets OUT high while it waits
            Assert.That(pit.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }
    }
}
