//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// instructions-per-second=full: the CPU runs as fast as the host can and machine time is real
    /// time (the scheduler counts microseconds of the host's clock, not instructions).
    /// </summary>
    /// <remarks>
    /// <para>The clocks, the timers and every device already count on the scheduler's time, so they
    /// all keep real time together, and a clock that stands still while the machine is paused still
    /// does (the <c>clock</c> setting is not touched). The host's own full-speed loop runs the
    /// slices (<see cref="RunsAtHostSpeed"/>); it would otherwise make machine time run as far ahead
    /// of real time as the instructions do.</para>
    /// <para>A CPU in the enabled wait state lets the host thread sleep until the next device or
    /// timer event is due, at most <see cref="LongestIdleSleep"/>. Outside work ends the sleep at
    /// once: a byte, a key, a deck or a TN3270 record a host thread hands to a device (the device's
    /// host wake), a stop request, a host command waiting for the machine. Each rings the
    /// scheduler's wake bell (<see cref="HostWakeBell"/>); no device looks for host work on a
    /// clock of its own. The host's timer can wake the thread later than asked (a few hundred
    /// microseconds on Windows), so a timer event can be seen that much late; a device still ends at
    /// its exact machine time. The stopped state and an IPL sleep a millisecond at most.</para>
    /// </remarks>
    public abstract partial class S370MachineBase
    {
        /// <summary>Instructions between two looks at the host's clock: 2-3 microseconds on a fast host.</summary>
        private const int HostTimeBatch = 64;

        /// <summary>A longer time between two slices is a pause, in which machine time stands still.</summary>
        private const int PauseMilliseconds = 250;

        /// <summary>The longest sleep in one go in the stopped state or an IPL, in microseconds.</summary>
        private const int LongestSleep = 1000;

        /// <summary>
        /// The longest sleep in one go in the enabled wait state, in microseconds. Outside work rings
        /// the wake bell and ends it sooner; this bound is for the host's own work between slices
        /// (the panel lamps, print jobs that end after an idle time, the engine's overrun watchdog).
        /// </summary>
        private const int LongestIdleSleep = 100_000;

        /// <summary>Host ticks of this slice spent asleep.</summary>
        private long _sliceWaited;

        /// <summary>True while the CPU runs as fast as the host can.</summary>
        private bool _hostSpeed = true;

        /// <summary>The host clock up to which machine time has been counted; 0 = not counted yet.</summary>
        private long _hostStamp;

        /// <summary>The part of a tick left over by the last count, in host clock units times the tick rate.</summary>
        private long _hostRemainder;

        /// <inheritdoc/>
        public override bool RunsAtHostSpeed => _hostSpeed;

        /// <summary>
        /// Run the CPU until the budget is used or it waits: a wait sleeps and ends the slice.
        /// </summary>
        /// <param name="maxInstructions">Most instructions to run.</param>
        /// <returns>Instructions run.</returns>
        private long RunAtHostSpeed(int maxInstructions)
        {
            long executed = 0;
            while (executed < maxInstructions && !StopRequested)
            {
                CountHostTime();
                _cpu.NoteTick(_machineTime!.Ticks);
                int batch = PanelBatch(Math.Min(HostTimeBatch, maxInstructions - (int)executed));
                executed += _cpu.ExecuteBatch(batch);
                if (_cpu.TakeIdleWait())
                {
                    // The slice ends here, so the host is never kept out for long.
                    WaitForWork();
                    CountHostTime();
                    return executed;
                }

                if (_cpu.StopMode != StopMode.NONE)
                {
                    // The stopped state is an operator state, not a halt (see Run).
                    if (_cpu.Stopped) return executed;
                    LogCpuHalt();
                    EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                    return executed;
                }

                PanelBatchDone(batch);
            }

            return executed;
        }

        /// <summary>
        /// Let real time go by while the CPU executes nothing (an IPL or the stopped state), until
        /// it ends or the budget of microseconds is used.
        /// </summary>
        /// <param name="ipl">True for the IPL, false for the stopped state.</param>
        /// <param name="most">The budget.</param>
        private void RestWhile(bool ipl, int most)
        {
            CountHostTime();
            long spent = 0;
            while (spent < most && !StopRequested && (ipl ? _iplInProgress : _cpu.Stopped && !_iplInProgress))
            {
                long asleep = Stopwatch.GetTimestamp();
                HostSleep.Microseconds(Math.Min(IdleSlots(LongestSleep), LongestSleep));
                _sliceWaited += Stopwatch.GetTimestamp() - asleep;
                spent += CountHostTime();
            }
        }

        /// <summary>
        /// The CPU waits: sleep until the next device or timer event is due, at most
        /// <see cref="LongestIdleSleep"/>, or until the wake bell rings.
        /// </summary>
        private void WaitForWork()
        {
            long now = Stopwatch.GetTimestamp();
            HostWakeBell bell = DeviceScheduler!.Bell;
            long most = Math.Max(1, (long)(DeviceScheduler.CpuClockSpeed * RunSpeedFactor) * LongestIdleSleep / 1_000_000);
            int slots = WaitSlots((int)Math.Min(most, int.MaxValue));

            // A ring since the last sleep (a host wake taken already, a stop request) is not slept
            // through: the slice ends and the host and the machine thread see it.
            if (!bell.IsRung) HostSleep.Microseconds(slots * (long)LongestIdleSleep / most, bell.Handle);
            bell.TakeRung();
            _sliceWaited += Stopwatch.GetTimestamp() - now;
        }

        /// <summary>The load failed: the CPU idles, machine time stands still and the host rests.</summary>
        private void RestAndForgetTime()
        {
            _hostStamp = 0;
            Thread.Sleep(1);
        }

        /// <summary>A slice begins: the time since the last one counts, unless the machine was paused.</summary>
        private void BeginHostTime()
        {
            long now = Stopwatch.GetTimestamp();
            if (_hostStamp == 0 || now - _hostStamp > Stopwatch.Frequency * PauseMilliseconds / 1000) _hostStamp = now;
        }

        /// <summary>Bring machine time up to the host's clock.</summary>
        /// <returns>Ticks (microseconds at 100 % speed) counted.</returns>
        private int CountHostTime()
        {
            long now = Stopwatch.GetTimestamp();
            long units = now - _hostStamp;
            _hostStamp = now;

            // At most a minute at once, far inside 64 bits. The host's speed percentage (100 % is real
            // time) scales time here, as it scales the cycles of any other machine.
            units = Math.Min(units, Stopwatch.Frequency * 60);
            long product = (units * (long)(DefaultInstructionsPerSecond * RunSpeedFactor)) + _hostRemainder;
            int ticks = (int)Math.Min(product / Stopwatch.Frequency, int.MaxValue);
            _hostRemainder = product % Stopwatch.Frequency;
            if (ticks > 0) DeviceScheduler!.ProcessTicks(ticks);
            return ticks;
        }

        /// <summary>The speed setting changed.</summary>
        /// <param name="full">True for full speed.</param>
        private void SetHostSpeed(bool full)
        {
            if (full == _hostSpeed) return;
            _hostSpeed = full;
            _hostStamp = 0;
            _hostRemainder = 0;
        }
    }
}
