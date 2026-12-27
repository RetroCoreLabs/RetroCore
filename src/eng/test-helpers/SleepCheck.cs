//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Runs two of the same chip side by side, one that may sleep and one that may not, for the tests of
// chips that sleep between their clocks. A test project takes it in with a Compile line in its project
// file, and needs a reference to RetroCore.Machines.Base.Scheduler.

#nullable enable

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Testing
{
    /// <summary>
    /// Clocks two of the same chip on the real scheduler: one sleeps when it says it may
    /// (<see cref="IWakeableDevice"/>), the other gets every clock. The test does the same to both and
    /// compares what they show.
    /// </summary>
    internal sealed class SleepCheck
    {
        private readonly DeviceScheduler _sleeping;
        private readonly DeviceScheduler _everyClock;
        private readonly Counted _sleeper;
        private readonly Counted _awake;

        /// <summary>
        /// Puts each chip on a scheduler of its own.
        /// </summary>
        /// <param name="cpuHz">Clock of the scheduler, in Hz.</param>
        /// <param name="chipHz">Clock of the chips, in Hz.</param>
        /// <param name="sleeper">The chip that may sleep.</param>
        /// <param name="awake">The same kind of chip, that gets every clock.</param>
        public SleepCheck(double cpuHz, double chipHz, ISchedulableDevice sleeper, ISchedulableDevice awake)
        {
            _sleeping = new DeviceScheduler(cpuHz);
            _everyClock = new DeviceScheduler(cpuHz);

            // A chip without the sleeping interface is clocked on every clock, and the test sees it in
            // the number of calls.
            _sleeper = sleeper is IWakeableDevice wakeable ? new CountedSleeper(wakeable) : new Counted(sleeper);
            _awake = new Counted(awake);
            _sleeping.RegisterDeviceByFrequency(_sleeper, chipHz, "sleeps");
            _everyClock.RegisterDeviceByFrequency(_awake, chipHz, "every clock");
        }

        /// <summary>How often the chip that may sleep was called.</summary>
        public long SleeperCalls => _sleeper.Calls;

        /// <summary>How often the other one was called: the number of clocks.</summary>
        public long Clocks => _awake.Calls;

        /// <summary>
        /// Lets one clock of the scheduler go by for both.
        /// </summary>
        public void Tick()
        {
            _sleeping.ProcessTick();
            _everyClock.ProcessTick();
        }

        /// <summary>
        /// A chip whose calls are counted. It hides that the chip can sleep.
        /// </summary>
        private class Counted : ISchedulableDevice
        {
            private readonly ISchedulableDevice _chip;

            /// <summary>Wraps a chip.</summary>
            /// <param name="chip">The chip.</param>
            public Counted(ISchedulableDevice chip)
            {
                _chip = chip;
            }

            /// <summary>Calls so far.</summary>
            public long Calls { get; private set; }

            /// <inheritdoc/>
            public void Clock(in SchedulerTick tick)
            {
                Calls++;
                _chip.Clock(in tick);
            }
        }

        /// <summary>
        /// The same for a chip that may sleep.
        /// </summary>
        private sealed class CountedSleeper : Counted, IWakeableDevice
        {
            private readonly IWakeableDevice _chip;

            /// <summary>Wraps a chip.</summary>
            /// <param name="chip">The chip.</param>
            public CountedSleeper(IWakeableDevice chip)
                : base(chip)
            {
                _chip = chip;
            }

            /// <inheritdoc/>
            public void AttachWake(DeviceWake wake, double clockHz)
            {
                _chip.AttachWake(wake, clockHz);
            }

            /// <inheritdoc/>
            public long ClocksUntilWork()
            {
                return _chip.ClocksUntilWork();
            }
        }
    }
}
