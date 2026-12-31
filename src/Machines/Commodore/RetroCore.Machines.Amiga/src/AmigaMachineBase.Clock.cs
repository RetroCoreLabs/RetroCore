//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.MOS.Rtc.RP5C01A;
using RetroCore.Chips.MOS.Rtc.RTC72421;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga
{
    // The battery clock. It takes the host's time when the power comes on and then counts emulated time, so
    // it stays in step with the machine; what a program sets is kept in the machine's battery file.
    public abstract partial class AmigaMachineBase
    {
        private const string ClockOption = "--clock=";

        private Rtc72421TimeSource _hostTime = HostTime;
        private DateTime _powerOnTime;

        internal RTC72421 BatteryClock => _board.Clock.Chip;

        // Another clock than the host's, for tests. Used from the next power-on.
        internal void SetHostTime(Rtc72421TimeSource hostTime) => _hostTime = hostTime;

        private static DateTime HostTime() => DateTime.Now;

        internal RP5C01A? RicohClock => _board.Ricoh?.Chip;

        // The clock on the board of the Amiga 4000, always there.
        private void ConnectRicohClock(RP5C01A clock)
        {
            PowerOnClock();
            clock.SetTimeSource(MachineTime);
            RegisterNonVolatileMemory(clock);
            LoadNonVolatileMemory();
        }

        private void ConnectClock()
        {
            PowerOnClock();
            // A new clock counts 24 hours. (Our choice: what a real one holds when new is not known.)
            _board.Clock.Chip.SetTimeSource(MachineTime);
            _board.Clock.Chip.Write(RTC72421.RegControlF, RTC72421.Hours24Bit);
            _board.Clock.Chip.ClearNvramDirty();
            RegisterNonVolatileMemory(_board.Clock.Chip);
            LoadNonVolatileMemory();
        }

        // The scheduler's time starts again at zero with the power.
        private void PowerOnClock() => _powerOnTime = _hostTime();

        private DateTime MachineTime() =>
            _powerOnTime.AddTicks((long)(DeviceScheduler!.CurrentTick * (TimeSpan.TicksPerSecond / DeviceScheduler.CpuClockSpeed)));

        // True when the option was for this part and the machine must start again.
        private bool TakeClockOption(string option)
        {
            if (!option.StartsWith(ClockOption, StringComparison.Ordinal)) return false;
            string value = option.Substring(ClockOption.Length).Trim();
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--clock must be on or off, not " + value, nameof(option));
            _board.Clock.IsEnabled = on;
            return true;
        }
    }
}
