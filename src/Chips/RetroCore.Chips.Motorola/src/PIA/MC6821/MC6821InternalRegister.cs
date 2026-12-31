//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.PIA.MC6821
{
    /// <summary>
    /// The registers of the MC6821 that share an address with another one.
    /// </summary>
    public enum MC6821InternalRegister
    {
        /// <summary>
        /// Port A: direction of each pin, 1 = output.
        /// </summary>
        [Description("Port A: direction of each pin, 1 = output")]
        DirectionA = 0x00,

        /// <summary>
        /// Port A: the bits last written.
        /// </summary>
        [Description("Port A: the bits last written")]
        OutputA = 0x01,

        /// <summary>
        /// Port B: direction of each pin, 1 = output.
        /// </summary>
        [Description("Port B: direction of each pin, 1 = output")]
        DirectionB = 0x02,

        /// <summary>
        /// Port B: the bits last written.
        /// </summary>
        [Description("Port B: the bits last written")]
        OutputB = 0x03,
    }
}
