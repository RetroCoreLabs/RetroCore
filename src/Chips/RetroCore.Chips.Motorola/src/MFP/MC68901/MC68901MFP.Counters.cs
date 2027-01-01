//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    // The four timers: each a prescaler and an 8-bit main counter that counts down (MC68901 data sheet, Motorola,
    // January 1984, section 5, pages 5-1 to 5-6). Timers A and B also count events on their inputs and measure the
    // width of a pulse; what their inputs do is in MC68901MFP.PortLines.cs.
    public partial class MC68901MFP
    {
        private readonly Countdown[] _timers = new Countdown[4];

        // The places of the timers in _timers; the same numbers as MfpTimerName.
        private const int TimerA = (int)MfpTimerName.A;
        private const int TimerB = (int)MfpTimerName.B;
        private const int TimerC = (int)MfpTimerName.C;
        private const int TimerD = (int)MfpTimerName.D;

        // Figure 5-3, pages 5-5 and 5-6: the mode bits. 0 is stopped, 1 to 7 the delay mode, 8 the event count mode,
        // 9 to 15 the pulse width mode; timers C and D have the first eight only.
        private const byte StoppedMode = 0x00;
        private const byte EventCountMode = 0x08;
        private const byte ModeBitsOfAAndB = 0x0F;
        private const byte ModeBitsOfCAndD = 0x07;

        // Figure 5-3(a) and (b), page 5-5: bit 4 of TACR and TBCR, "Reset TAO" and "Reset TBO".
        private const byte ForceOutputLow = 0x10;

        // Figure 5-3, page 5-6: the prescaler divides by 4, 10, 16, 50, 64, 100 or 200; the three low mode bits
        // choose. The first entry is for "timer stopped" and for the event count mode, which have no prescaler.
        private static ReadOnlySpan<byte> Divisors => new byte[] { 0, 4, 10, 16, 50, 64, 100, 200 };

        // Table 3-1, page 3-1: the interrupt channel of each timer.
        private static ReadOnlySpan<byte> ChannelOfTimer => new byte[] { TimerAChannel, TimerBChannel, TimerCChannel, TimerDChannel };

        /// <summary>
        /// Tells each change of a timer's output pin: the toggle at a time-out, and the forcing low by the reset
        /// bit of TACR or TBCR and by the RESET pin.
        /// </summary>
        public event MfpTimerOutputHandler? OnTimerOutput;

        /// <summary>
        /// Tells each time-out of a timer that made its interrupt channel pending.
        /// </summary>
        public event MfpTimerInterruptHandler? OnTimerInterrupt;

        /// <summary>
        /// True when the board gives the timers their clock (XTAL1) itself, by calling <see cref="Tick"/>. The
        /// clock of the scheduler then counts nothing.
        /// </summary>
        /// <remarks>
        /// Section 5, page 5-1: the timers have "a common independent clock input (XTAL1 or XTAL2) and are not
        /// required to be operated from the system clock".
        /// </remarks>
        public bool SeparateTimerClock { get; set; }

        /// <summary>
        /// One cycle of the timer clock.
        /// </summary>
        /// <remarks>
        /// Section 5.1.1, page 5-1: the prescaler counts the clocks, and gives a count pulse to the main counter
        /// when as many have passed as it divides by. Timers that time out on the same clock do so in the order A,
        /// B, C, D; the data sheet gives no order.
        /// </remarks>
        public override void Tick()
        {
            for (int timer = TimerA; timer <= TimerD; timer++)
            {
                ref Countdown t = ref _timers[timer];
                if (!t.CountsClocks) continue;
                if (++t.Prescaler < t.Divisor) continue;
                t.Prescaler = 0;
                CountPulse(timer);
            }
        }

        // The clocks up to and with the next one on which a timer times out; long.MaxValue when no timer counts
        // clocks. The chip may sleep through all of them but the last.
        private long ClocksToNextTimeOut()
        {
            long next = long.MaxValue;
            for (int timer = TimerA; timer <= TimerD; timer++)
            {
                ref Countdown t = ref _timers[timer];
                if (!t.CountsClocks) continue;

                // A counter at 0 has 256 count pulses to go (section 5.1.1, page 5-2).
                int pulses = t.Counter == 0 ? 256 : t.Counter;
                long clocks = (long)pulses * t.Divisor - t.Prescaler;
                if (clocks < next) next = clocks;
            }

            return next;
        }

        // Lets clocks pass on which no timer times out: fewer than ClocksToNextTimeOut gives. The prescalers and
        // the main counters only count, so the whole number is taken at once.
        private void PassQuietClocks(long clocks)
        {
            for (int timer = TimerA; timer <= TimerD; timer++)
            {
                ref Countdown t = ref _timers[timer];
                if (!t.CountsClocks) continue;
                long total = t.Prescaler + clocks;
                t.Counter = (byte)(t.Counter - total / t.Divisor);
                t.Prescaler = (int)(total % t.Divisor);
            }
        }

        // A count pulse to the main counter, from the prescaler or from an active transition of the timer's input.
        //
        // Section 5.1.1, page 5-1: "A count pulse causes the main counter to decrement by one. When the timer has
        // decremented down to 01 (hexadecimal), the next count pulse will cause the main counter to be reloaded
        // from the timer data register and a time out pulse will be produced." Page 5-2: loaded with 00 it times
        // out "every 256 count pulses", which the 8-bit counter gives by going from 00 to FF.
        private void CountPulse(int timer)
        {
            ref Countdown t = ref _timers[timer];
            if (t.Counter != 1)
            {
                t.Counter--;
                return;
            }

            t.Counter = t.Data;

            // Section 5.1.1, page 5-1: "The time out pulse also causes the timer output pin to toggle", and it "is
            // coupled to the timer's interrupt channel and, if the channel is enabled, an interrupt will occur".
            t.Output = !t.Output;
            OnTimerOutput?.Invoke((MfpTimerName)timer, t.Output);

            int channel = ChannelOfTimer[timer];
            if (IsEnabledChannel(channel))
            {
                Receive(channel);
                OnTimerInterrupt?.Invoke((MfpTimerName)timer);
            }

            // The board wired this output to the transmitter clock pin: its rising edge is one cycle of TC.
            if (timer == _transmitClockTimer && t.Output) TransmitClockCycle();
        }

        // A write to TACR or TBCR (Figure 5-3(a) and (b), page 5-5).
        //
        // The reset bit: the output "may be forced low at any time by writing a one to the reset location", it is
        // "held low only during the write operation", and the bit reads as zero. The counter is not loaded by it
        // (decision of Ronny; section 5.2.1, page 5-5, names the only two ways the counter is loaded). The listeners
        // are told "low" at every such write, also when the output was low already.
        private void WriteControlOfAOrB(int timer, byte value)
        {
            if ((value & ForceOutputLow) != 0)
            {
                _timers[timer].Output = false;
                OnTimerOutput?.Invoke((MfpTimerName)timer, false);
            }

            SetMode(timer, (byte)(value & ModeBitsOfAAndB));
            LookAtInputs();
        }

        // A write to TCDCR (Figure 5-3(c), page 5-6): timer C in bits 6 to 4, timer D in bits 2 to 0. Bits 7 and 3:
        // "Unused bits read as zero".
        private void WriteControlOfCAndD(byte value)
        {
            SetMode(TimerC, (byte)((value >> 4) & ModeBitsOfCAndD));
            SetMode(TimerD, (byte)(value & ModeBitsOfCAndD));
        }

        // Gives a timer its mode.
        //
        // Figure 5-3, page 5-6: "counting is inhibited when the timer is stopped. The contents of the timer's main
        // counter is not affected, although any residual count in the prescaler is lost."
        //
        // A write of the mode the timer already has changes nothing (the reset bit of TACR and TBCR is written
        // with "the remaining bits ... with their previous value to avoid altering the operating mode", page 5-5;
        // and the two timers of TCDCR are always written together).
        //
        // Section 5.1.1, page 5-1: "If the prescaler value is changed while the timer is enabled, the first time
        // out pulse will occur at an indeterminate time no less than one nor more than 200 timer clock cycles."
        // Chosen: the prescaler starts again at zero when what it divides by changes, and keeps its count when
        // only the mode changes around the same divisor (delay to pulse width or back).
        private void SetMode(int timer, byte mode)
        {
            ref Countdown t = ref _timers[timer];
            if (t.Mode == mode) return;

            byte divisor = Divisors[mode & ModeBitsOfCAndD];
            if (divisor != t.Divisor) t.Prescaler = 0;
            t.Mode = mode;
            t.Divisor = divisor;

            // For timers A and B LookAtInputs sets this again: their inputs have a say.
            t.CountsClocks = divisor != 0;
        }

        // A write to a timer data register.
        //
        // Section 5.2.1, page 5-5: "If the timer is stopped, data is loaded simultaneously into both the timer data
        // register and the main counter. If the timer data register is written while the timer is enabled, the
        // value is not loaded into the timer until the timer counts through 01 (hexadecimal)."
        //
        // The pulse width mode between two pulses, section 5.1.2, page 5-3: "the main counter must be reinitialized
        // by writing to the timer data register to allow consecutive pulses to be measured", and only "if the timer
        // is written after the auxiliary input signal is active" does it go on from its old count. So a timer in
        // that mode whose input is not active takes the value into its counter at once.
        private void WriteTimerData(int timer, byte value)
        {
            ref Countdown t = ref _timers[timer];
            t.Data = value;
            bool waitsForPulse = t.Mode > EventCountMode && !t.CountsClocks;
            if (t.Mode == StoppedMode || waitsForPulse) t.Counter = value;
        }

        // The timers' part of a reset (section 2.2.3, page 2-8): "All timers are stopped", "the timer outputs are
        // driven low", and the timer data registers are among the registers that are not cleared. The main counters
        // are kept as well: nothing says a reset loads them, and a stopped timer keeps its counter (Figure 5-3,
        // page 5-6). Returns one bit for each timer whose output was high.
        private int StopTimersForReset()
        {
            int fell = 0;
            for (int timer = TimerA; timer <= TimerD; timer++)
            {
                ref Countdown t = ref _timers[timer];
                if (t.Output) fell |= 1 << timer;
                t.Output = false;
                t.Mode = StoppedMode;
                t.Divisor = 0;
                t.Prescaler = 0;
                t.CountsClocks = false;
            }

            return fell;
        }

        // One timer.
        private struct Countdown
        {
            // The timer data register: what the main counter is loaded with when it counts through 01.
            public byte Data;

            // The main counter.
            public byte Counter;

            // The mode bits of the control register.
            public byte Mode;

            // What the prescaler divides by; 0 when the mode has no prescaler.
            public byte Divisor;

            // The clocks the prescaler has counted towards the next count pulse: 0 to Divisor - 1.
            public int Prescaler;

            // True while the clock counts: the delay mode, and the pulse width mode while the input is active.
            public bool CountsClocks;

            // The level of the output pin.
            public bool Output;

            // Timers A and B: true while the mode uses the timer's input, and what the input's signal last was
            // (see LookAtTimerInput).
            public bool InputUsed;
            public bool InputSignal;
        }
    }
}
