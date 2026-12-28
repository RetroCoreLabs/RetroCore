//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// The clocks of the Apple I board. "The entire system timing, including the microprocessor clock and all
    /// video signals, originates in a single crystal oscillator" (Apple-1 Operation Manual, 1976, introduction).
    /// </summary>
    public static class AppleIClock
    {
        /// <summary>
        /// The clock of the board, 1.023 MHz in the manual's specifications: the crystal divided by 14.
        /// </summary>
        /// <remarks>
        /// The manual's line rate of 15,734 Hz is this clock divided by the 65 cycles of a line.
        /// </remarks>
        public const double BoardHz = 14_318_180.0 / 14;

        /// <summary>
        /// The CPU's cycles in a second, 959,790; the manual's "effective cycle frequency" of 0.960 MHz.
        /// </summary>
        /// <remarks>
        /// "Four out of every 65 clock cycles is dedicated to memory refresh" (section III), and the CPU stands
        /// still in them. The machine gives every CPU cycle the mean length.
        /// </remarks>
        public const double CpuHz = BoardHz * 61 / 65;

        /// <summary>
        /// Pictures in a second, 60.05 in the specifications: 262 lines of 65 cycles of the board.
        /// </summary>
        public const double PictureHz = BoardHz / (65 * 262);
    }
}
