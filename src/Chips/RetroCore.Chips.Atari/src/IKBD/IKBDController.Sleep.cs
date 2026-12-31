//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Atari.IKBD
{
    // Between two scans, samples and bytes the controller only counts, and those clocks are taken in one
    // call. What gives it a byte to send (a command, a key) wakes it first, so the byte starts on the same
    // clock as before. Mouse movement and joystick switches are only looked at in a scan or sample, which
    // is never skipped, so they need no wake.
    public partial class IKBDController : IWakeableDevice
    {
        private DeviceWake? _wake;

        // Monitoring samples on a count of its own; PAUSE OUTPUT and DISABLE JOYSTICKS stop it (see Tick).
        private bool CountsMonitoring => !_paused && InMonitoringMode;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The clocks before the next scan, sample or byte.
        /// </summary>
        /// <returns>
        /// The clocks to skip, 0 when the next clock does more than count.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_resetPending) return Math.Max(0, _resetDelayCycles - 1);

            int clocks = MouseReportTicks - _mouseReportCounter;
            if (CountsMonitoring)
            {
                clocks = Math.Min(clocks, _joystickMode == JoystickMode.Monitoring
                    ? _monitorIntervalTicks - _monitorCounter
                    : FireMonitorSampleTicks - _fireSampleCounter);
            }
            if (_lineTicksLeft > 0) clocks = Math.Min(clocks, _lineTicksLeft);
            else if (_recordBytesLeft > 0 || (!_paused && _recordLengths.Count > 0)) return 0;
            return Math.Max(0, clocks - 1);
        }

        /// <summary>
        /// Runs the controller for all clocks the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many of the controller's clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long left = tick.Clocks;
            while (left > 0)
            {
                int idle = (int)Math.Min(ClocksUntilWork(), left - 1);
                if (idle > 0) SkipClocks(idle);
                Tick();
                left -= idle + 1;
            }
        }

        // Count clocks on which nothing else happens.
        private void SkipClocks(int clocks)
        {
            if (_resetPending)
            {
                _resetDelayCycles -= clocks;
                return;
            }

            if (CountsMonitoring)
            {
                if (_joystickMode == JoystickMode.Monitoring) _monitorCounter += clocks;
                else _fireSampleCounter += clocks;
            }
            _mouseReportCounter += clocks;
            if (_lineTicksLeft > 0) _lineTicksLeft -= clocks;
        }
    }
}
