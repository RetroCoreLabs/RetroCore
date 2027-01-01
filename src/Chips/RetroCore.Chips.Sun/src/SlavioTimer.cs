//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/timer/slavio_timer.c
//   (c) 2003-2005 Fabrice Bellard, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-4m SLAVIO counter/timers.

        Source: NCR89C105 (Slave I/O) data sheet, "Counter-Timers" section -
        Table 6-25 (address map) and Figures 6-14 to 6-18 (register fields).

        Two channels:

            System Counter     0x71D10000   22-bit counter, level-10 interrupt
            Processor Counter  0x71D00000   22-bit counter with a level-14 interrupt,
                                            OR a 54-bit user timer with no interrupt

        Register windows:

            Processor  +0x00  limit                (user timer: count MSW)
                       +0x04  counter, read only   (user timer: count LSW, read/write)
                       +0x08  limit, non-resetting port (write only)
                       +0x0C  user timer start/stop (Run, bit 0)
            System     +0x00  limit
                       +0x04  counter (read only)
                       +0x08  limit, non-resetting port (write only)
                       +0x0C  reserved
                       +0x10  timer configuration (T0, bit 0 = processor counter is a user timer)

        The SPARCstation 10 and 20 have four processor counters, and the timer configuration
        register one bit for each: the power-on test of their boot PROM (OBP 2.25, offset 0x10320)
        writes all ones and expects 0xF, then sets bit n to test the user timer of processor n.

        Counter and limit format: bit 31 = L (limit reached), bits 30:9 = Count[21:0],
        bits 8:0 read as 0. Every 500 ns the count increments by one in bit
        position 9, that is by 0x200.

        The rules the data sheet gives, modelled below except where noted:
          - when a counter reaches its limit it is reset to 0x200, L is set in both the
            counter and the limit register, and the interrupt is raised;
          - reading the limit register clears the interrupt and L; reading the counter
            register does not change L;
          - writing the limit register resets the counter to 0x200;
          - the non-resetting port loads the limit and leaves the count alone. A count
            already above the new limit runs on to its maximum, resets, and then counts
            up to the new limit before it interrupts;
          - a limit of 0 makes the counter free-run, and it interrupts when it overflows,
            about every two seconds (2^22 x 500 ns). NOT modelled as written: the counter
            free-runs, but its overflow sets no L and raises no interrupt. See below;
          - every count and limit bit, Run and T0 are 0 after reset.

        Points the data sheet does NOT settle, and what this model does:
          - Figure 6-15 shows bit 31 of the limit register as "reserved, read as 0", but
            the text says L is set in the limit register too. The text is followed: a
            limit read returns L.
          - The value a counter takes after it overflows. A counter-mode channel resets
            to 0x200, the same "reset" the limit match uses. The 54-bit user timer rolls
            over to 0, as a binary counter does.
          - Switching T0 is not described beyond what each mode does. The count, L and
            the interrupt line are left as they are.

        Where the model goes against the data sheet:
          - The free-run overflow interrupt. The SPARCstation LX boot PROM's extended self-test
            cannot pass on a chip that raises it. It never writes the system counter before
            "PROC0 Counter/Timer Test", which clears the system interrupt mask bits (0xF05DFF80,
            the level-10 counter among them) and then waits at least 2.1 s for the processor
            counter's level-14 interrupt; a level-10 interrupt in that time takes the error path
            of its handler (PROM 0x70001930: the trap type is neither %g5 = 0x1E nor %g6 = 0).
            "Soft Interrupts OFF Test" also reads the system pending register and expects 0,
            seconds after the reset. So a counter whose limit is 0 counts, wraps to 0x200, and
            does not set L. Decided 2026-11-01; the measurements are in the Sun-4m TODO.md.
    */

    /// <summary>
    /// Sun-4m SLAVIO counter/timers: the system counter (level 10) and the processor
    /// counter (level 14, or a 54-bit user timer).
    /// </summary>
    /// <remarks>
    /// The chip counts emulated time. The machine schedules it through
    /// <see cref="ISchedulableDevice"/>, and every call works out how many whole 500 ns
    /// periods have passed since the last one from the scheduler's emulated nanosecond
    /// clock, then moves each counter on by that many steps. A period never gets lost or
    /// counted twice, whatever the scheduling interval.
    /// <para><b>Sleeping between limit matches</b></para>
    /// Between two limit matches the counts follow from the time alone, so the chip has work
    /// only on the call that sees a match: that is when an interrupt line goes up. It tells
    /// the scheduler (<see cref="IWakeableDevice"/>) how many of its clocks it can skip before
    /// the next match, and a register access or a reset wakes it first, so a read sees the
    /// count at the time of the read.
    /// </remarks>
    public sealed class SlavioTimer : IWakeableDevice
    {
        /// <summary>
        /// The rate the counters step at: once every 500 ns (the data sheet's count rule above).
        /// </summary>
        /// <remarks>
        /// The machine schedules the chip at this rate, so a limit match is seen in the step it
        /// happens in.
        /// </remarks>
        public const long CountRateHz = 2_000_000;

        /// <summary>
        /// System counter. Always counts; it has no start/stop control.
        /// </summary>
        public Channel System;

        /// <summary>
        /// Processor counter. Counts all the time in counter mode; in user timer mode
        /// it counts only while <see cref="Channel.Running"/> is set.
        /// </summary>
        public Channel Cpu0;

        /// <summary>
        /// Timer configuration bit T0: the processor counter is a 54-bit user timer
        /// instead of a 22-bit counter with an interrupt.
        /// </summary>
        public bool UserTimerMode;

        /// <summary>
        /// Register reads made so far, either channel, peeks not counted. Each one is an SBus
        /// slave read of the 89C105, so a machine that charges the SBus time of a counter read
        /// (NCR89C105 Figure 6-37) counts them here. Never reset.
        /// </summary>
        public long RegisterReads;

        // The scheduler's call that brings the counters up to the present before a register
        // access or a reset, while the chip sleeps, and the rate it clocks the chip at. Null
        // and 0 when the chip is driven by hand.
        private DeviceWake? _wake;
        private double _clockHz;

        // Line states last reported through the events, so an event fires only on a change.
        private bool _systemIrq;
        private bool _cpuIrq;

        // Nanoseconds not yet worth a whole 500 ns period.
        private long _nanosecondRemainder;

        // Emulated time the counters have been stepped up to. Not valid until the first call
        // after a reset, so a scheduler whose clock was not reset with us cannot hand the
        // counters a burst of time that passed before the reset. A read with a sample time
        // (see ReadSampleTime) can move it past the scheduler's clock.
        private long _lastNanoseconds;
        private bool _haveBaseline;

        // The counters of processors 1 and up, on a board that has them.
        private SlavioTimer[] _otherProcessors = Array.Empty<SlavioTimer>();

        // Emulated time of the previous Clock call. A Clock time earlier than this means the
        // scheduler's clock went back (it was reset); a Clock time between this and
        // _lastNanoseconds is time a read has already counted.
        private long _lastClockNanoseconds;

        /// <summary>
        /// L, the limit-reached bit, at bit 31 of the counter and limit registers.
        /// </summary>
        public const uint TimerReached = 0x80000000u;

        /// <summary>
        /// Count[21:0] in bits 30:9 of a counter-mode register.
        /// </summary>
        private const uint CountMask32 = 0x7FFFFE00u;

        /// <summary>
        /// Count bits of the user timer LSW (bits 31:9; the low 9 bits read as 0).
        /// </summary>
        private const uint UserCountLowMask = 0xFFFFFE00u;

        /// <summary>
        /// Count bits of the user timer MSW (bits 30:0; bit 31 is L).
        /// </summary>
        private const uint UserCountHighMask = 0x7FFFFFFFu;

        /// <summary>
        /// One count step: one in bit position 9.
        /// </summary>
        private const uint CountStep = 0x200u;

        /// <summary>
        /// The value one step past the largest 22-bit count, where a counter starts over.
        /// </summary>
        private const uint CountTop = 0x80000000u;

        /// <summary>
        /// The number of steps in one turn of the 54-bit user timer, from 0 back to 0.
        /// </summary>
        private const ulong UserTimerSteps = 1UL << 54;

        /// <summary>
        /// The count a counter is reset to: 500 ns, one step.
        /// </summary>
        private const uint CountReset = 0x200u;

        /// <summary>
        /// The time one count step stands for.
        /// </summary>
        private const int PeriodNanoseconds = 500;

        // Register word indexes (byte offset shifted right 2).
        private const int RegLimit = 0;
        private const int RegCounter = 1;
        private const int RegLimitNoReset = 2;
        private const int RegStartStop = 3;
        private const int RegConfiguration = 4;

        /// <summary>
        /// Named delegate for a timer interrupt line changing state.
        /// </summary>
        /// <param name="asserted">
        /// <c>true</c> when the line goes up, <c>false</c> when it drops.
        /// </param>
        public delegate void TimerIrqHandler(bool asserted);

        /// <summary>
        /// Named delegate that gives the emulated time, in the scheduler's nanoseconds, at which
        /// the register read now being made takes its sample of the count.
        /// </summary>
        /// <returns>
        /// The sample time on the same clock as <see cref="SchedulerTick.EmulatedNanoseconds"/>.
        /// </returns>
        public delegate long ReadSampleTimeProvider();

        /// <summary>
        /// Raised when the processor counter's level-14 line changes. The machine routes
        /// it to the per-CPU timer input of the interrupt controller.
        /// </summary>
        public event TimerIrqHandler? OnCpuTimerIrq;

        /// <summary>
        /// Raised when the system counter's level-10 line changes. The machine routes it
        /// to master interrupt source 19 (the T bit) of the interrupt controller.
        /// </summary>
        public event TimerIrqHandler? OnSystemTimerIrq;

        /// <summary>
        /// Construct the counter/timers in their reset state.
        /// </summary>
        public SlavioTimer()
        {
            Reset();
        }

        /// <summary>
        /// Human-readable name for trace and debugger views.
        /// </summary>
        public string Name { get; set; } = "SlavioTimer";

        /// <summary>
        /// When set, every register read (peeks excepted) first steps the counters up to the
        /// time this returns, so the read sees the count at the moment the chip drives its data
        /// rather than at the start of the instruction.
        /// </summary>
        /// <remarks>
        /// The scheduler clocks the chip between instructions, and an instruction's bus time is
        /// added after it ends. A read that the bus holds for many clocks samples the count late
        /// in that time (NCR89C105 Figure 6-37 puts the data at the end of the cycle). Time
        /// counted here is not counted again by the next <see cref="Clock"/> call. Null leaves
        /// a read at the time of the last scheduler call.
        /// </remarks>
        public ReadSampleTimeProvider? ReadSampleTime { get; set; }

        /// <summary>
        /// Hardware reset: every count and limit bit, Run and T0 cleared, both
        /// interrupt lines dropped.
        /// </summary>
        public void Reset()
        {
            _wake?.Invoke();
            System = default;
            Cpu0 = default;
            // The system counter has no Run bit; this field only says that it counts.
            System.Running = true;
            UserTimerMode = false;
            _nanosecondRemainder = 0;
            _haveBaseline = false;
            _lastClockNanoseconds = 0;
            UpdateLines();
        }

        /// <summary>
        /// Advance both counters by the emulated time since the previous call.
        /// </summary>
        /// <param name="tick">
        /// Timing information from the scheduler; only its emulated nanosecond clock is used.
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (!_haveBaseline || now < _lastClockNanoseconds)
            {
                _lastNanoseconds = now;
                _lastClockNanoseconds = now;
                _haveBaseline = true;
                return;
            }

            _lastClockNanoseconds = now;
            CatchUp(now);
        }

        /// <summary>
        /// Gives this chip's timer configuration register the bits of the other processors' counters.
        /// </summary>
        /// <param name="others">
        /// The counters of processors 1 and up; bit n of the register is the mode of processor n's.
        /// </param>
        public void AttachOtherProcessors(SlavioTimer[] others)
        {
            _otherProcessors = others;
        }

        /// <summary>
        /// Advance both counters by <paramref name="nanoseconds"/> of emulated time.
        /// </summary>
        /// <remarks>
        /// Time shorter than one 500 ns period is kept and added to the next call, so a
        /// run of short calls counts the same as one long one.
        /// </remarks>
        /// <param name="nanoseconds">
        /// Emulated time that has passed.
        /// </param>
        public void Tick(int nanoseconds)
        {
            Advance(nanoseconds);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Answers how many clocks can pass before the call that sees the next limit match.
        /// </summary>
        /// <remarks>
        /// Only a counter-mode channel with a limit and L still clear raises a line at its
        /// next match. The answer is kept short of the match: it allows twice the clock's
        /// period of scheduler time per clock, more than any clock can take, so the call
        /// that sees the match is never skipped. The chip is asked again after each call.
        /// </remarks>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no
        /// channel can raise a line.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!_haveBaseline || _clockHz <= 0)
            {
                return 0;
            }

            long periods = long.MaxValue;
            if (System.Reached == 0 && System.Limit != 0)
            {
                periods = PeriodsToLimit(in System);
            }
            if (!UserTimerMode && Cpu0.Reached == 0 && Cpu0.Limit != 0)
            {
                periods = Math.Min(periods, PeriodsToLimit(in Cpu0));
            }
            if (periods == long.MaxValue)
            {
                return IWakeableDevice.NoWorkUntilWoken;
            }

            // Time from the last call to the match: the counters may already be ahead of the
            // last call through a sampled read, and part of the next period has passed.
            double nanoseconds = (double)(_lastNanoseconds - _lastClockNanoseconds)
                + (double)periods * PeriodNanoseconds - _nanosecondRemainder;
            double clocks = Math.Floor(nanoseconds * _clockHz / 2e9) - 1;
            return clocks <= 0 ? 0 : (long)clocks;
        }

        /// <summary>
        /// Read a register of one channel.
        /// </summary>
        /// <param name="channel">
        /// 0 for the system counter, 1 for the processor counter.
        /// </param>
        /// <param name="offset">
        /// Byte offset within the channel's window.
        /// </param>
        /// <param name="peek">
        /// True for a debugger read: the value is the same, but reading the limit register does
        /// not clear the interrupt and L.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public uint ReadChannelRegister(int channel, uint offset, bool peek = false)
        {
            if (!peek)
            {
                _wake?.Invoke();
                if (ReadSampleTime != null && _haveBaseline)
                {
                    CatchUp(ReadSampleTime());
                }
                RegisterReads++;
            }
            int index = (int)(offset >> 2);
            bool user = channel == 1 && UserTimerMode;
            ref Channel ch = ref channel == 0 ? ref System : ref Cpu0;

            switch (index)
            {
                case RegLimit:
                    if (user)
                    {
                        // User timer MSW: L and count bits 53:23. No interrupt to clear.
                        return ch.Reached | (ch.CountHigh & UserCountHighMask);
                    }
                    {
                        // Reading the limit register clears the interrupt and L.
                        uint value = ch.Reached | (ch.Limit & CountMask32);
                        if (!peek)
                        {
                            ch.Reached = 0;
                            UpdateLines();
                        }
                        return value;
                    }
                case RegCounter:
                    if (user)
                    {
                        // User timer LSW: count bits 22:0 in bits 31:9.
                        return ch.Count & UserCountLowMask;
                    }
                    // Reading the counter does not change L.
                    return ch.Reached | (ch.Count & CountMask32);
                case RegStartStop:
                    return channel == 1 && ch.Running ? 1u : 0u;
                case RegConfiguration:
                    return channel == 0 ? ReadConfiguration() : 0u;
                default:
                    // Write-only ports and reserved addresses.
                    return 0;
            }
        }

        /// <summary>
        /// Write a register of one channel.
        /// </summary>
        /// <param name="channel">
        /// 0 for the system counter, 1 for the processor counter.
        /// </param>
        /// <param name="offset">
        /// Byte offset within the channel's window.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        public void WriteChannelRegister(int channel, uint offset, uint value)
        {
            _wake?.Invoke();
            int index = (int)(offset >> 2);
            bool user = channel == 1 && UserTimerMode;
            ref Channel ch = ref channel == 0 ? ref System : ref Cpu0;

            switch (index)
            {
                case RegLimit:
                    if (user)
                    {
                        // User timer MSW. Any write to the counter clears L.
                        ch.CountHigh = value & UserCountHighMask;
                        ch.Reached = 0;
                        break;
                    }
                    // Writing the limit register resets the counter to 0x200. The data
                    // sheet clears the interrupt only on a limit READ, so L stays.
                    ch.Limit = value & CountMask32;
                    ch.Count = CountReset;
                    break;
                case RegCounter:
                    if (user)
                    {
                        // User timer LSW. Any write to the counter clears L.
                        ch.Count = value & UserCountLowMask;
                        ch.Reached = 0;
                    }
                    // In counter mode the counter register is read only.
                    break;
                case RegLimitNoReset:
                    if (!user)
                    {
                        ch.Limit = value & CountMask32;
                    }
                    break;
                case RegStartStop:
                    if (channel == 1)
                    {
                        ch.Running = (value & 1u) != 0;
                    }
                    break;
                case RegConfiguration:
                    if (channel == 0)
                    {
                        WriteConfiguration(value);
                    }
                    break;
                default:
                    break;
            }
            UpdateLines();
        }

        /// <summary>
        /// Step the counters up to the emulated time <paramref name="nanoseconds"/>, when that
        /// is later than the time they have reached.
        /// </summary>
        private void CatchUp(long nanoseconds)
        {
            if (nanoseconds <= _lastNanoseconds) return;
            long elapsed = nanoseconds - _lastNanoseconds;
            _lastNanoseconds = nanoseconds;
            Advance(elapsed);
        }

        /// <summary>
        /// Turn elapsed emulated time into whole 500 ns periods and move the counters on
        /// by that many steps.
        /// </summary>
        private void Advance(long nanoseconds)
        {
            if (nanoseconds <= 0) return;

            long total = _nanosecondRemainder + nanoseconds;
            long periods = total / PeriodNanoseconds;
            _nanosecondRemainder = total - periods * PeriodNanoseconds;

            if (periods > 0)
            {
                StepCounterBy(ref System, periods);
                if (UserTimerMode)
                {
                    if (Cpu0.Running) StepUserTimerBy(ref Cpu0, periods);
                }
                else
                {
                    StepCounterBy(ref Cpu0, periods);
                }
            }
            UpdateLines();
        }

        /// <summary>
        /// Counts the steps of a 22-bit counter up to and including the one that matches its
        /// limit.
        /// </summary>
        /// <remarks>
        /// Follows <see cref="StepCounter"/>: a count below the limit reaches it; one at or
        /// past it first runs to the top and starts over at 0x200. A limit of 0x200 is never
        /// matched from there, since the first step from 0x200 is 0x400.
        /// </remarks>
        /// <param name="ch">
        /// A channel whose limit is not 0.
        /// </param>
        /// <returns>
        /// One or more steps, or <see cref="long.MaxValue"/> when the limit is never matched.
        /// </returns>
        private static long PeriodsToLimit(in Channel ch)
        {
            uint count = ch.Count;
            long steps = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                if (count > CountMask32 || (count & (CountStep - 1)) != 0)
                {
                    // A count the user timer left that is not a counter value: one plain step.
                    uint next = count + CountStep;
                    steps++;
                    if (next == ch.Limit) return steps;
                    count = next > CountMask32 ? CountReset : next;
                    continue;
                }
                if (ch.Limit > count)
                {
                    return steps + (ch.Limit - count) / CountStep;
                }
                steps += (CountTop - count) / CountStep;
                count = CountReset;
            }
            return long.MaxValue;
        }

        /// <summary>
        /// Moves a 22-bit counter on by <paramref name="steps"/> 500 ns steps, as as many
        /// calls of <see cref="StepCounter"/> would.
        /// </summary>
        /// <remarks>
        /// Between two restarts (a limit match or the top) the count only goes up by one step
        /// each period, so each stretch is added in one go; L is set when a stretch ends on
        /// the limit, and stays set as it would through the single steps.
        /// </remarks>
        /// <param name="ch">
        /// The channel.
        /// </param>
        /// <param name="steps">
        /// The number of steps.
        /// </param>
        private static void StepCounterBy(ref Channel ch, long steps)
        {
            if (steps == 1)
            {
                // One step is the single-step rule itself.
                StepCounter(ref ch);
                return;
            }
            while (steps > 0)
            {
                uint count = ch.Count;
                if (count > CountMask32 || (count & (CountStep - 1)) != 0)
                {
                    StepCounter(ref ch);
                    steps--;
                    continue;
                }
                long toLimit = ch.Limit != 0 && ch.Limit > count ? (ch.Limit - count) / CountStep : long.MaxValue;
                long toTop = (CountTop - count) / CountStep;
                long stretch = Math.Min(toLimit, toTop);
                if (stretch > steps)
                {
                    ch.Count = count + (uint)(steps * CountStep);
                    return;
                }
                ch.Count = CountReset;
                if (stretch == toLimit)
                {
                    ch.Reached = TimerReached;
                }
                steps -= stretch;
            }
        }

        /// <summary>
        /// Moves the 54-bit user timer on by <paramref name="steps"/> 500 ns steps, as as many
        /// calls of <see cref="StepUserTimer"/> would.
        /// </summary>
        /// <remarks>
        /// The timer is a 54-bit count of steps: MSW bits 30:0 above LSW bits 31:9. Past its
        /// largest value it rolls over to 0, LSW bits 8:0 included, and sets L.
        /// </remarks>
        /// <param name="ch">
        /// The user timer channel.
        /// </param>
        /// <param name="steps">
        /// The number of steps.
        /// </param>
        private static void StepUserTimerBy(ref Channel ch, long steps)
        {
            if (steps == 1)
            {
                // One step is the single-step rule itself.
                StepUserTimer(ref ch);
                return;
            }
            ulong units = ((ulong)ch.CountHigh << 23) | (ch.Count >> 9);
            uint lowBits = ch.Count & (CountStep - 1);
            ulong toRollover = UserTimerSteps - units;
            if ((ulong)steps < toRollover)
            {
                units += (ulong)steps;
            }
            else
            {
                units = ((ulong)steps - toRollover) % UserTimerSteps;
                lowBits = 0;
                ch.Reached = TimerReached;
            }
            ch.CountHigh = (uint)(units >> 23);
            ch.Count = (uint)(units << 9) | lowBits;
        }

        /// <summary>
        /// One 500 ns step of a 22-bit counter.
        /// </summary>
        private static void StepCounter(ref Channel ch)
        {
            // Count is at most 0x7FFFFE00, so one step lands at 0x80000000 at most.
            uint next = ch.Count + CountStep;

            if (ch.Limit != 0 && next == ch.Limit)
            {
                ch.Count = CountReset;
                ch.Reached = TimerReached;
                return;
            }

            if (next > CountMask32)
            {
                // Overflow. The count starts over at 0x200. A free-running channel (limit 0)
                // sets no L here, against the data sheet's sentence; see "Where the model goes
                // against the data sheet" above. A channel with a limit it has already passed
                // counts up to it from here.
                ch.Count = CountReset;
                return;
            }

            ch.Count = next;
        }

        /// <summary>
        /// One 500 ns step of the 54-bit user timer.
        /// </summary>
        private static void StepUserTimer(ref Channel ch)
        {
            uint low = ch.Count + CountStep;
            uint high = ch.CountHigh;
            if (low < ch.Count)
            {
                // Carry out of bit 31 of the LSW into the MSW.
                high++;
            }

            if (high > UserCountHighMask)
            {
                // Past the 54-bit maximum: roll over and set L. No interrupt in this mode.
                high = 0;
                low = 0;
                ch.Reached = TimerReached;
            }

            ch.Count = low;
            ch.CountHigh = high;
        }

        private uint ReadConfiguration()
        {
            uint value = UserTimerMode ? 1u : 0u;
            for (int i = 0; i < _otherProcessors.Length; i++)
            {
                if (_otherProcessors[i].UserTimerMode)
                {
                    value |= 2u << i;
                }
            }
            return value;
        }

        private void WriteConfiguration(uint value)
        {
            UserTimerMode = (value & 1u) != 0;
            for (int i = 0; i < _otherProcessors.Length; i++)
            {
                _otherProcessors[i]._wake?.Invoke();
                _otherProcessors[i].UserTimerMode = (value & (2u << i)) != 0;
            }
        }

        /// <summary>
        /// Report any change of the two interrupt lines. A counter-mode channel holds
        /// its line up exactly while L is set; the user timer has no interrupt.
        /// </summary>
        private void UpdateLines()
        {
            bool systemIrq = System.Reached != 0;
            if (systemIrq != _systemIrq)
            {
                _systemIrq = systemIrq;
                OnSystemTimerIrq?.Invoke(systemIrq);
            }

            bool cpuIrq = !UserTimerMode && Cpu0.Reached != 0;
            if (cpuIrq != _cpuIrq)
            {
                _cpuIrq = cpuIrq;
                OnCpuTimerIrq?.Invoke(cpuIrq);
            }
        }

        /// <summary>
        /// The state of one counter/timer channel.
        /// </summary>
        /// <remarks>
        /// Fields are public so a machine or test can inspect them, matching the other
        /// chips in this package.
        /// </remarks>
        public struct Channel
        {
            /// <summary>
            /// Limit register, Limit[21:0] in bits 30:9. 0 means free-run.
            /// </summary>
            public uint Limit;

            /// <summary>
            /// Counter register. In counter mode Count[21:0] in bits 30:9; as the user
            /// timer, the LSW with count bits 22:0 in bits 31:9.
            /// </summary>
            public uint Count;

            /// <summary>
            /// User timer MSW, count bits 53:23 in bits 30:0. Unused in counter mode.
            /// </summary>
            public uint CountHigh;

            /// <summary>
            /// L, the limit-reached bit: <see cref="TimerReached"/> or 0.
            /// </summary>
            public uint Reached;

            /// <summary>
            /// Run bit of the user timer start/stop register. Only the user timer obeys it.
            /// </summary>
            public bool Running;
        }
    }
}
