//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Buses.NDBus
{
    // The Ethernet II card is a small computer with a crystal of its own. The ND-100 calls the card
    // once for each of its instructions; the card then lets its 68000 run for the time that has
    // passed, and its scheduler gives the chips around the 68000 the clocks of that same time.
    public partial class NDBusEthernetII
    {
        /// <summary>The 68000's clock. Drawing ND-324534, sheet 1: "12CLK is 12,5 MHz", the 50 MHz crystal at 23C divided by 4.</summary>
        /// <remarks>
        /// The manual ND-12.055.1 says 10 MHz, from before the drawing's version G. A real card in an ND-110
        /// prints 12562359 Hz in test 12 of the test program for this card.
        /// </remarks>
        public const int ProcessorHz = 12_500_000;

        /// <summary>The timer chip's clock. Same sheet: "3CLK is 3,125 MHz", on both clock pins of the 68901.</summary>
        internal const double TimerChipHz = ProcessorHz / 4.0;

        /// <summary>The network chip's clock: one bit of the 10 megabit per second cable. Sheet 5: the 40 MHz crystal at 17A.</summary>
        internal const double NetworkChipHz = 10_000_000.0;

        // Calls of Clock in one second.
        private const int CallsPerSecond = NDBusRTC.TicksPer20Ms * 50;

        private readonly DeviceScheduler _cardScheduler = new DeviceScheduler(ProcessorHz);

        // The part of a 68000 clock left over from the calls before, in 1 / CallsPerSecond of a clock.
        private int _clockRest;

        // Clocks the 68000 may still run. Below zero when its last instruction ran past the end of the call.
        private int _clocksToRun;

        /// <summary>Lets the 68000 and the chips of the card run for the time of one call from the ND-100.</summary>
        private void RunCardForOneClock()
        {
            _clockRest += ProcessorHz;
            _clocksToRun += _clockRest / CallsPerSecond;
            _clockRest %= CallsPerSecond;

            while (_clocksToRun > 0)
            {
                int clocks = cpu.ExecuteOne();
                Watch68KPc();

                // The 68000 stands still. The crystal does not: the chips get the rest of the time.
                if (clocks <= 0) clocks = _clocksToRun;

                _cardScheduler.ProcessTicks(clocks);
                _clocksToRun -= clocks;
            }
        }
    }
}
