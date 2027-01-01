//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.MOS6502;

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// The clock of the freeze button: the button's logic looks at the R/W pin of the processor in every
    /// clock, from a press until the freeze. The rest of the time it sleeps and costs nothing.
    /// </summary>
    /// <remarks>
    /// It is a part on the scheduler like the chips, placed after them, so it sees the pin of the access the
    /// processor has just reported and runs before that access is made.
    /// </remarks>
    internal sealed class C64FreezeButtonClock : IWakeableDevice
    {
        private readonly C64Cartridge _cartridge;
        private DeviceWake? _wakeFromAnyThread;

        /// <summary>
        /// Makes the clock of a cartridge port's freeze button.
        /// </summary>
        /// <param name="cartridge">
        /// The cartridge port with the button.
        /// </param>
        internal C64FreezeButtonClock(C64Cartridge cartridge)
        {
            _cartridge = cartridge;
        }

        /// <summary>
        /// Gets or sets the processor whose R/W pin the button's logic is wired to. Set once the board has
        /// its processor.
        /// </summary>
        internal CpuMOS6502? Processor { get; set; }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            // Clocks slept through had nothing to count, so a call stands for one clock, whatever it says.
            if (Processor != null && _cartridge.FreezeButton.NeedsClock)
            {
                _cartridge.ClockFreezeButton(Processor.IsBusWrite);
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
        }

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake)
        {
            _wakeFromAnyThread = hostWake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            return _cartridge.FreezeButton.NeedsClock ? 0 : IWakeableDevice.NoWorkUntilWoken;
        }

        /// <summary>
        /// The button went down: the clock is needed from now on. Any thread may call this.
        /// </summary>
        internal void ButtonPressed()
        {
            _wakeFromAnyThread?.Invoke();
        }
    }
}
