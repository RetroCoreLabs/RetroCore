//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The timing facilities (GA22-7000-4 "Timing", pages 46-49; "External Interruption",
    /// pages 85-88): the time-of-day clock this CPU reads, its clock comparator and its CPU
    /// timer.
    /// </summary>
    /// <remarks>
    /// <para><b>Time base.</b> The clock (<see cref="TodClock"/>) carries the time source; the
    /// comparator and the CPU timer step on the same source, at the same rate (page 48). With
    /// no clock attached (the default for a bare CPU) the clock is in the not-operational state
    /// (page 46): STCK stores zeros with condition code 3, SCK gives condition code 3, and no
    /// clock-comparator request arises. The comparator and CPU timer keep what is set in them; the
    /// CPU timer then does not count, which the manual leaves to the model (page 48, "Depending on
    /// the model, the CPU timer may or may not be decremented when the time-of-day clock is in the
    /// ... not-operational state"; CHOSEN: not), and a negative value still requests its
    /// interruption.</para>
    /// <para><b>Fast path.</b> Requests for these two interruptions are conditions, not
    /// latches: they exist while the comparator is below the clock or the CPU timer is
    /// negative (page 87). The CPU keeps the source time at which the first of them will
    /// start (<see cref="_timerDueNs"/>) and, only while the PSW external mask and control
    /// register 0 bit 20 or 21 are on, reads the source once per instruction and compares.
    /// With either off, nothing is read.</para>
    /// <para><b>Resolution.</b> Both use bits 0-51 (bit 51 = 1 microsecond), the same as the
    /// clock. The manual's basic comparator compares bits 0-47 and allows more (page 48);
    /// this core compares the 52 bits its clock provides. SCKC and SPT drop bits 52-63; STCKC
    /// and STPT store them as zeros (pages 108-109, 111-112).</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>External-interruption code of the clock comparator (page 88).</summary>
        public const int ExternalCodeClockComparator = 0x1004;

        /// <summary>External-interruption code of the CPU timer (page 88).</summary>
        public const int ExternalCodeCpuTimer = 0x1005;

        /// <summary>Control register 0 bit 20: clock-comparator submask (page 88).</summary>
        private const uint Cr0ClockComparatorMask = 0x00000800;

        /// <summary>Control register 0 bit 21: CPU-timer submask (page 88).</summary>
        private const uint Cr0CpuTimerMask = 0x00000400;

        /// <summary>Both timer submasks.</summary>
        private const uint Cr0TimerMasks = Cr0ClockComparatorMask | Cr0CpuTimerMask;

        /// <summary>Control register 0 bit 2: TOD-clock sync control (page 47).</summary>
        private const uint Cr0TodSyncControl = 0x20000000;

        /// <summary>The time-of-day clock this CPU reads; null = none attached.</summary>
        private S370TodClock? _tod;

        /// <summary>The clock comparator, bits 0-51 (bits 52-63 always zero).</summary>
        private ulong _clockComparator;

        /// <summary>The CPU timer at <see cref="_cpuTimerNs"/>, bits 0-51 (bits 52-63 zero); bit 0 is the sign.</summary>
        private long _cpuTimer;

        /// <summary>The source reading at which <see cref="_cpuTimer"/> held.</summary>
        private long _cpuTimerNs;

        /// <summary>
        /// True while the CPU timer counts down: everywhere but the stopped state (page 48:
        /// "decremented when the CPU is executing instructions, during the wait state ... but
        /// it is not decremented when the CPU is in the stopped state").
        /// </summary>
        private bool _cpuTimerRunning = true;

        /// <summary>
        /// The source reading at or after which a clock-comparator or CPU-timer request may
        /// exist; <see cref="long.MaxValue"/> when neither can start.
        /// </summary>
        private long _timerDueNs = long.MaxValue;

        /// <summary>The clock's source when its tick count can be read, else null.</summary>
        private S370MachineTimeSource? _timerTicks;

        /// <summary>Before this tick neither timer can be due, so the time is not read.</summary>
        private long _timerLookTick;

        /// <summary>
        /// Gets or sets the time-of-day clock this CPU reads. The machine attaches one built on
        /// its time base (see <see cref="S370TodClock"/>); null (the default) means none: the
        /// clock is then not operational (see the class remarks). Attaching a clock does not change its
        /// value: the clock is not part of the CPU and survives every reset.
        /// </summary>
        public S370TodClock? TodClock
        {
            get => _tod;
            set
            {
                _tod = value;
                _cpuTimerNs = value == null ? 0 : value.Source.Nanoseconds;
                RecomputeTimerDue();

                // The interval timer counts on the clock's source unless the machine gave it one.
                ResolveIntervalTimerSource();
            }
        }

        /// <summary>
        /// Gets the clock comparator: bits 0-51, bits 52-63 zero (what STCKC and store status
        /// store).
        /// </summary>
        public ulong ClockComparator => _clockComparator;

        /// <summary>
        /// Gets the CPU timer now: bits 0-51, bits 52-63 zero, bit 0 the sign (what STPT and
        /// store status store). Without a clock attached it is the last value set.
        /// </summary>
        public long CpuTimer => _tod == null ? _cpuTimer : CpuTimerAt(_tod.Source.Nanoseconds);

        /// <summary>
        /// Gets a value indicating whether the clock-synchronization facility is installed. This
        /// core counts it as part of the multiprocessing feature: the other conditions of that
        /// set (malfunction alert, emergency signal, external call, TOD-clock sync check) are
        /// the multiprocessing external sources (page 86). My reading; the manual does not tie
        /// the facility to a feature.
        /// </summary>
        public bool TodClockSyncInstalled => _profile.Has(S370Facility.Multiprocessing);

        /// <summary>
        /// Move the clock and the CPU timer onto another time base, keeping every value (the
        /// machine's <c>clock</c> setting changed while the machine exists).
        /// </summary>
        /// <param name="source">The new time base.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="source"/> is null.</exception>
        /// <exception cref="InvalidOperationException">When no clock is attached.</exception>
        public void ChangeTimeSource(IS370TimeSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            S370TodClock clock = _tod ?? throw new InvalidOperationException("No time-of-day clock is attached.");
            _cpuTimer = CpuTimerAt(clock.Source.Nanoseconds);
            clock.ChangeSource(source);
            _cpuTimerNs = source.Nanoseconds;
            RecomputeTimerDue();
            ResolveIntervalTimerSource();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The CPU timer (page 48) and the interval timer (page 50) stop counting when the CPU
        /// enters the stopped state.
        /// </remarks>
        public override void EnterStopMode(StopMode mode, string reason, uint faultingPc = 0)
        {
            bool counted = CpuTimerCountsIn(StopMode);
            bool intervalCounted = IntervalTimerCountsIn(StopMode);
            if (mode != StopMode && S370Log.IsOn(S370LogCategory.Cpu))
            {
                LogRepeatsEnd();
                S370Log.Write(S370LogCategory.Cpu, "CPU " + StopMode + " -> " + mode + ": " + reason + " (PSW " + _regs.Psw.ToString("X16", System.Globalization.CultureInfo.InvariantCulture) + ")");
            }

            base.EnterStopMode(mode, reason, faultingPc);
            if (counted && !CpuTimerCountsIn(mode)) FreezeCpuTimer();
            if (intervalCounted && !IntervalTimerCountsIn(mode)) FreezeIntervalTimer();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The CPU timer (page 48) and the interval timer (page 50) count again when the CPU
        /// leaves the stopped state.
        /// </remarks>
        public override void ClearStopMode()
        {
            if (StopMode != StopMode.NONE && S370Log.IsOn(S370LogCategory.Cpu))
            {
                LogRepeatsEnd();
                S370Log.Write(S370LogCategory.Cpu, "CPU " + StopMode + " -> running (PSW " + _regs.Psw.ToString("X16", System.Globalization.CultureInfo.InvariantCulture) + ")");
            }

            base.ClearStopMode();
            ThawCpuTimer();
            ThawIntervalTimer();
        }

        /// <summary>
        /// Clear the clock comparator and the CPU timer to zero (power-on and initial CPU reset,
        /// page 51; "initialized to zero", pages 48-49). The clock itself is not touched.
        /// </summary>
        internal void ClearTimingRegisters()
        {
            _clockComparator = 0;
            _cpuTimer = 0;
            _cpuTimerNs = _tod == null ? 0 : _tod.Source.Nanoseconds;
            RecomputeTimerDue();
        }

        /// <summary>
        /// Control register 0 may have changed (LCTL, initial CPU reset): a clock held stopped by
        /// the sync-control bit starts counting when the bit is zero (page 47).
        /// </summary>
        internal void ControlRegister0Changed()
        {
            S370TodClock? clock = _tod;
            if (clock == null || clock.State != S370TodClockState.Stopped) return;
            if ((_regs.State.CR0 & Cr0TodSyncControl) != 0 && TodClockSyncInstalled) return;
            clock.StartCounting();
            RecomputeTimerDue();
        }

        /// <summary>
        /// SET CLOCK after the operand is fetched (page 108).
        /// </summary>
        /// <param name="clock">The clock.</param>
        /// <param name="value">The operand.</param>
        /// <returns>The condition code.</returns>
        internal int SetClock(S370TodClock clock, ulong value)
        {
            bool hold = (_regs.State.CR0 & Cr0TodSyncControl) != 0 && TodClockSyncInstalled;
            int cc = clock.Set(value, hold);
            RecomputeTimerDue();
            return cc;
        }

        /// <summary>SET CLOCK COMPARATOR after the operand is fetched (page 108): bits 52-63 are dropped.</summary>
        /// <param name="value">The operand.</param>
        internal void SetClockComparator(ulong value)
        {
            _clockComparator = value & S370TodClock.ResolutionMask;
            RecomputeTimerDue();
        }

        /// <summary>SET CPU TIMER after the operand is fetched (page 109): bits 52-63 are dropped.</summary>
        /// <param name="value">The operand.</param>
        internal void SetCpuTimer(ulong value)
        {
            _cpuTimer = (long)(value & S370TodClock.ResolutionMask);
            _cpuTimerNs = _tod == null ? 0 : _tod.Source.Nanoseconds;
            RecomputeTimerDue();
        }

        /// <summary>
        /// The CPU timer at a source reading: one subtracted in bit 51 per whole microsecond
        /// since <see cref="_cpuTimerNs"/> while it runs. Binary wraparound, as a counter.
        /// </summary>
        /// <param name="nanoseconds">A reading of the clock's source.</param>
        /// <returns>The value.</returns>
        private long CpuTimerAt(long nanoseconds)
        {
            if (!_cpuTimerRunning || nanoseconds <= _cpuTimerNs) return _cpuTimer;
            long micros = (nanoseconds - _cpuTimerNs) / 1000;
            return unchecked(_cpuTimer - (micros << 12));
        }

        /// <summary>
        /// True when the CPU timer counts in a stop mode: running and the wait state (also the
        /// core's WAIT stop, a wait nothing could end), not the stopped state or a crash. At a breakpoint
        /// only on machine time, which stands still there.
        /// </summary>
        /// <param name="mode">The stop mode.</param>
        /// <returns>True when it counts.</returns>
        private bool CpuTimerCountsIn(StopMode mode) => CountsIn(mode, _tod?.Source);

        // Machine time stands still at the debugger's stop by itself. Freezing a timer there as well would take the end
        // of the instruction the stop came in away from it.
        private static bool CountsIn(StopMode mode, IS370TimeSource? source)
            => mode == StopMode.NONE || mode == StopMode.WAIT || (mode == StopMode.PAUSED && source is S370MachineTimeSource);

        /// <summary>The CPU entered the stopped state: keep the CPU timer's value and stop counting.</summary>
        private void FreezeCpuTimer()
        {
            if (!_cpuTimerRunning) return;
            if (_tod != null) _cpuTimer = CpuTimerAt(_tod.Source.Nanoseconds);
            _cpuTimerRunning = false;
            RecomputeTimerDue();
        }

        /// <summary>The CPU left the stopped state: the CPU timer counts on from its value.</summary>
        private void ThawCpuTimer()
        {
            if (_cpuTimerRunning) return;
            _cpuTimerRunning = true;
            _cpuTimerNs = _tod == null ? 0 : _tod.Source.Nanoseconds;
            RecomputeTimerDue();
        }

        /// <summary>
        /// Work out <see cref="_timerDueNs"/> again after the clock, the comparator, the CPU timer
        /// or its running state changed.
        /// </summary>
        private void RecomputeTimerDue()
        {
            S370TodClock? clock = _tod;
            _timerTicks = clock?.Source as S370MachineTimeSource;
            if (_timerTicks != null && !_timerTicks.HasTicks) _timerTicks = null;
            _timerLookTick = 0;
            if (clock == null)
            {
                _timerDueNs = long.MaxValue;
                return;
            }

            long comparatorDue = clock.NanosecondsWhenPast(_clockComparator);
            long timerDue = CpuTimerDue();
            _timerDueNs = comparatorDue < timerDue ? comparatorDue : timerDue;
        }

        /// <summary>The time-source reading at which the CPU timer is negative.</summary>
        /// <returns>The reading; <see cref="long.MinValue"/> when it already is, <see cref="long.MaxValue"/> when it never will be.</returns>
        private long CpuTimerDue()
        {
            if (_cpuTimer < 0) return long.MinValue;
            if (!_cpuTimerRunning) return long.MaxValue;

            // The value it had at _cpuTimerNs is still the base: it goes negative after
            // (value >> 12) + 1 whole microseconds.
            long micros = (_cpuTimer >> 12) + 1;
            long room = (long.MaxValue - _cpuTimerNs) / 1000;
            return micros > room ? long.MaxValue : _cpuTimerNs + micros * 1000;
        }

        /// <summary>
        /// The machine tells the CPU its tick, every time it has moved on: a machine that does so
        /// spares the CPU reading it between every two instructions. A CPU that is never told reads
        /// it itself.
        /// </summary>
        /// <param name="tick">The scheduler's tick, which the clock's source counts on.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void NoteTick(long tick) => _tickNow = tick;

        /// <summary>
        /// The machine changed how many ticks a second of its time has: when a timer may be due is
        /// worked out again at the next step.
        /// </summary>
        public void TickRateChanged()
        {
            _intervalTimerLookTick = _intervalTimerSource == null ? long.MaxValue : 0;
            _timerLookTick = 0;
        }

        /// <summary>
        /// Nanoseconds until a waiting CPU's next step has timer work: the interval timer's next
        /// interruption request (made whether or not the CPU is enabled for the interruption), and
        /// the clock comparator and the CPU timer when the CPU is enabled for them.
        /// </summary>
        /// <remarks>
        /// The interval timer's updates of location 80 in between are not events: a waiting CPU
        /// executes nothing, its next step subtracts every period that ended at once (page 49
        /// allows a delayed update to take off more than one unit), and a channel that touches the
        /// word first brings it up to date (<see cref="IntervalTimerWordUse"/>). So the wait sleeps
        /// to the next real event, not to every 1/300 s.
        /// </remarks>
        /// <returns>The time left, 0 or less when there is work now, <see cref="long.MaxValue"/> when no timer has any.</returns>
        public long NanosecondsToTimerEvent()
        {
            long left = long.MaxValue;
            IS370TimeSource? intervalSource = _intervalTimerSource;
            if (intervalSource != null && _intervalTimerDueNs != long.MaxValue)
            {
                long now = intervalSource.Nanoseconds;
                long request = IntervalTimerRequestDueNs(now);
                if (request != long.MaxValue) left = request - now;
            }

            S370TodClock? clock = _tod;
            if (clock == null || !TimerInterruptionsEnabled()) return left;
            uint cr0 = _regs.State.CR0;
            long due = long.MaxValue;
            if ((cr0 & Cr0ClockComparatorMask) != 0) due = clock.NanosecondsWhenPast(_clockComparator);
            if ((cr0 & Cr0CpuTimerMask) != 0)
            {
                long timer = CpuTimerDue();
                if (timer < due) due = timer;
            }

            if (due == long.MaxValue) return left;
            if (due == long.MinValue) return 0;
            due -= clock.Source.Nanoseconds;
            return due < left ? due : left;
        }

        /// <summary>
        /// True when the PSW external mask and a timer submask are on: the only case in which
        /// the fast path looks at the time.
        /// </summary>
        /// <returns>True when a timer interruption could be taken.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TimerInterruptionsEnabled()
        {
            ref CpuStateS370 s = ref _regs.State;
            return (s.SystemMask & 0x01) != 0 && (s.CR0 & Cr0TimerMasks) != 0;
        }

        /// <summary>
        /// The enabled clock-comparator or CPU-timer request that exists now, if any (pages
        /// 87-88): comparator below the clock while the clock runs; CPU timer negative. The
        /// comparator ranks above the CPU timer (page 86).
        /// </summary>
        /// <returns>The external-interruption code, or 0.</returns>
        private int EnabledTimerCode()
        {
            S370TodClock? clock = _tod;
            if (clock == null) return (_regs.State.CR0 & Cr0CpuTimerMask) != 0 && _cpuTimer < 0 ? ExternalCodeCpuTimer : 0;
            S370MachineTimeSource? ticks = _timerTicks;
            if (ticks != null && ticks.Ticks < _timerLookTick) return 0;
            long now = clock.Source.Nanoseconds;
            if (now < _timerDueNs)
            {
                if (ticks != null) _timerLookTick = ticks.TickToLookAt(_timerDueNs);
                return 0;
            }

            uint cr0 = _regs.State.CR0;
            if ((cr0 & Cr0ClockComparatorMask) != 0 && clock.Running && clock.ValueAt(now) > _clockComparator)
            {
                return ExternalCodeClockComparator;
            }

            if ((cr0 & Cr0CpuTimerMask) != 0 && CpuTimerAt(now) < 0) return ExternalCodeCpuTimer;
            return 0;
        }

        /// <summary>
        /// Take a clock-comparator or CPU-timer external interruption when one is requested and
        /// enabled (caller checked <see cref="TimerInterruptionsEnabled"/>). The request is not
        /// cleared: it lasts while its condition does (pages 87-88). BC mode: the code in the
        /// old PSW; EC mode: zeros at 132-133 and the code at 134-135. Old PSW 24, new PSW 88.
        /// </summary>
        /// <returns>True when an interruption was taken.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TakeTimerInterruption()
        {
            int code = EnabledTimerCode();
            if (code == 0) return false;
            ref CpuStateS370 s = ref _regs.State;
            s.InstructionLengthCode = 0;
            s.InterruptionCode = code;
            SwapPsw(ExternalOldPsw, ExternalNewPsw, ExternalCodeArea, "external");
            return true;
        }

        /// <summary>
        /// True when a clock-comparator or CPU-timer interruption can end a wait the CPU enters:
        /// it is enabled for one, and its condition can still come (a running clock for the
        /// comparator; a running or negative CPU timer).
        /// </summary>
        /// <returns>True when the wait can end that way.</returns>
        private bool TimerCanEndWait()
        {
            if (!TimerInterruptionsEnabled()) return false;
            S370TodClock? clock = _tod;
            if (clock == null) return (_regs.State.CR0 & Cr0CpuTimerMask) != 0 && _cpuTimer < 0;
            uint cr0 = _regs.State.CR0;
            if ((cr0 & Cr0ClockComparatorMask) != 0 && clock.Running) return true;
            return (cr0 & Cr0CpuTimerMask) != 0 && (_cpuTimerRunning || _cpuTimer < 0);
        }
    }
}
