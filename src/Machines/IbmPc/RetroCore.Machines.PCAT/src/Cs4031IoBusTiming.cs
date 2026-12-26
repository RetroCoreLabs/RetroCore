//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The I/O bus timing of the 486 board with the Chips and Technologies CS4031 chipset: every
    /// port is an ISA cycle timed by the chipset's registers 05h, 06h and 07h
    /// (<see cref="Cs4031Chipset.IsaIoAccessClocks"/>).
    /// </summary>
    public sealed class Cs4031IoBusTiming : PcAtIoBusTiming
    {
        private readonly Cs4031Chipset _chipset;

        /// <summary>
        /// Time the board's I/O accesses by its chipset.
        /// </summary>
        /// <param name="bus">
        /// The machine's system bus.
        /// </param>
        /// <param name="chipset">
        /// The chipset whose registers set the ISA cycle.
        /// </param>
        public Cs4031IoBusTiming(RetroCore.SystemBus.SystemBus bus, Cs4031Chipset chipset)
            : base(bus)
        {
            _chipset = chipset;
        }

        /// <inheritdoc/>
        protected override int BusCycleClocks(int cycles, bool sixteenBit, long startClock)
            => _chipset.IsaIoAccessClocks(cycles, sixteenBit, startClock);
    }
}
