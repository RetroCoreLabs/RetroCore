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
    /// Bit layout of a voice control register (VCREGx).
    /// </summary>
    [Flags]
    public enum SidVoiceControlBits : byte
    {
        /// <summary>
        /// Gate — start attack when set, start release when cleared.
        /// </summary>
        [Description("1 starts attack, decay and sustain; 0 starts release")]
        GATE = 1 << 0,

        /// <summary>
        /// Hard-sync this voice to the previous voice's oscillator.
        /// </summary>
        [Description("Oscillator starts over with that of the voice before (voice 1 with voice 3)")]
        SYNC = 1 << 1,

        /// <summary>
        /// Ring-modulate the triangle with the previous voice.
        /// </summary>
        [Description("Triangle is ring modulated by the voice before")]
        RINGMOD = 1 << 2,

        /// <summary>
        /// Test — reset and hold the oscillator at 0.
        /// </summary>
        [Description("Holds the oscillator at zero")]
        TEST = 1 << 3,

        /// <summary>
        /// Triangle waveform enable.
        /// </summary>
        [Description("Triangle wave")]
        TRI = 1 << 4,

        /// <summary>
        /// Sawtooth waveform enable.
        /// </summary>
        [Description("Sawtooth wave")]
        SAW = 1 << 5,

        /// <summary>
        /// Pulse waveform enable.
        /// </summary>
        [Description("Pulse wave")]
        PUL = 1 << 6,

        /// <summary>
        /// Noise waveform enable.
        /// </summary>
        [Description("Noise")]
        NOI = 1 << 7
    }

    /// <summary>
    /// Bit layout of the resonance / filter-routing register (RESFILT).
    /// </summary>
    [Flags]
    public enum SidResonanceFilterBits : byte
    {
        /// <summary>
        /// Route voice 1 through the filter.
        /// </summary>
        [Description("Voice 1 goes through the filter")]
        FILT1 = 1 << 0,

        /// <summary>
        /// Route voice 2 through the filter.
        /// </summary>
        [Description("Voice 2 goes through the filter")]
        FILT2 = 1 << 1,

        /// <summary>
        /// Route voice 3 through the filter.
        /// </summary>
        [Description("Voice 3 goes through the filter")]
        FILT3 = 1 << 2,

        /// <summary>
        /// Route the external audio input through the filter.
        /// </summary>
        [Description("The external input goes through the filter")]
        FILTEX = 1 << 3,

        /// <summary>
        /// Resonance, 0 to 15.
        /// </summary>
        [Description("Resonance, 0 to 15")]
        RES = 0xF0,
    }

    /// <summary>
    /// Bit layout of the filter-mode / master-volume register (SIGVOL).
    /// </summary>
    [Flags]
    public enum SidModeVolumeBits : byte
    {
        /// <summary>
        /// Low-pass filter enable.
        /// </summary>
        [Description("Low-pass output of the filter")]
        LP = 1 << 4,

        /// <summary>
        /// Band-pass filter enable.
        /// </summary>
        [Description("Band-pass output of the filter")]
        BP = 1 << 5,

        /// <summary>
        /// High-pass filter enable.
        /// </summary>
        [Description("High-pass output of the filter")]
        HP = 1 << 6,

        /// <summary>
        /// Disconnect voice 3 from the audio output.
        /// </summary>
        [Description("Voice 3 is not heard, unless it goes through the filter")]
        VOICE3OFF = 1 << 7,

        /// <summary>
        /// Main volume, 0 to 15.
        /// </summary>
        [Description("Main volume, 0 to 15")]
        VOLUME = 0x0F,
    }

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
    public enum SidAttackDecayBits : byte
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
    public enum SidSustainReleaseBits : byte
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
