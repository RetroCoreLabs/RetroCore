//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.FDD.SWIM
{
    /// <summary>
    /// How a Macintosh board turns the floppy controller's two drive-enable outputs into a drive.
    /// </summary>
    public enum SwimDriveSelectBoard
    {
        /// <summary>
        /// 128K, 512K, Plus, IIci: IWM control bit 5 picks the internal (0) or external (1) drive.
        /// </summary>
        IwmControlBit5,

        /// <summary>
        /// Macintosh SE: control bit 5 set enables the external drive; with it clear, the first
        /// enable goes through the board's GLU, where VIA PA4 picks the upper (low) or lower
        /// (high) internal bay.
        /// </summary>
        SePortA4,
    }
}
