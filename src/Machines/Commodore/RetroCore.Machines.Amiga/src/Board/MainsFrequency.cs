//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Amiga.Board
{
    // The power supply of the Amiga 3000 gives a pulse for each period of the mains, 50 in a second in PAL countries. The event
    // counter of CIA-A counts them; on the other models here it counts pictures (amiga-internals, machines/a3000).
    internal sealed class MainsFrequency : ISchedulableDevice
    {
        public const double Hz = 50.0;

        private readonly MainsPeriod _onPeriod;

        public delegate void MainsPeriod();

        public MainsFrequency(MainsPeriod onPeriod)
        {
            _onPeriod = onPeriod;
        }

        public void Clock(in SchedulerTick tick)
        {
            for (int i = 0; i < tick.Clocks; i++) _onPeriod();
        }
    }
}
