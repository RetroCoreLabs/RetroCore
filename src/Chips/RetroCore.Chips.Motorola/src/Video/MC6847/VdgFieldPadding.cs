//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    /// <summary>
    /// How the board around an <see cref="MC6847VDG"/> makes a European field of 312 lines out of the
    /// chip's 262.
    /// </summary>
    /// <remarks>
    /// The European Dragons add 25 lines at two places in each field: 24 lines after FS falls, and when
    /// FS rises. Source: https://www.6809.org.uk/dragon/hardware.shtml, the section on the VDG.
    /// </remarks>
    public enum VdgFieldPadding
    {
        /// <summary>No lines are added: the American machines.</summary>
        None,

        /// <summary>The line syncs go on through the added lines: the Dragon 32.</summary>
        LinesWithSync,

        /// <summary>The chip's clock is stopped for the added lines, so it sends no line syncs: the Dragon 64.</summary>
        ClockStopped,
    }
}
