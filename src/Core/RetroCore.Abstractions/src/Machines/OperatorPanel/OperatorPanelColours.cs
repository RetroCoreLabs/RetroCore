//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// The colour a lit panel lamp shows. Hosts draw these as fixed lamp colours, never theme colours.
    /// </summary>
    public enum OperatorLampColour
    {
        /// <summary>
        /// A warm white, as a clear lens over an incandescent bulb.
        /// </summary>
        WarmWhite,

        /// <summary>
        /// Amber (the System/360 TEST lamp in the public-domain operator-section drawing).
        /// </summary>
        Amber,

        /// <summary>
        /// Red (check and power-fault lamps).
        /// </summary>
        Red,

        /// <summary>
        /// Green (the Tandberg 4580 keyboard's L1-L4, LINE, CAR and ON lamps).
        /// </summary>
        Green,
    }

    /// <summary>
    /// The colour of a key cap on a drawn panel.
    /// </summary>
    public enum OperatorKeyColour
    {
        /// <summary>
        /// Blue-green, most System/360 intervention keys.
        /// </summary>
        BlueGreen,

        /// <summary>
        /// Green (System/360 START).
        /// </summary>
        Green,

        /// <summary>
        /// Red (STOP, INTERRUPT, POWER OFF).
        /// </summary>
        Red,

        /// <summary>
        /// Grey (System/360 POWER ON).
        /// </summary>
        Grey,

        /// <summary>
        /// Cream (blank or spare positions).
        /// </summary>
        Cream,

        /// <summary>
        /// Blue, as the keys of the System/360 Model 50 and some of the Model 65.
        /// </summary>
        Blue,
    }
}
