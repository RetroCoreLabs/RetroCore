//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.ZXSpectrum.Joystick
{
    /// <summary>
    /// The register of a Kempston joystick.
    /// </summary>
    /// <remarks>
    /// World of Spectrum, peripherals reference, Kempston joystick interface.
    /// </remarks>
    public enum KempstonRegister
    {
        /// <summary>
        /// Joystick, port $1F: 1 = pushed.
        /// </summary>
        [Description("Joystick, port $1F: 1 = pushed")]
        [ChipRegisterBits(typeof(KempstonBits), Access = RegisterAccess.ReadOnly)]
        Joystick = 0x00,
    }

    /// <summary>
    /// Port $1F.
    /// </summary>
    [Flags]
    public enum KempstonBits : byte
    {
        /// <summary>
        /// Right.
        /// </summary>
        [Description("Right")]
        Right = 1 << 0,

        /// <summary>
        /// Left.
        /// </summary>
        [Description("Left")]
        Left = 1 << 1,

        /// <summary>
        /// Down.
        /// </summary>
        [Description("Down")]
        Down = 1 << 2,

        /// <summary>
        /// Up.
        /// </summary>
        [Description("Up")]
        Up = 1 << 3,

        /// <summary>
        /// Fire.
        /// </summary>
        [Description("Fire")]
        Fire = 1 << 4,
    }
}
