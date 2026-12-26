//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The states of the time-of-day clock this core can be in (GA22-7000-4 page 46).
    /// </summary>
    /// <remarks>
    /// The manual also has the error state (a malfunction was detected in the clock) and the
    /// not-operational state (clock power down or disabled for maintenance). This core has
    /// no clock malfunctions and the clock's power is always on, so neither can happen.
    /// </remarks>
    public enum S370TodClockState
    {
        /// <summary>Running since power-on, never set by the program: STORE CLOCK gives condition code 1.</summary>
        NotSet,

        /// <summary>Set by SET CLOCK (or at power-on from the host date) and running: condition code 0.</summary>
        Set,

        /// <summary>Set by SET CLOCK and not counting yet: condition code 3, the value is stored as it is.</summary>
        Stopped,
    }

    /// <summary>
    /// Which time base the clock steps on: the machine's <c>clock</c> setting.
    /// </summary>
    public enum S370ClockTimeBase
    {
        /// <summary>Emulated machine time (<see cref="S370MachineTimeSource"/>), the default.</summary>
        Machine,

        /// <summary>The host's wall clock (<see cref="S370HostTimeSource"/>).</summary>
        Host,
    }

    /// <summary>
    /// The System/370 time-of-day clock (GA22-7000-4 "Time-of-Day Clock", pages 46-47): a 64-bit
    /// unsigned binary counter, bit 51 stepped once a microsecond, epoch 1900-01-01 00:00 GMT.
    /// The time base is injected (<see cref="IS370TimeSource"/>); the clock counts whole
    /// microseconds of it. Reusable on its own: it knows nothing of the CPU.
    /// </summary>
    /// <remarks>
    /// <para><b>Resolution.</b> This clock is the manual's basic form: bit 51 steps every
    /// microsecond and bits 52-63 are not provided by the clock. All arithmetic is 64-bit
    /// integer; no floating point.</para>
    /// <para><b>Unique values.</b> "Successive executions [of STORE CLOCK] ... do not provide the
    /// same clock value if the clock is running", which "may be obtained by storing additional
    /// bits of lower order than the resolution of the clock" (page 47). <see cref="Store"/>
    /// does that: when the clock has not stepped since the last value stored, it stores the
    /// last value plus one in bits 52-63. Those bits are not stored in the stopped state.</para>
    /// <para><b>Resets.</b> The clock is not affected by any reset or by IPL (page 46); nothing
    /// in the CPU's resets touches it.</para>
    /// <para><b>Power-on.</b> The manual sets the clock to zero in the not-set state when its
    /// power comes on (<see cref="PowerOn"/>). The RetroCore machines instead start it from
    /// the host date and time, in the set state (Ronny's decision, 2026-12-02;
    /// <see cref="PowerOnFromHostDate"/>), the way an operator would set it at power-on.</para>
    /// <para><b>Time zone.</b> The architecture has no time-zone offset: the clock is meant to
    /// run on GMT (page 47) and the operating system keeps its own local-time offset. The
    /// offset of <see cref="PowerOnFromHostDate"/> is a host-side setting that only moves the
    /// value the clock is started with.</para>
    /// </remarks>
    public sealed class S370TodClock
    {
        /// <summary>Bits 0-51: the bits the clock provides; bit 51 is one microsecond.</summary>
        public const ulong ResolutionMask = 0xFFFFFFFFFFFFF000ul;

        /// <summary>One microsecond in clock units: a one in bit 51.</summary>
        public const ulong OneMicrosecond = 0x1000ul;

        /// <summary>The clock value at the last set, or at the last start of counting.</summary>
        private ulong _base;

        /// <summary>The time-source reading at which <see cref="_base"/> was the value.</summary>
        private long _baseNs;

        /// <summary>The last value <see cref="Store"/> stored while running; 0 = none since the last set.</summary>
        private ulong _lastStored;

        /// <summary>The time base.</summary>
        private IS370TimeSource _source;

        /// <summary>
        /// Build a clock on a time base, in the manual's power-on state: zero, not set.
        /// </summary>
        /// <param name="source">The time base.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="source"/> is null.</exception>
        public S370TodClock(IS370TimeSource source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            PowerOn();
        }

        /// <summary>Gets the time base the clock steps on.</summary>
        public IS370TimeSource Source => _source;

        /// <summary>Gets the clock's state.</summary>
        public S370TodClockState State { get; private set; }

        /// <summary>
        /// Gets or sets the TOD-clock switch on the system console: true is the enable-set
        /// position, false the secure position, where SET CLOCK changes nothing and gives
        /// condition code 1 (GA22-7000-4 pages 47 and 108). Starts true, a chosen value so a
        /// program can set the clock without an operator; a machine may make it a setting.
        /// </summary>
        public bool SettingEnabled { get; set; } = true;

        /// <summary>Gets a value indicating whether the clock is running: the set or not-set state (page 46).</summary>
        public bool Running => State != S370TodClockState.Stopped;

        /// <summary>
        /// The clock value for a time reading on a TOD date: microseconds since 1900-01-01 00:00
        /// in bits 0-51, bits 52-63 zero. Every day is 86,400 seconds (page 47).
        /// </summary>
        /// <param name="utc">The date and time; its Kind is ignored and it is taken as GMT.</param>
        /// <returns>The clock value.</returns>
        /// <exception cref="ArgumentOutOfRangeException">When the date is before 1900.</exception>
        public static ulong ValueFromDate(DateTime utc)
        {
            long ticks = utc.Ticks - S370HostTimeSource.Epoch1900Ticks;
            if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(utc), utc, "The time-of-day clock starts at 1900-01-01.");
            return (ulong)(ticks / 10) << 12;
        }

        /// <summary>
        /// The manual's power-on (page 46): value zero, not-set state, counting from now.
        /// </summary>
        public void PowerOn() => StartAt(0, S370TodClockState.NotSet);

        /// <summary>
        /// Power-on as the RetroCore machines do it: the value is the host's date and time now
        /// (UTC) plus <paramref name="offset"/>, and the clock is in the set state.
        /// </summary>
        /// <param name="offset">Host-side time-zone offset added to the UTC time; zero for GMT.</param>
        public void PowerOnFromHostDate(TimeSpan offset) => StartAt(ValueFromDate(DateTime.UtcNow + offset), S370TodClockState.Set);

        /// <summary>
        /// Put a value and state in the clock directly, counting from now when running (for a
        /// machine restoring a saved clock, and for tests).
        /// </summary>
        /// <param name="value">The value; bits 52-63 are dropped.</param>
        /// <param name="state">The state.</param>
        public void StartAt(ulong value, S370TodClockState state)
        {
            _base = value & ResolutionMask;
            _baseNs = _source.Nanoseconds;
            _lastStored = 0;
            State = state;
        }

        /// <summary>
        /// Move the clock onto another time base without changing its value (the machine's
        /// <c>clock</c> setting changed).
        /// </summary>
        /// <param name="source">The new time base.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="source"/> is null.</exception>
        public void ChangeSource(IS370TimeSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            ulong value = ValueAt(_source.Nanoseconds);
            _source = source;
            _base = value;
            _baseNs = source.Nanoseconds;
        }

        /// <summary>
        /// The clock value at a time-source reading: bits 0-51, bits 52-63 zero. A stopped
        /// clock gives the value it was set to.
        /// </summary>
        /// <param name="nanoseconds">A reading of <see cref="Source"/>.</param>
        /// <returns>The value; carries out of bit 0 are lost, as the manual says (page 46).</returns>
        public ulong ValueAt(long nanoseconds)
        {
            if (State == S370TodClockState.Stopped || nanoseconds <= _baseNs) return _base;
            ulong micros = (ulong)((nanoseconds - _baseNs) / 1000);
            return unchecked(_base + (micros << 12));
        }

        /// <summary>
        /// STORE CLOCK's fetch of the clock (GA22-7000-4 page 141): the value and the condition
        /// code. Running: a value larger than any stored before since the last set (bits 52-63
        /// used when the clock has not stepped), CC 0 set, CC 1 not set. Stopped: the value
        /// as it is, CC 3.
        /// </summary>
        /// <param name="value">The 64-bit value to store.</param>
        /// <returns>The condition code.</returns>
        public int Store(out ulong value)
        {
            if (State == S370TodClockState.Stopped)
            {
                value = _base;
                return 3;
            }

            ulong v = ValueAt(_source.Nanoseconds);

            // Unique values (page 47). The +1 lands in bits 52-63; at most a few hundred stores
            // fit in one microsecond even at the fastest setting, far below the 4,096 those bits
            // can count.
            if (_lastStored != 0 && v <= _lastStored) v = _lastStored + 1;
            _lastStored = v;
            value = v;
            return State == S370TodClockState.Set ? 0 : 1;
        }

        /// <summary>
        /// SET CLOCK after the operand is fetched (GA22-7000-4 page 108): with the TOD-clock
        /// switch in the enable-set position the value (bits 0-51) replaces the clock and the
        /// clock is stopped; it then enters the set state at once unless
        /// <paramref name="holdStopped"/> keeps it stopped (the TOD-clock sync-control bit).
        /// In the secure position nothing changes.
        /// </summary>
        /// <param name="value">The operand.</param>
        /// <param name="holdStopped">True when control register 0 bit 2 is one and the clock-synchronization facility is installed.</param>
        /// <returns>Condition code 0 clock value set, 1 clock value secure.</returns>
        public int Set(ulong value, bool holdStopped)
        {
            if (!SettingEnabled) return 1;
            _base = value & ResolutionMask;
            _lastStored = 0;
            State = S370TodClockState.Stopped;
            if (!holdStopped) StartCounting();
            return 0;
        }

        /// <summary>
        /// A stopped clock enters the set state and counts on from its value (page 47: the
        /// sync-control bit was set to zero). No effect when the clock is running.
        /// </summary>
        public void StartCounting()
        {
            if (State != S370TodClockState.Stopped) return;
            _baseNs = _source.Nanoseconds;
            State = S370TodClockState.Set;
        }

        /// <summary>
        /// The first time-source reading at which the clock's value (bits 0-51) is larger than
        /// <paramref name="compare"/>, both unsigned: when a clock-comparator request starts.
        /// </summary>
        /// <param name="compare">The clock-comparator value, bits 52-63 zero.</param>
        /// <returns>The reading; <see cref="long.MinValue"/> when it already is, <see cref="long.MaxValue"/> when the clock is stopped or the time is beyond a 64-bit count.</returns>
        public long NanosecondsWhenPast(ulong compare)
        {
            if (State == S370TodClockState.Stopped) return long.MaxValue;
            if (_base > compare) return long.MinValue;
            ulong micros = ((compare - _base) >> 12) + 1;
            ulong room = (ulong)(long.MaxValue - _baseNs) / 1000;
            if (micros > room) return long.MaxValue;
            return _baseNs + (long)(micros * 1000);
        }
    }
}
