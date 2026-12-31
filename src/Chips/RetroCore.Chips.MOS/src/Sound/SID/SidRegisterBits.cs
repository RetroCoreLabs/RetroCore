//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The high byte of the pulse width: 4 bits.
    /// </summary>
    [Flags]
    public enum SidPulseHighBits : byte
    {
        /// <summary>
        /// Pulse width, bits 11 to 8.
        /// </summary>
        [Description("Pulse width, bits 11 to 8")]
        PulseWidthHigh = 0x0F,
    }

    /// <summary>
    /// Fields of an attack and decay register.
    /// </summary>
    [Flags]
    public enum AttackDecayBits : byte
    {
        /// <summary>
        /// Decay rate, 0 = 6 ms to 15 = 24 s.
        /// </summary>
        [Description("Decay rate, 0 = 6 ms to 15 = 24 s")]
        Decay = 0x0F,

        /// <summary>
        /// Attack rate, 0 = 2 ms to 15 = 8 s.
        /// </summary>
        [Description("Attack rate, 0 = 2 ms to 15 = 8 s")]
        Attack = 0xF0,
    }

    /// <summary>
    /// Fields of a sustain and release register.
    /// </summary>
    [Flags]
    public enum SustainReleaseBits : byte
    {
        /// <summary>
        /// Release rate, 0 = 6 ms to 15 = 24 s.
        /// </summary>
        [Description("Release rate, 0 = 6 ms to 15 = 24 s")]
        Release = 0x0F,

        /// <summary>
        /// Sustain level, 0 to 15.
        /// </summary>
        [Description("Sustain level, 0 to 15")]
        Sustain = 0xF0,
    }

    /// <summary>
    /// The low byte of the filter cutoff: 3 bits.
    /// </summary>
    [Flags]
    public enum SidCutoffLowBits : byte
    {
        /// <summary>
        /// Filter cutoff, bits 2 to 0.
        /// </summary>
        [Description("Filter cutoff, bits 2 to 0")]
        CutoffLow = 0x07,
    }
}
