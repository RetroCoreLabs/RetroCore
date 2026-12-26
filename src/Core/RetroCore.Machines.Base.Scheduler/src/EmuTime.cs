//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// High-precision emulated time representation in nanoseconds.
    /// Immutable struct for zero-allocation time arithmetic.
    ///
    /// Range: long.MaxValue nanoseconds = ~292 years
    /// Precision: 1 nanosecond (1 GHz accuracy)
    /// </summary>
    public readonly struct EmuTime : IEquatable<EmuTime>, IComparable<EmuTime>
    {
        /// <summary>
        /// Time in nanoseconds since emulation start (or last resync)
        /// </summary>
        public readonly long Nanoseconds;

        /// <summary>
        /// Nanoseconds per second (1 billion)
        /// </summary>
        public const long NanosecondsPerSecond = 1_000_000_000L;

        /// <summary>
        /// Nanoseconds per millisecond (1 million)
        /// </summary>
        public const long NanosecondsPerMillisecond = 1_000_000L;

        /// <summary>
        /// Nanoseconds per microsecond (1 thousand)
        /// </summary>
        public const long NanosecondsPerMicrosecond = 1_000L;

        /// <summary>
        /// Zero time (emulation start)
        /// </summary>
        public static readonly EmuTime Zero = new EmuTime(0);

        /// <summary>
        /// Maximum representable time
        /// </summary>
        public static readonly EmuTime MaxValue = new EmuTime(long.MaxValue);

        /// <summary>
        /// Create a new <see cref="EmuTime"/> from an absolute nanosecond count.
        /// </summary>
        /// <param name="nanoseconds">Time in nanoseconds since emulation start.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public EmuTime(long nanoseconds)
        {
            Nanoseconds = nanoseconds;
        }

        /// <summary>
        /// Create EmuTime from nanoseconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromNanoseconds(long nanoseconds)
        {
            return new EmuTime(nanoseconds);
        }

        /// <summary>
        /// Create EmuTime from microseconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromMicroseconds(double microseconds)
        {
            return new EmuTime((long)(microseconds * NanosecondsPerMicrosecond));
        }

        /// <summary>
        /// Create EmuTime from milliseconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromMilliseconds(double milliseconds)
        {
            return new EmuTime((long)(milliseconds * NanosecondsPerMillisecond));
        }

        /// <summary>
        /// Create EmuTime from seconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromSeconds(double seconds)
        {
            return new EmuTime((long)(seconds * NanosecondsPerSecond));
        }

        /// <summary>
        /// Create EmuTime from CPU ticks at given frequency.
        /// Example: FromTicks(1000, 4_770_000) for 1000 cycles at 4.77MHz
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromTicks(long ticks, double cpuFrequencyHz)
        {
            if (cpuFrequencyHz <= 0)
                return Zero;
            return new EmuTime((long)((ticks * NanosecondsPerSecond) / cpuFrequencyHz));
        }

        /// <summary>
        /// Create EmuTime representing one period at given frequency (Hz).
        /// Example: FromFrequencyHz(50) returns 20ms (one PAL frame)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime FromFrequencyHz(double frequencyHz)
        {
            if (frequencyHz <= 0)
                return Zero;
            return new EmuTime((long)(NanosecondsPerSecond / frequencyHz));
        }

        /// <summary>
        /// Calculate nanoseconds per tick for a given CPU frequency.
        /// Pre-calculate this for hot path to avoid division.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long NanosecondsPerTick(double cpuFrequencyHz)
        {
            if (cpuFrequencyHz <= 0)
                return 0;
            return (long)(NanosecondsPerSecond / cpuFrequencyHz);
        }

        /// <summary>
        /// Convert to seconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double ToSeconds()
        {
            return Nanoseconds / (double)NanosecondsPerSecond;
        }

        /// <summary>
        /// Convert to milliseconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double ToMilliseconds()
        {
            return Nanoseconds / (double)NanosecondsPerMillisecond;
        }

        /// <summary>
        /// Convert to microseconds
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double ToMicroseconds()
        {
            return Nanoseconds / (double)NanosecondsPerMicrosecond;
        }

        /// <summary>
        /// Convert to CPU ticks at given frequency
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long ToTicks(double cpuFrequencyHz)
        {
            if (cpuFrequencyHz <= 0)
                return 0;
            return (long)((Nanoseconds * cpuFrequencyHz) / NanosecondsPerSecond);
        }

        /// <summary>Sum of two emulated times.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime operator +(EmuTime a, EmuTime b)
        {
            return new EmuTime(a.Nanoseconds + b.Nanoseconds);
        }

        /// <summary>Difference between two emulated times.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime operator -(EmuTime a, EmuTime b)
        {
            return new EmuTime(a.Nanoseconds - b.Nanoseconds);
        }

        /// <summary>Scale an emulated time by an integer factor.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime operator *(EmuTime a, long multiplier)
        {
            return new EmuTime(a.Nanoseconds * multiplier);
        }

        /// <summary>Divide an emulated time by an integer divisor.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EmuTime operator /(EmuTime a, long divisor)
        {
            return new EmuTime(a.Nanoseconds / divisor);
        }

        /// <summary>True when <paramref name="a"/> is strictly earlier than <paramref name="b"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator <(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds < b.Nanoseconds;
        }

        /// <summary>True when <paramref name="a"/> is strictly later than <paramref name="b"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator >(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds > b.Nanoseconds;
        }

        /// <summary>True when <paramref name="a"/> is earlier than or equal to <paramref name="b"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator <=(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds <= b.Nanoseconds;
        }

        /// <summary>True when <paramref name="a"/> is later than or equal to <paramref name="b"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator >=(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds >= b.Nanoseconds;
        }

        /// <summary>True when both emulated times represent the same instant.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds == b.Nanoseconds;
        }

        /// <summary>True when the two emulated times represent different instants.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(EmuTime a, EmuTime b)
        {
            return a.Nanoseconds != b.Nanoseconds;
        }

        #region IEquatable / IComparable

        /// <summary>Strongly-typed equality check against another <see cref="EmuTime"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(EmuTime other)
        {
            return Nanoseconds == other.Nanoseconds;
        }

        /// <summary>Object-based equality check; returns <see langword="false"/> for non-<see cref="EmuTime"/> values.</summary>
        public override bool Equals(object? obj)
        {
            return obj is EmuTime other && Equals(other);
        }

        /// <summary>Hash code derived from <see cref="Nanoseconds"/>.</summary>
        public override int GetHashCode()
        {
            return Nanoseconds.GetHashCode();
        }

        /// <summary>Order by nanosecond count; negative when this is earlier, zero when equal, positive when later.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CompareTo(EmuTime other)
        {
            return Nanoseconds.CompareTo(other.Nanoseconds);
        }

        #endregion

        /// <summary>Human-readable representation auto-scaled to seconds / ms / us / ns.</summary>
        public override string ToString()
        {
            if (Nanoseconds >= NanosecondsPerSecond)
                return $"{ToSeconds():F6}s";
            if (Nanoseconds >= NanosecondsPerMillisecond)
                return $"{ToMilliseconds():F3}ms";
            if (Nanoseconds >= NanosecondsPerMicrosecond)
                return $"{ToMicroseconds():F3}us";
            return $"{Nanoseconds}ns";
        }
    }
}
