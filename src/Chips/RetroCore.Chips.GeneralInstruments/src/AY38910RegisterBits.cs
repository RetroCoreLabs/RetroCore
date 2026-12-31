//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// High part of a tone period.
    /// </summary>
    [Flags]
    public enum AY38910CoarseBits : byte
    {
        /// <summary>
        /// Tone period, bits 11 to 8.
        /// </summary>
        [Description("Tone period, bits 11 to 8")]
        Period = 0x0F,
    }

    /// <summary>
    /// Noise period.
    /// </summary>
    [Flags]
    public enum AY38910NoiseBits : byte
    {
        /// <summary>
        /// Noise period, 0 to 31.
        /// </summary>
        [Description("Noise period, 0 to 31")]
        Period = 0x1F,
    }

    /// <summary>
    /// Volume of a channel.
    /// </summary>
    [Flags]
    public enum AY38910AmplitudeBits : byte
    {
        /// <summary>
        /// Volume, 0 to 15.
        /// </summary>
        [Description("Volume, 0 to 15")]
        Level = 0x0F,

        /// <summary>
        /// The envelope sets the volume.
        /// </summary>
        [Description("The envelope sets the volume")]
        Envelope = 1 << 4,
    }
}
