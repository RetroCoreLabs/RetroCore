//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    // The operator panel's LOAD button, for the machine's boot command.
    public partial class CpuND100
    {
        /// <summary>
        /// Sets the automatic load switch to a load code and presses the LOAD button. The load
        /// itself is done while the machine runs: the CPU gives the card the read, waits for it
        /// and starts the program at address 0.
        /// </summary>
        /// <param name="loadCode">
        /// The card's I/O address, with bit 13 set for a disk (for example 21540 octal, the first
        /// SMD disk card).
        /// </param>
        public void PressLoad(ushort loadCode)
        {
            // The button works on a stopped CPU only.
            regs.runState = Registers.STATE.STOP;
            opcom.ALD = loadCode;
            opcom.PressLoad();
        }
    }
}
