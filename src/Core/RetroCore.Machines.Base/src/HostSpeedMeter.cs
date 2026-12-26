//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// How fast a machine that runs at host speed (<see cref="MachineBase.RunsAtHostSpeed"/>)
    /// executes while it executes, and how much of real time that is. Instructions per real second
    /// alone say nothing for such a machine: they are low when the guest waits and when the
    /// emulator is slow.
    /// </summary>
    /// <remarks>The machine's thread counts; any thread reads.</remarks>
    public sealed class HostSpeedMeter
    {
        /// <summary>How long one reading covers, in milliseconds.</summary>
        private const int WindowMilliseconds = 500;

        /// <summary>A reading older than this is gone (the machine is paused or off), in milliseconds.</summary>
        private const int StaleMilliseconds = 1500;

        /// <summary>Host clock at the start of the window; 0 = no window yet.</summary>
        private long _windowStart;

        /// <summary>The instruction count at the start of the window.</summary>
        private long _windowInstructions;

        /// <summary>Host ticks executed in the window.</summary>
        private long _windowBusy;

        /// <summary>Host clock at the last reading.</summary>
        private long _readAt;

        /// <summary>The last reading's instructions per second while executing.</summary>
        private double _busyRate;

        /// <summary>The last reading's share of real time executing, 0 to 1.</summary>
        private double _busyShare;

        /// <summary>Total host ticks executing.</summary>
        private long _busyTicks;

        /// <summary>Total host ticks waiting.</summary>
        private long _waitTicks;

        /// <summary>Gets a value indicating whether there is a reading of the last second and a half.</summary>
        public bool HasReading
        {
            get
            {
                long at = Volatile.Read(ref _readAt);
                return at != 0 && Stopwatch.GetTimestamp() - at < Stopwatch.Frequency * StaleMilliseconds / 1000;
            }
        }

        /// <summary>Gets the instructions per second of the time spent executing; 0 when none was.</summary>
        public double BusyInstructionsPerSecond => Volatile.Read(ref _busyRate);

        /// <summary>Gets the share of real time spent executing, 0 to 1.</summary>
        public double BusyShare => Volatile.Read(ref _busyShare);

        /// <summary>Gets the seconds spent executing since the machine was made.</summary>
        public double BusySeconds => (double)Volatile.Read(ref _busyTicks) / Stopwatch.Frequency;

        /// <summary>Gets the seconds spent waiting (asleep) since the machine was made.</summary>
        public double WaitSeconds => (double)Volatile.Read(ref _waitTicks) / Stopwatch.Frequency;

        /// <summary>A slice has ended.</summary>
        /// <param name="startedAt">Host clock when it began.</param>
        /// <param name="waited">Host ticks of it spent waiting.</param>
        /// <param name="instructions">The CPU's count of all instructions executed.</param>
        public void SliceEnded(long startedAt, long waited, long instructions)
        {
            long now = Stopwatch.GetTimestamp();
            long busy = now - startedAt - waited;
            Volatile.Write(ref _busyTicks, _busyTicks + busy);
            Volatile.Write(ref _waitTicks, _waitTicks + waited);
            if (_windowStart == 0 || instructions < _windowInstructions || startedAt - _windowStart > Stopwatch.Frequency * StaleMilliseconds / 1000)
            {
                // The first slice, a counter that was reset, or a pause.
                _windowStart = now;
                _windowInstructions = instructions;
                _windowBusy = 0;
                return;
            }

            _windowBusy += busy;
            long window = now - _windowStart;
            if (window < Stopwatch.Frequency * WindowMilliseconds / 1000) return;
            Volatile.Write(ref _busyRate, _windowBusy > 0 ? (double)(instructions - _windowInstructions) * Stopwatch.Frequency / _windowBusy : 0.0);
            Volatile.Write(ref _busyShare, Math.Min(1.0, (double)_windowBusy / window));
            Volatile.Write(ref _readAt, now);
            _windowStart = now;
            _windowInstructions = instructions;
            _windowBusy = 0;
        }

        /// <summary>The reading in words, for every host's status line.</summary>
        /// <returns>For example <c>52.3 MIPS when busy, 12 % busy</c>.</returns>
        public string Describe()
        {
            if (!HasReading) return "not measured yet";
            return (BusyInstructionsPerSecond / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + " MIPS when busy, "
                + (BusyShare * 100.0).ToString("0", CultureInfo.InvariantCulture) + " % busy";
        }
    }
}
