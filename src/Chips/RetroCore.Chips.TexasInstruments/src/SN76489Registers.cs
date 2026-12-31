//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.TexasInstruments
{
    /// <summary>
    /// The eight registers of the SN76489, by the number in the write byte. The chip cannot be read; these show what it
    /// holds.
    /// </summary>
    /// <remarks>
    /// No data sheet was found; the layout is the one the chip code decodes.
    /// </remarks>
    public enum SN76489Register
    {
        /// <summary>
        /// Tone 1: period.
        /// </summary>
        [Description("Tone 1: period")]
        [ChipRegisterBits(typeof(SN76489ToneBits))]
        Tone1 = 0x00,

        /// <summary>
        /// Tone 1: how much it is turned down.
        /// </summary>
        [Description("Tone 1: how much it is turned down")]
        [ChipRegisterBits(typeof(SN76489AttenuationBits))]
        Attenuation1 = 0x01,

        /// <summary>
        /// Tone 2: period.
        /// </summary>
        [Description("Tone 2: period")]
        [ChipRegisterBits(typeof(SN76489ToneBits))]
        Tone2 = 0x02,

        /// <summary>
        /// Tone 2: how much it is turned down.
        /// </summary>
        [Description("Tone 2: how much it is turned down")]
        [ChipRegisterBits(typeof(SN76489AttenuationBits))]
        Attenuation2 = 0x03,

        /// <summary>
        /// Tone 3: period.
        /// </summary>
        [Description("Tone 3: period")]
        [ChipRegisterBits(typeof(SN76489ToneBits))]
        Tone3 = 0x04,

        /// <summary>
        /// Tone 3: how much it is turned down.
        /// </summary>
        [Description("Tone 3: how much it is turned down")]
        [ChipRegisterBits(typeof(SN76489AttenuationBits))]
        Attenuation3 = 0x05,

        /// <summary>
        /// Noise: kind and speed.
        /// </summary>
        [Description("Noise: kind and speed")]
        [ChipRegisterBits(typeof(SN76489NoiseBits))]
        NoiseControl = 0x06,

        /// <summary>
        /// Noise: how much it is turned down.
        /// </summary>
        [Description("Noise: how much it is turned down")]
        [ChipRegisterBits(typeof(SN76489AttenuationBits))]
        NoiseAttenuation = 0x07,
    }

    /// <summary>
    /// Tone period.
    /// </summary>
    [Flags]
    public enum SN76489ToneBits : ushort
    {
        /// <summary>
        /// Period, 10 bits: a higher number is a lower tone.
        /// </summary>
        [Description("Period, 10 bits: a higher number is a lower tone")]
        Period = 0x03FF,
    }

    /// <summary>
    /// Attenuation.
    /// </summary>
    [Flags]
    public enum SN76489AttenuationBits : ushort
    {
        /// <summary>
        /// 0 = loudest, 15 = silent.
        /// </summary>
        [Description("0 = loudest, 15 = silent")]
        Attenuation = 0x000F,
    }

    /// <summary>
    /// Noise control.
    /// </summary>
    [Flags]
    public enum SN76489NoiseBits : ushort
    {
        /// <summary>
        /// Speed: 0 to 2 fixed, 3 = follows tone 3.
        /// </summary>
        [Description("Speed: 0 to 2 fixed, 3 = follows tone 3")]
        Rate = 0x0003,

        /// <summary>
        /// 1 = white noise, 0 = a pulse that repeats.
        /// </summary>
        [Description("1 = white noise, 0 = a pulse that repeats")]
        White = 1 << 2,
    }
}
