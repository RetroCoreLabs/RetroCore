//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    // The real-time clock card can follow the clock of this computer (nd100.config.set rtc wall):
    // it then owes the ND-100 one pulse for every 20 ms that pass. While the machine stands still
    // (a break, a break point, a halt, a step that is done) no pulses are owed. The old debugger
    // stopped the card's stopwatch each time it came back to its prompt; here the machine does it
    // when its CPU stops, so it holds for every host and every debugger.
    //
    // The end of Run is NOT such a place: the host programs run a machine in short slices, and the
    // time between two slices counts.
    public partial class ND100Machine
    {
        private CpuND100? _cpuWithClock;
        private bool _clockHeld;

        // Called when the machine gets its CPU, and again when it gets another one.
        private void FollowStopsOfCpu()
        {
            if (_cpuWithClock != null) _cpuWithClock.StopModeChanged -= OnCpuStopModeChanged;
            _cpuWithClock = NDcpu;
            _cpuWithClock.StopModeChanged += OnCpuStopModeChanged;
        }

        private void OnCpuStopModeChanged(StopMode oldMode, StopMode newMode, string reason)
        {
            if (newMode != StopMode.NONE) HoldClock();
        }

        /// <inheritdoc/>
        public override void OnDebuggerStepDone() => HoldClock();

        private void HoldClock()
        {
            _clockHeld = true;
            for (int i = 0; i < _ioDevices.Length; i++)
            {
                if (_ioDevices[i] is NDBusRTC clock) clock.PauseWallClock();
            }
        }

        // Called at the start of Run. A CPU that is still stopped runs nothing, so its clock stays held.
        private void ReleaseClock()
        {
            if (!_clockHeld || NDcpu.StopMode != StopMode.NONE) return;
            _clockHeld = false;
            for (int i = 0; i < _ioDevices.Length; i++)
            {
                if (_ioDevices[i] is NDBusRTC clock) clock.ResumeWallClock();
            }
        }
    }
}
