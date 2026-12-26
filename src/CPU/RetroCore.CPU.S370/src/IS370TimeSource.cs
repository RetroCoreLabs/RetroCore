//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Reads a count of nanoseconds, for <see cref="S370MachineTimeSource"/>.
    /// </summary>
    /// <returns>Nanoseconds since some fixed start.</returns>
    public delegate long S370NanosecondsReader();

    /// <summary>
    /// Reads the machine's tick count, for <see cref="S370MachineTimeSource"/>.
    /// </summary>
    /// <returns>Ticks since some fixed start.</returns>
    public delegate long S370TickReader();

    /// <summary>
    /// Reads how many ticks a second of machine time has, for <see cref="S370MachineTimeSource"/>.
    /// </summary>
    /// <returns>Ticks a second.</returns>
    public delegate double S370TickRateReader();

    /// <summary>
    /// The time base the time-of-day clock, the clock comparator and the CPU timer step on:
    /// a count of nanoseconds that only goes forward.
    /// </summary>
    /// <remarks>
    /// <para>Two kinds exist (decided by Ronny 2026-12-02; the machine's <c>clock</c> setting
    /// picks one): <see cref="S370MachineTimeSource"/>, emulated machine time, the default; and
    /// <see cref="S370HostTimeSource"/>, the host's real wall clock.</para>
    /// <para>The CPU reads it once per instruction only while the PSW external mask and
    /// control register 0 bit 20 or 21 are on, and then only to compare it with the next due
    /// time; keep the read cheap.</para>
    /// </remarks>
    public interface IS370TimeSource
    {
        /// <summary>Gets the current time in nanoseconds since the source's own start.</summary>
        long Nanoseconds { get; }
    }

    /// <summary>
    /// Emulated machine time: nanoseconds the machine has run, read through a delegate the
    /// machine supplies (for example its device scheduler's current time). Time only passes
    /// while the machine runs instructions, so the clock stands still while it is paused and
    /// keeps its pace when the host is slow or fast.
    /// </summary>
    /// <remarks>
    /// The time-of-day clock is not affected by any reset (GA22-7000-4 page 46), but a
    /// machine may start its own time count from zero on a reset. The machine must call
    /// <see cref="BeforeTimeRestart"/> just before it does that, so this source carries on
    /// from where it was. A count that goes backwards without that call is a machine wiring
    /// fault and throws, rather than handing the clock a wrong time.
    /// </remarks>
    public sealed class S370MachineTimeSource : IS370TimeSource
    {
        /// <summary>The machine's time reader.</summary>
        private readonly S370NanosecondsReader _reader;

        /// <summary>The machine's tick reader; null when it gave none.</summary>
        private readonly S370TickReader? _ticks;

        /// <summary>The machine's tick rate; null when it gave no tick reader.</summary>
        private readonly S370TickRateReader? _rate;

        /// <summary>Ticks added to the reader's count: the ticks before its restarts.</summary>
        private long _tickOffset;

        /// <summary>Nanoseconds added to the reader's count: the time before its restarts.</summary>
        private long _offset;

        /// <summary>The last raw count read, to catch a count that went backwards.</summary>
        private long _lastRaw;

        /// <summary>
        /// Build the source.
        /// </summary>
        /// <param name="reader">Reads the machine's emulated time in nanoseconds.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="reader"/> is null.</exception>
        public S370MachineTimeSource(S370NanosecondsReader reader)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _lastRaw = _reader();
        }

        /// <summary>
        /// Build the source with the machine's tick count, which is cheaper to read than the time
        /// (the time is worked out from it), so the CPU reads the time only when a timer may be due.
        /// </summary>
        /// <param name="reader">Reads the machine's emulated time in nanoseconds.</param>
        /// <param name="ticks">Reads the machine's tick count; it starts again with the time.</param>
        /// <param name="rate">Reads the tick rate. The machine tells the CPU when it changes (<see cref="S370Cpu.TickRateChanged"/>).</param>
        /// <exception cref="ArgumentNullException">When an argument is null.</exception>
        public S370MachineTimeSource(S370NanosecondsReader reader, S370TickReader ticks, S370TickRateReader rate)
            : this(reader)
        {
            _ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
            _rate = rate ?? throw new ArgumentNullException(nameof(rate));
        }

        /// <summary>Gets a value indicating whether the tick count can be read (<see cref="Ticks"/>).</summary>
        public bool HasTicks => _ticks != null;

        /// <summary>Gets the machine's tick count, going on over restarts. Only with <see cref="HasTicks"/>.</summary>
        public long Ticks => _tickOffset + _ticks!();

        /// <summary>
        /// The first tick at which a time may have come: at every tick before it the time has
        /// not come yet, at the current tick rate. Only with <see cref="HasTicks"/>.
        /// </summary>
        /// <param name="nanoseconds">A time of this source, not come yet.</param>
        /// <returns>The tick, in the count of <see cref="Ticks"/>.</returns>
        public long TickToLookAt(long nanoseconds)
        {
            long clocks = WakeClocks.Until(Nanoseconds, nanoseconds, _rate!());
            return clocks == IWakeableDevice.NoWorkUntilWoken ? long.MaxValue : Ticks + clocks + 1;
        }

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">When the machine's count went backwards without <see cref="BeforeTimeRestart"/>.</exception>
        public long Nanoseconds
        {
            get
            {
                long raw = _reader();
                if (raw < _lastRaw)
                {
                    throw new InvalidOperationException(
                        "The machine's time went backwards (" + _lastRaw + " ns to " + raw
                        + " ns) without S370MachineTimeSource.BeforeTimeRestart being called first.");
                }

                _lastRaw = raw;
                return _offset + raw;
            }
        }

        /// <summary>
        /// The machine is about to start its time count again from zero (a scheduler reset).
        /// The time counted so far is kept, so this source keeps going forward.
        /// </summary>
        public void BeforeTimeRestart()
        {
            long raw = _reader();
            if (raw < _lastRaw) raw = _lastRaw;
            _offset += raw;
            _lastRaw = 0;
            if (_ticks != null) _tickOffset += _ticks();
        }
    }

    /// <summary>
    /// Host time: the host's real wall clock (UTC), in nanoseconds since 1900-01-01 00:00 UTC,
    /// the standard epoch of the time-of-day clock (GA22-7000-4 page 47). The clock then shows
    /// the real date and time however fast or slow the machine runs.
    /// </summary>
    /// <remarks>
    /// The wall clock can be moved back by the host (a time sync). The time-of-day clock then
    /// holds rather than going backwards: STORE CLOCK never returns a smaller value than it
    /// returned before (see <see cref="S370TodClock"/>).
    /// </remarks>
    public sealed class S370HostTimeSource : IS370TimeSource
    {
        /// <summary>1900-01-01 00:00 UTC in .NET ticks (100 ns units since year 1).</summary>
        internal static readonly long Epoch1900Ticks = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

        /// <inheritdoc/>
        /// <remarks>
        /// .NET ticks are 100 ns; nanoseconds since 1900 fit a signed 64-bit count until the
        /// year 2192.
        /// </remarks>
        public long Nanoseconds => (DateTime.UtcNow.Ticks - Epoch1900Ticks) * 100;
    }
}
