//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// A device's clock.
    /// </summary>
    /// <param name="tick">The tick it is called for.</param>
    internal delegate void DeviceClock(in SchedulerTick tick);

    /// <summary>
    /// Internal class to track scheduled devices with tick-based timing.
    /// </summary>
    /// <remarks>
    /// The interval between two firings is kept with a 32-bit fraction (fixed point 32.32), so
    /// a device whose rate is not a whole number of scheduler ticks still fires at exactly its
    /// rate on average: a VIA at 783.36 kHz on a 979.2 kHz tick fires every 1.25 ticks, as
    /// 1, 1, 1, 2, 1, 1, 1, 2 ticks. Rounding the interval to a whole number of ticks made that
    /// VIA run 25 percent fast, and the Macintosh ROM's timer-measured floppy speed came out
    /// wrong by the same 25 percent. A device still fires at most once per tick.
    /// <para><b>Sleeping</b></para>
    /// A device that implements <see cref="IWakeableDevice"/> can skip clocks
    /// (<see cref="Sleep"/>). The skipped clocks stay on the same exact grid: a sleep of K clocks
    /// moves the due time on by exactly K intervals, and the call that ends it stands for all of
    /// them (<see cref="TakeClocks"/>). A wake (<see cref="WakeAt"/>) counts the grid points that
    /// have passed, hands them over, and puts the device back on its next one. The grid
    /// arithmetic here uses 128-bit values; it runs once per sleep and per wake, not per tick.
    /// </remarks>
    internal sealed class TickScheduledDevice   // sealed: storing one in an array then needs no type check
    {
        /// <summary>Where the entry is kept: in none of the scheduler's queues (it left the scheduler).</summary>
        internal const byte InNoQueue = 0;

        /// <summary>Where the entry is kept: in the scheduler's heap of devices sorted by next tick.</summary>
        internal const byte InHeap = 1;

        /// <summary>Where the entry is kept: in the scheduler's list of devices that fire together on the soonest tick.</summary>
        internal const byte InNextTick = 2;

        /// <summary>Where the entry is kept: in the list of the pass that runs now.</summary>
        internal const byte InPass = 3;

        /// <summary>Where the entry is kept: in a group of devices on one clock (<see cref="Group"/>).</summary>
        internal const byte InGroup = 4;

        private const int FractionBits = 32;
        private const ulong FractionOne = 1UL << FractionBits;

        // A due time past this many whole ticks is "until woken": no machine runs that long.
        private const long FarFutureTick = long.MaxValue / 4;

        private readonly DeviceScheduler _owner;

        // The exact due time of the next firing, as a whole tick count plus a 32-bit fraction,
        // kept apart so the whole part is a plain 64-bit tick count (no overflow at any clock).
        private long _dueWhole;
        private uint _dueFraction;

        // Sleep state: the first skipped clock's exact due time, the clocks the next firing
        // stands for beyond its own, and whether the sleep lasts until a wake.
        private bool _sleeping;
        private bool _untilWoken;
        private long _sleepStartWhole;
        private uint _sleepStartFraction;
        private long _owed;

        // NextTick, worked out each time the due time or the sleep changes. The scheduler reads it
        // for every entry on every pass, which with a device due on every tick (a busy 3705) is
        // every tick; a stored value is one load there, where working it out was three tests.
        private long _nextTick;

        // Set when the entry leaves the scheduler (unregistered or replaced): a wake from the
        // device then reaches nothing.
        private bool _removed;

        // 1 while a host wake is queued and not yet taken, so a burst of host work queues the
        // device once.
        private int _hostWakeQueued;

        /// <summary>
        /// Create a new tick-scheduled device wrapper. <see cref="NextTick"/> is
        /// initialised to one interval so the device fires for the first time after one
        /// interval has elapsed.
        /// </summary>
        /// <param name="owner">The scheduler the entry belongs to; a wake goes to it.</param>
        /// <param name="device">The wrapped device.</param>
        /// <param name="tickInterval">Scheduler ticks between executions; may be fractional, never below 1.</param>
        /// <param name="sourceFrequency">Original frequency requested (for debug display).</param>
        /// <param name="name">Human-readable name (for debug display).</param>
        public TickScheduledDevice(DeviceScheduler owner, ISchedulableDevice device, double tickInterval, double sourceFrequency, string name)
        {
            _owner = owner;
            Device = device;
            ClockCall = device.Clock;
            Wakeable = device as IWakeableDevice;
            RunBehind = device as IRunBehindDevice;
            SourceFrequency = sourceFrequency;
            Name = name;
            SetInterval(tickInterval);
            ResetSchedule();
        }

        /// <summary>
        /// The device to be scheduled
        /// </summary>
        public ISchedulableDevice Device { get; }

        /// <summary>
        /// The device's clock, called by the scheduler. A delegate, as a call through the interface
        /// has to look up the class each time when devices of many classes are called from one place.
        /// </summary>
        public DeviceClock ClockCall { get; }

        /// <summary>
        /// The group the entry fires with, or null when it is scheduled by itself.
        /// </summary>
        public ClockGroup? Group { get; set; }

        /// <summary>
        /// The whole-tick part of the exact due time.
        /// </summary>
        public long DueWhole => _dueWhole;

        /// <summary>
        /// The fractional part of the exact due time, in units of 2^-32 tick.
        /// </summary>
        public uint DueFraction => _dueFraction;

        /// <summary>
        /// The device as a sleeping device, or null when it is clocked on every interval.
        /// </summary>
        public IWakeableDevice? Wakeable { get; }

        /// <summary>
        /// The device as one that may run behind the machine, or null.
        /// </summary>
        public IRunBehindDevice? RunBehind { get; }

        /// <summary>
        /// Clocks the device may sleep for when it says its next clock has work: the machine's
        /// run-behind time, no more than the device allows, in the device's clocks. 0 = exact.
        /// </summary>
        public long RunBehindClocks { get; set; }

        /// <summary>
        /// Which of the scheduler's queues holds the entry (<see cref="InNoQueue"/>,
        /// <see cref="InHeap"/>, <see cref="InNextTick"/>, <see cref="InPass"/>).
        /// </summary>
        public byte Queue { get; set; }

        /// <summary>
        /// The entry's place in the scheduler's heap while <see cref="Queue"/> is <see cref="InHeap"/>.
        /// </summary>
        public int HeapIndex { get; set; }

        /// <summary>
        /// Gets a value indicating whether the entry has left the scheduler.
        /// </summary>
        public bool Removed => _removed;

        /// <summary>
        /// Scheduler ticks between device executions, rounded to a whole number for display;
        /// the scheduling itself uses the exact fraction.
        /// </summary>
        public int TickInterval { get; private set; }

        /// <summary>
        /// The whole-tick part of the exact interval.
        /// </summary>
        public long IntervalWhole { get; private set; }

        /// <summary>
        /// The fractional part of the exact interval, in units of 2^-32 tick.
        /// </summary>
        public uint IntervalFraction { get; private set; }

        /// <summary>
        /// The exact interval in scheduler ticks (at least 1): one of the device's clocks.
        /// </summary>
        public double ExactInterval => IntervalWhole + IntervalFraction / (double)FractionOne;

        /// <summary>
        /// Next CPU tick when this device should execute: the first whole tick at or after the
        /// exact due time, or <see cref="long.MaxValue"/> while it sleeps until woken.
        /// MUST be 64-bit: it is compared against the free-running
        /// <see cref="DeviceScheduler.CurrentTick"/>, which at multi-MHz clocks would
        /// overflow a 32-bit counter in minutes (a 6 MHz AT wraps int.MaxValue in ~6
        /// minutes, freezing every scheduled device). A long lasts ~48,000 years.
        /// </summary>
        public long NextTick => _nextTick;

        /// <summary>
        /// Original frequency requested for this device (for debugging/display)
        /// </summary>
        public double SourceFrequency { get; set; }

        /// <summary>
        /// Human-readable name for this device (for debugging/display)
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// The entry's place in the scheduler's list, the order devices due on the same tick are
        /// clocked in.
        /// </summary>
        public int Position { get; set; }

        /// <summary>
        /// Change the interval (the scheduler's clock changed). Anything below one tick is
        /// one tick: a device cannot fire more than once per tick.
        /// </summary>
        /// <param name="tickInterval">Scheduler ticks between executions, fractional allowed.</param>
        public void SetInterval(double tickInterval)
        {
            if (tickInterval < 1.0) tickInterval = 1.0;
            double whole = System.Math.Floor(tickInterval);
            IntervalWhole = (long)whole;
            IntervalFraction = (uint)System.Math.Round((tickInterval - whole) * FractionOne);
            int rounded = (int)System.Math.Round(tickInterval);
            TickInterval = rounded < 1 ? 1 : rounded;
        }

        /// <summary>
        /// Put the first firing one interval from tick zero (scheduler reset).
        /// </summary>
        public void ResetSchedule()
        {
            _dueWhole = IntervalWhole;
            _dueFraction = IntervalFraction;
            _sleeping = false;
            _untilWoken = false;
            _owed = 0;
            UpdateNextTick();
        }

        /// <summary>
        /// Whether this entry and another fire on the same ticks from now on.
        /// </summary>
        /// <param name="other">The other entry.</param>
        /// <returns>True when interval and due time are the same, to the fraction.</returns>
        public bool SameClock(TickScheduledDevice other)
            => IntervalWhole == other.IntervalWhole && IntervalFraction == other.IntervalFraction
                && _dueWhole == other._dueWhole && _dueFraction == other._dueFraction;

        /// <summary>
        /// Sets the exact due time (the end of a group).
        /// </summary>
        /// <param name="whole">The whole ticks.</param>
        /// <param name="fraction">The fraction, in units of 2^-32 tick.</param>
        public void SetDue(long whole, uint fraction)
        {
            _dueWhole = whole;
            _dueFraction = fraction;
            UpdateNextTick();
        }

        /// <summary>
        /// The device fired at <paramref name="currentTick"/>: move the due time one interval
        /// on from where it was due, so the fraction carries over and the average rate stays
        /// exact. Should the due time have fallen behind the clock (a long batch), it is
        /// brought forward to the next tick rather than firing in a burst.
        /// </summary>
        /// <param name="currentTick">The scheduler tick the device fired on.</param>
        public void Advance(long currentTick)
        {
            _dueWhole += IntervalWhole;
            ulong fraction = (ulong)_dueFraction + IntervalFraction;
            if (fraction >= FractionOne)
            {
                fraction -= FractionOne;
                _dueWhole++;
            }
            _dueFraction = (uint)fraction;
            UpdateNextTick();
            if (_nextTick <= currentTick)
            {
                _dueWhole = currentTick + 1;
                _dueFraction = 0;
                UpdateNextTick();
            }
        }

        /// <summary>
        /// The clocks the firing about to happen stands for: 1, plus the clocks a sleep skipped.
        /// Ends the sleep.
        /// </summary>
        /// <returns>
        /// The clock count for <see cref="SchedulerTick.Clocks"/>.
        /// </returns>
        public long TakeClocks()
        {
            long clocks = 1 + _owed;
            _owed = 0;
            _sleeping = false;
            _untilWoken = false;
            UpdateNextTick();
            return clocks;
        }

        /// <summary>
        /// Skip the device's next <paramref name="clocks"/> clocks, starting at the one now due
        /// (call after <see cref="Advance"/>). <see cref="IWakeableDevice.NoWorkUntilWoken"/>, or
        /// a sleep that ends past any time a machine runs, sleeps until woken.
        /// </summary>
        /// <param name="clocks">The clocks to skip, at least 1.</param>
        public void Sleep(long clocks)
        {
            _sleeping = true;
            _sleepStartWhole = _dueWhole;
            _sleepStartFraction = _dueFraction;
            _owed = 0;
            _untilWoken = clocks == IWakeableDevice.NoWorkUntilWoken;
            if (_untilWoken)
            {
                UpdateNextTick();
                return;
            }

            UInt128 end = Exact(_dueWhole, _dueFraction) + (UInt128)(ulong)clocks * IntervalExact();
            if ((end >> FractionBits) > (UInt128)(ulong)FarFutureTick)
            {
                _untilWoken = true;
                UpdateNextTick();
                return;
            }
            SetDue(end);
            _owed = clocks;
        }

        /// <summary>
        /// A wake at <paramref name="tick"/>: the skipped clocks whose due time has been reached
        /// are handed over, and the device is due again on its next clock.
        /// </summary>
        /// <param name="tick">The scheduler's tick now.</param>
        /// <returns>
        /// The clocks that passed while the device slept, for the catch-up call; 0 when the
        /// device was awake or no skipped clock has come yet.
        /// </returns>
        public long WakeAt(long tick)
        {
            if (!_sleeping) return 0;
            _sleeping = false;
            _untilWoken = false;
            _owed = 0;
            UpdateNextTick();

            UInt128 start = Exact(_sleepStartWhole, _sleepStartFraction);
            UInt128 now = (UInt128)(ulong)tick << FractionBits;
            if (start > now)
            {
                // Not one skipped clock has come: the first of them is the next firing.
                SetDue(start);
                return 0;
            }
            UInt128 interval = IntervalExact();
            UInt128 passed = (now - start) / interval + 1;
            SetDue(start + passed * interval);
            return (long)passed;
        }

        /// <summary>
        /// The <see cref="DeviceWake"/> handed to the device: the owning scheduler hands over the
        /// clocks it slept through and fires it again on its next clock.
        /// </summary>
        public void Wake()
        {
            if (!_removed) _owner.WakeEntry(this);
        }

        /// <summary>
        /// The host wake handed to the device (<see cref="IWakeableDevice.AttachHostWake"/>): any
        /// thread. Queues the entry with the owning scheduler once and rings the machine's bell.
        /// </summary>
        public void HostWake()
        {
            if (System.Threading.Interlocked.Exchange(ref _hostWakeQueued, 1) == 0) _owner.QueueHostWake(this);
        }

        /// <summary>
        /// The queued host wake reaches the machine thread: clear the mark, then wake the device.
        /// The mark is cleared first, so host work queued while the device is being woken queues
        /// it again rather than being missed.
        /// </summary>
        public void TakeHostWake()
        {
            System.Threading.Volatile.Write(ref _hostWakeQueued, 0);
            Wake();
        }

        /// <summary>
        /// The entry has left the scheduler; a later wake from the device does nothing.
        /// </summary>
        public void MarkRemoved() => _removed = true;

        private static UInt128 Exact(long whole, uint fraction) => ((UInt128)(ulong)whole << FractionBits) | fraction;

        private UInt128 IntervalExact() => Exact(IntervalWhole, IntervalFraction);

        private void SetDue(UInt128 exact)
        {
            SetDue((long)(ulong)(exact >> FractionBits), (uint)(ulong)(exact & (FractionOne - 1)));
        }

        // The first whole tick at or after the exact due time, or long.MaxValue while the device
        // sleeps until woken. Called after every change of _dueWhole, _dueFraction or _untilWoken.
        private void UpdateNextTick() => _nextTick = _untilWoken ? long.MaxValue : _dueFraction == 0 ? _dueWhole : _dueWhole + 1;
    }
}
