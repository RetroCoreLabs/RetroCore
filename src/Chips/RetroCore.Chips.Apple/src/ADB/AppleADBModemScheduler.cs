//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Returns the ADB transceiver that is live right now.
    /// </summary>
    /// <remarks>
    /// A machine may swap its transceiver at run time (the HLE model for the real 342S0440-B
    /// firmware once the image is found), so the scheduler asks for it on every tick instead of
    /// holding one instance that would go stale after the swap.
    /// </remarks>
    /// <returns>
    /// The transceiver to advance.
    /// </returns>
    public delegate AppleADBModem AdbModemAccessor();

    /// <summary>
    /// Scheduler glue that advances a Macintosh ADB transceiver by the real number of host
    /// cycles elapsed since its previous firing.
    /// </summary>
    /// <remarks>
    /// The transceiver integrates the elapsed delta itself (the HLE model clocks its bus by it, the
    /// firmware model converts it to PIC instructions), so the rate the firmware runs at does not
    /// depend on how often this shim fires. Register it at the PIC's own rate of instruction cycles,
    /// <see cref="AppleADBModemPic.InstructionCycleHz"/> (459 kHz: 3.672 MHz divided by eight), and each
    /// firing advances the firmware by about one cycle, as the real chip goes.
    /// </remarks>
    public sealed class AppleADBModemScheduler : ISchedulableDevice, IChipHost
    {
        private readonly AdbModemAccessor _modem;

        // Absolute scheduler tick at the previous firing; the per-firing delta fits an int.
        private long _lastCpuTick;

        /// <summary>
        /// Create the shim.
        /// </summary>
        /// <param name="modem">
        /// Accessor for the live transceiver.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="modem"/> is null.
        /// </exception>
        public AppleADBModemScheduler(AdbModemAccessor modem)
        {
            _modem = modem ?? throw new ArgumentNullException(nameof(modem));
        }

        /// <summary>
        /// The devices behind the transceiver: the keyboard and the mouse, whose registers are on the ADB bus.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _modem().Bus };

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            int elapsed = (int)(tick.CpuTick - _lastCpuTick);
            if (elapsed <= 0) elapsed = 1;
            _lastCpuTick = tick.CpuTick;
            _modem().Clock(elapsed);
        }
    }
}
