//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/sound/asc.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont, Tim Douglas
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// References:
//   Guide to the Macintosh Family Hardware, 2nd edition, chapter 13, ASC sound system: the modes, the 2 KB of RAM, the 24-bit increments, the sample rates
//   Enhanced Apple Sound Chip (EASC) memory map, bitsavers.org, apple/mac: offsets 0x800 to 0x804, 0x806 and 0x807, bit 7 of 0x802 and 0x803, the bits of 0x804, bits 5 to 7 of 0x806
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.Sound
{
    /// <summary>
    /// Mode register (0x801).
    /// </summary>
    [Flags]
    public enum AppleSoundModeBits : byte
    {
        /// <summary>
        /// Mode, bits 0-1.
        /// </summary>
        [Description("Mode, bits 0-1: 0 off, 1 sample buffers, 2 wavetable")]
        Mode = 3 << 0,
    }

    /// <summary>
    /// Control register (0x802).
    /// </summary>
    [Flags]
    public enum AppleSoundControlBits : byte
    {
        /// <summary>
        /// Output select, bit 0.
        /// </summary>
        [Description("Output select, bit 0: analog or pulse-width modulated")]
        PulseWidthOutput = 1 << 0,

        /// <summary>
        /// Stereo, bit 1.
        /// </summary>
        [Description("Stereo, bit 1")]
        Stereo = 1 << 1,

        /// <summary>
        /// Overrun, bit 7.
        /// </summary>
        [Description("Overrun, bit 7: the engine ran out of time")]
        Overrun = 1 << 7,
    }

    /// <summary>
    /// Buffer control register (0x803).
    /// </summary>
    [Flags]
    public enum AppleSoundFifoModeBits : byte
    {
        /// <summary>
        /// Companding select, bits 0-1.
        /// </summary>
        [Description("Companding select, bits 0-1")]
        Companding = 3 << 0,

        /// <summary>
        /// Clear strobe, bit 7.
        /// </summary>
        [Description("Clear strobe, bit 7: empties both buffers")]
        ClearBuffers = 1 << 7,
    }

    /// <summary>
    /// Buffer status register (0x804).
    /// </summary>
    [Flags]
    public enum AppleSoundFifoStatusBits : byte
    {
        /// <summary>
        /// Channel A half full, bit 0.
        /// </summary>
        [Description("Channel A half full, bit 0")]
        ChannelAHalf = 1 << 0,

        /// <summary>
        /// Channel A full or empty, bit 1.
        /// </summary>
        [Description("Channel A full or empty, bit 1")]
        ChannelAFull = 1 << 1,

        /// <summary>
        /// Channel B half full, bit 2.
        /// </summary>
        [Description("Channel B half full, bit 2")]
        ChannelBHalf = 1 << 2,

        /// <summary>
        /// Channel B full or empty, bit 3.
        /// </summary>
        [Description("Channel B full or empty, bit 3")]
        ChannelBFull = 1 << 3,
    }

    /// <summary>
    /// Wavetable control register (0x805).
    /// </summary>
    [Flags]
    public enum AppleSoundWavetableBits : byte
    {
        /// <summary>
        /// Voice 0 on, bit 0.
        /// </summary>
        [Description("Voice 0 on, bit 0")]
        Voice0 = 1 << 0,

        /// <summary>
        /// Voice 1 on, bit 1.
        /// </summary>
        [Description("Voice 1 on, bit 1")]
        Voice1 = 1 << 1,

        /// <summary>
        /// Voice 2 on, bit 2.
        /// </summary>
        [Description("Voice 2 on, bit 2")]
        Voice2 = 1 << 2,

        /// <summary>
        /// Voice 3 on, bit 3.
        /// </summary>
        [Description("Voice 3 on, bit 3")]
        Voice3 = 1 << 3,
    }

    /// <summary>
    /// Volume register (0x806).
    /// </summary>
    [Flags]
    public enum AppleSoundVolumeBits : byte
    {
        /// <summary>
        /// Volume inside the chip, bits 2-4.
        /// </summary>
        [Description("Volume inside the chip, bits 2-4")]
        InternalVolume = 7 << 2,

        /// <summary>
        /// Volume sent to the Sony sound chips, bits 5-7.
        /// </summary>
        [Description("Volume sent to the Sony sound chips, bits 5-7")]
        OutputVolume = 7 << 5,
    }

    /// <summary>
    /// Sample rate register (0x807).
    /// </summary>
    [Flags]
    public enum AppleSoundClockRateBits : byte
    {
        /// <summary>
        /// Sample rate, bits 0-1.
        /// </summary>
        [Description("Sample rate, bits 0-1: 0 is 22.25 kHz, 2 is 22.05 kHz, 3 is 44.1 kHz")]
        Rate = 3 << 0,
    }

    /// <summary>
    /// Phase and increment registers of the wavetable voices.
    /// </summary>
    [Flags]
    public enum AppleSoundPhaseBits : uint
    {
        /// <summary>
        /// Value, bits 0-23.
        /// </summary>
        [Description("Value, bits 0-23; the 9 top bits of the phase choose one of 512 samples")]
        Value = 0xFFFFFF,
    }
}
