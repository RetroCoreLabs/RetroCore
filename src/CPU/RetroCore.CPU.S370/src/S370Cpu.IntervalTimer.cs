//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The interval timer: the word at real location 80 (GA22-7000-4 "Interval Timer", pages
    /// 49-50, and page 86; System/360: A22-6821-7 "Timer Feature" page 17.1 and "Timer" pages
    /// 81-82).
    /// </summary>
    /// <remarks>
    /// <para><b>What it does.</b> The word is a signed binary count. In the basic form one is
    /// subtracted in bit position 23 every 1/300 of a second (System/370, page 49; on
    /// System/360 the line-frequency timer subtracts in bits 21 and 23 every 1/60 s or 21 and 22
    /// every 1/50 s, which "operates as if bit position 23 were being decremented by one every
    /// 1/300 of a second", A22-6821-7 page 81). This core is the basic form: bits 24-31 are
    /// never changed by the count. Going from a positive number or zero to a negative number
    /// makes an external-interruption request with code bit 8 (<c>0x0080</c>; System/360 PSW
    /// bit 24), which stays pending until the interruption is taken or a CPU reset clears it.
    /// Going from a large negative to a large positive number is ignored.</para>
    /// <para><b>When it counts.</b> Only between instructions (page 49: "The updating occurs
    /// only between the execution of instructions"), in the wait state too, never in the
    /// stopped state (page 50). When updating is delayed by more than one period "the contents
    /// of the timer may be reduced by more than one unit in a single updating cycle" (page 49),
    /// which is what happens here when time has run on between two looks: every whole 1/300
    /// second that has passed is subtracted at once.</para>
    /// <para><b>Time base.</b> <see cref="IntervalTimerSource"/>, or the time-of-day clock's
    /// source when that is not set. A 1/300 second is not a whole number of nanoseconds, so the
    /// count of periods is kept against a start point that moves on in steps of exactly three
    /// periods (10,000,000 ns): no rounding builds up. With no time source attached the timer
    /// cannot count and location 80 is left alone; a machine must attach one.</para>
    /// <para><b>Storage.</b> Location 80 is a real address, so it is prefixed and never
    /// translated (pages 61-62). The update is not subject to protection (page 38), is not a
    /// program event (page 43), and sets the change bit (page 38: the change bit "is set to
    /// one each time information is stored into the corresponding storage block").</para>
    /// <para><b>Installed.</b> On every System/370 CPU (Appendix A, page 249); "an optional
    /// feature on some models" of System/360 (A22-6821-7 page 82). See
    /// <see cref="S370Facility.IntervalTimer"/>.</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>External-interruption code bit 8: the interval timer (page 86).</summary>
        public const int ExternalCodeIntervalTimer = 0x0080;

        /// <summary>Real location of the interval timer (page 49).</summary>
        private const uint IntervalTimerLocation = 80;

        /// <summary>One unit in bit position 23 of the timer word.</summary>
        private const long IntervalTimerUnit = 0x100;

        /// <summary>Three periods of 1/300 second, exactly, in nanoseconds.</summary>
        private const long IntervalTimerThreePeriodsNs = 10_000_000;

        /// <summary>Control register 0 bit 24: interval-timer submask (page 86), initial value one.</summary>
        private const uint Cr0IntervalTimerMask = 0x00000080;

        /// <summary>The time source the machine set for the timer; null to use the clock's.</summary>
        private IS370TimeSource? _intervalTimerSourceSet;

        /// <summary>The time source the timer counts on now; null when it cannot count.</summary>
        private IS370TimeSource? _intervalTimerSource;

        /// <summary>Source reading from which <see cref="_intervalTimerPeriods"/> are counted.</summary>
        private long _intervalTimerAnchorNs;

        /// <summary>Periods of 1/300 second already subtracted since the anchor: 0, 1 or 2.</summary>
        private long _intervalTimerPeriods;

        /// <summary>Source reading at which the next period ends; <see cref="long.MaxValue"/> while stopped.</summary>
        private long _intervalTimerDueNs = long.MaxValue;

        /// <summary>The interval timer's source when its tick count can be read, else null.</summary>
        private S370MachineTimeSource? _intervalTimerTicks;

        /// <summary>Before this tick the next period cannot have ended, so the time is not read.</summary>
        private long _intervalTimerLookTick;

        /// <summary>True while the timer counts: everywhere but the stopped state.</summary>
        private bool _intervalTimerRunning = true;

        /// <summary>Nanoseconds since the anchor when the timer was stopped; kept across the stopped state.</summary>
        private long _intervalTimerFrozenNs;

        /// <summary>
        /// Gets or sets the time source the interval timer counts on. When null (the default)
        /// it counts on the time-of-day clock's source (<see cref="TodClock"/>); a System/360
        /// machine, which has no time-of-day clock, sets this. Ignored when the model has no
        /// interval timer. Changing it keeps the timer's value and where it is in the current
        /// period.
        /// </summary>
        public IS370TimeSource? IntervalTimerSource
        {
            get => _intervalTimerSourceSet;
            set
            {
                _intervalTimerSourceSet = value;
                ResolveIntervalTimerSource();
            }
        }

        /// <summary>
        /// Gets a value indicating whether the interval timer counts now: installed, a time source
        /// attached, and the CPU not in the stopped state.
        /// </summary>
        public bool IntervalTimerCounting => _intervalTimerSource != null && _intervalTimerRunning;

        /// <summary>
        /// Start the timer's period count afresh at power-on: no period begun yet.
        /// </summary>
        private void RestartIntervalTimer()
        {
            _intervalTimerRunning = true;
            _intervalTimerPeriods = 0;
            _intervalTimerFrozenNs = 0;
            ResolveIntervalTimerSource();
            IS370TimeSource? source = _intervalTimerSource;
            _intervalTimerAnchorNs = source == null ? 0 : source.Nanoseconds;
            RecomputeIntervalTimerDue();
        }

        /// <summary>
        /// Pick the time source again (installed, <see cref="IntervalTimerSource"/>, else the
        /// clock's). When it changes, the time since the anchor is carried over to the new one.
        /// </summary>
        private void ResolveIntervalTimerSource()
        {
            IS370TimeSource? wanted = _profile.Has(S370Facility.IntervalTimer) ? (_intervalTimerSourceSet ?? _tod?.Source) : null;
            IS370TimeSource? current = _intervalTimerSource;
            if (ReferenceEquals(wanted, current)) return;

            long phase = _intervalTimerFrozenNs;
            if (current != null && _intervalTimerRunning)
            {
                long now = current.Nanoseconds;
                UpdateIntervalTimer(now);
                phase = now - _intervalTimerAnchorNs;
            }

            _intervalTimerSource = wanted;
            if (wanted != null)
            {
                if (_intervalTimerRunning) _intervalTimerAnchorNs = wanted.Nanoseconds - phase;
                else _intervalTimerFrozenNs = phase;
            }

            RecomputeIntervalTimerDue();
        }

        /// <summary>
        /// The between-instructions look at the timer (caller checked a source is attached):
        /// update location 80 once a period has ended.
        /// </summary>
        private void StepIntervalTimer()
        {
            S370MachineTimeSource? ticks = _intervalTimerTicks;
            if (ticks != null && ticks.Ticks < _intervalTimerLookTick) return;
            long now = _intervalTimerSource!.Nanoseconds;
            if (now < _intervalTimerDueNs)
            {
                if (ticks != null) _intervalTimerLookTick = ticks.TickToLookAt(_intervalTimerDueNs);
                return;
            }

            UpdateIntervalTimer(now);
        }

        /// <summary>
        /// Bring location 80 up to date before something other than this CPU's instructions reads
        /// or stores it: a channel's data transfer or CCW fetch. In the wait state the CPU executes
        /// nothing, so the periods that ended since its last step are not subtracted yet; page 49
        /// allows that ("the contents of the timer may be reduced by more than one unit in a single
        /// updating cycle" when updating is delayed). They are subtracted here, at once, before the
        /// access, so the reader sees the value the word has now, and a store that follows is the
        /// value the timer counts on from. Does nothing unless the access touches the word.
        /// </summary>
        /// <param name="absolute">Absolute address of the first byte accessed.</param>
        /// <param name="length">Bytes accessed, 1 or more.</param>
        public void IntervalTimerWordUse(uint absolute, uint length)
        {
            IS370TimeSource? source = _intervalTimerSource;
            if (source == null || !_intervalTimerRunning) return;
            uint word = RealToAbsolute(IntervalTimerLocation);
            if (absolute >= word + 4 || word >= absolute + length) return;
            long now = source.Nanoseconds;
            if (now >= _intervalTimerDueNs) UpdateIntervalTimer(now);
        }

        /// <summary>
        /// The source reading at which the interval timer next makes its interruption request:
        /// the end of the period whose unit takes the value from zero or positive to negative
        /// (page 49). Worked out from the word in storage and the periods that have ended but are
        /// not subtracted yet, with the same period ends as <see cref="RecomputeIntervalTimerDue"/>,
        /// so a waiting CPU that steps at that time makes the request at the same machine time as
        /// one that stepped at every period.
        /// </summary>
        /// <param name="now">A reading of the timer's source.</param>
        /// <returns>The source reading; <see cref="long.MaxValue"/> when the timer does not count.</returns>
        private long IntervalTimerRequestDueNs(long now)
        {
            if (_intervalTimerSource == null || !_intervalTimerRunning || _intervalTimerDueNs == long.MaxValue) return long.MaxValue;

            // Periods ended since the anchor by now, and those of them not yet subtracted.
            long elapsed = now - _intervalTimerAnchorNs;
            long total = _intervalTimerPeriods;
            if (elapsed >= 0)
            {
                total = ((elapsed / IntervalTimerThreePeriodsNs) * 3) + ((elapsed % IntervalTimerThreePeriodsNs) * 3 / IntervalTimerThreePeriodsNs);
                if (total < _intervalTimerPeriods) total = _intervalTimerPeriods;
            }

            long value = (long)(int)_bus.ReadMemory32(RealToAbsolute(IntervalTimerLocation)) - ((total - _intervalTimerPeriods) * IntervalTimerUnit);

            // The request comes when the count passes below a multiple of 2^32 going down (as in
            // DecrementIntervalTimer): the first period k after which value - k units is below it.
            long boundary = (value >> 32) << 32;
            long periods = ((value - boundary) / IntervalTimerUnit) + 1;
            long target = total + periods;
            return _intervalTimerAnchorNs + (((target * IntervalTimerThreePeriodsNs) + 2) / 3);
        }

        /// <summary>
        /// Subtract every whole period that has ended by <paramref name="now"/> from location 80,
        /// one unit in bit 23 each, and make the interruption request when the value went from
        /// zero or positive to negative (page 49).
        /// </summary>
        /// <param name="now">A reading of the timer's source.</param>
        private void UpdateIntervalTimer(long now)
        {
            if (!_intervalTimerRunning) return;
            long elapsed = now - _intervalTimerAnchorNs;
            if (elapsed < 0) return;

            // Periods ended since the anchor, without rounding: three to every 10 ms.
            long blocks = elapsed / IntervalTimerThreePeriodsNs;
            long total = (blocks * 3) + ((elapsed % IntervalTimerThreePeriodsNs) * 3 / IntervalTimerThreePeriodsNs);
            long periods = total - _intervalTimerPeriods;
            _intervalTimerAnchorNs += blocks * IntervalTimerThreePeriodsNs;
            _intervalTimerPeriods = total - (blocks * 3);
            if (periods > 0) DecrementIntervalTimer(periods);
            RecomputeIntervalTimerDue();
        }

        /// <summary>
        /// Subtract <paramref name="periods"/> units in bit 23 from the word at real location 80.
        /// </summary>
        /// <param name="periods">Whole periods ended, 1 or more.</param>
        private void DecrementIntervalTimer(long periods)
        {
            uint absolute = RealToAbsolute(IntervalTimerLocation);
            long before = (int)_bus.ReadMemory32(absolute);
            long after = before - (periods * IntervalTimerUnit);
            _bus.WriteMemory32(absolute, unchecked((uint)after));
            _keys.Record(absolute, true);

            // The word passes from 0 to a negative number each time the full count passes a
            // multiple of 2^32 going down; going from the most negative number to the most
            // positive one (an odd multiple of 2^31) is the ignored overflow.
            if ((before >> 32) != (after >> 32)) RequestExternal(ExternalCodeIntervalTimer);
        }

        /// <summary>Work out when the next period ends.</summary>
        private void RecomputeIntervalTimerDue()
        {
            _intervalTimerTicks = _intervalTimerSource as S370MachineTimeSource;
            if (_intervalTimerTicks != null && !_intervalTimerTicks.HasTicks) _intervalTimerTicks = null;
            _intervalTimerLookTick = _intervalTimerSource == null ? long.MaxValue : 0;
            if (_intervalTimerSource == null || !_intervalTimerRunning)
            {
                _intervalTimerDueNs = long.MaxValue;
                return;
            }

            // Period k ends at anchor + ceiling(k * 10,000,000 / 3) ns.
            long next = _intervalTimerPeriods + 1;
            _intervalTimerDueNs = _intervalTimerAnchorNs + (((next * IntervalTimerThreePeriodsNs) + 2) / 3);
        }

        /// <summary>
        /// The CPU entered the stopped state: bring location 80 up to date and stop counting,
        /// keeping how far into the current period it was (page 50: "The timer value is not
        /// decremented when the CPU is not in the operating state").
        /// </summary>
        private void FreezeIntervalTimer()
        {
            if (!_intervalTimerRunning) return;
            IS370TimeSource? source = _intervalTimerSource;
            if (source != null)
            {
                long now = source.Nanoseconds;
                UpdateIntervalTimer(now);
                _intervalTimerFrozenNs = now - _intervalTimerAnchorNs;
            }

            _intervalTimerRunning = false;
            RecomputeIntervalTimerDue();
        }

        /// <summary>The CPU left the stopped state: count on from where it stopped.</summary>
        private void ThawIntervalTimer()
        {
            if (_intervalTimerRunning) return;
            _intervalTimerRunning = true;
            IS370TimeSource? source = _intervalTimerSource;
            if (source != null) _intervalTimerAnchorNs = source.Nanoseconds - _intervalTimerFrozenNs;
            RecomputeIntervalTimerDue();
        }

        /// <summary>
        /// True when the interval timer can end a wait the CPU enters: it counts and the CPU is
        /// enabled for its interruption (PSW bit 7 and, on System/370, control register 0 bit 24).
        /// </summary>
        /// <returns>True when the wait can end that way.</returns>
        private bool IntervalTimerCanEndWait()
        {
            if (_intervalTimerSource == null || !_intervalTimerRunning) return false;
            ref CpuStateS370 s = ref _regs.State;
            if ((s.SystemMask & 0x01) == 0) return false;
            return !_profile.HasControlRegisters || (s.CR0 & Cr0IntervalTimerMask) != 0;
        }

        /// <summary>
        /// Stop modes the interval timer counts in: running and the wait state (also the core's
        /// WAIT stop), the same as the CPU timer; and never while the rate control is at
        /// INSTRUCTION STEP ("The interval timer is not updated while the rate control is in the
        /// instruction-step setting", GA22-7000-4 page 246).
        /// </summary>
        /// <param name="mode">The stop mode.</param>
        /// <returns>True when it counts.</returns>
        private bool IntervalTimerCountsIn(StopMode mode) => !_instructionStep && (mode == StopMode.NONE || mode == StopMode.WAIT);
    }
}
