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
    /// SID register offsets (<c>$D400</c> base on the C64). The 6581/8580 has 25
    /// registers (<c>$00-$1C</c>): three voices of seven registers each, four
    /// filter/volume registers, and four read-only sense/oscillator registers.
    /// </summary>
    public enum SidRegister : byte
    {
        /// <summary>Voice 1 frequency low byte.</summary>
        [Description("Voice 1: frequency, low byte. Write only; shows the value last written")]
        FREQ1LO = 0x00,

        /// <summary>Voice 1 frequency high byte.</summary>
        [Description("Voice 1: frequency, high byte. Write only; shows the value last written")]
        FREQ1HI = 0x01,

        /// <summary>Voice 1 pulse width low byte.</summary>
        [Description("Voice 1: pulse width, low byte. Write only; shows the value last written")]
        PW1LO = 0x02,

        /// <summary>Voice 1 pulse width high nibble.</summary>
        [Description("Voice 1: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits))]
        PW1HI = 0x03,

        /// <summary>Voice 1 control: gate/sync/ring/test + waveform select.</summary>
        [Description("Voice 1: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(VoiceControlBits))]
        VCREG1 = 0x04,

        /// <summary>Voice 1 attack (high nibble) / decay (low nibble).</summary>
        [Description("Voice 1: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(AttackDecayBits))]
        ATDCY1 = 0x05,

        /// <summary>Voice 1 sustain (high nibble) / release (low nibble).</summary>
        [Description("Voice 1: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SustainReleaseBits))]
        SUREL1 = 0x06,

        /// <summary>Voice 2 frequency low byte.</summary>
        [Description("Voice 2: frequency, low byte. Write only; shows the value last written")]
        FREQ2LO = 0x07,

        /// <summary>Voice 2 frequency high byte.</summary>
        [Description("Voice 2: frequency, high byte. Write only; shows the value last written")]
        FREQ2HI = 0x08,

        /// <summary>Voice 2 pulse width low byte.</summary>
        [Description("Voice 2: pulse width, low byte. Write only; shows the value last written")]
        PW2LO = 0x09,

        /// <summary>Voice 2 pulse width high nibble.</summary>
        [Description("Voice 2: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits))]
        PW2HI = 0x0A,

        /// <summary>Voice 2 control: gate/sync/ring/test + waveform select.</summary>
        [Description("Voice 2: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(VoiceControlBits))]
        VCREG2 = 0x0B,

        /// <summary>Voice 2 attack/decay.</summary>
        [Description("Voice 2: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(AttackDecayBits))]
        ATDCY2 = 0x0C,

        /// <summary>Voice 2 sustain/release.</summary>
        [Description("Voice 2: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SustainReleaseBits))]
        SUREL2 = 0x0D,

        /// <summary>Voice 3 frequency low byte.</summary>
        [Description("Voice 3: frequency, low byte. Write only; shows the value last written")]
        FREQ3LO = 0x0E,

        /// <summary>Voice 3 frequency high byte.</summary>
        [Description("Voice 3: frequency, high byte. Write only; shows the value last written")]
        FREQ3HI = 0x0F,

        /// <summary>Voice 3 pulse width low byte.</summary>
        [Description("Voice 3: pulse width, low byte. Write only; shows the value last written")]
        PW3LO = 0x10,

        /// <summary>Voice 3 pulse width high nibble.</summary>
        [Description("Voice 3: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits))]
        PW3HI = 0x11,

        /// <summary>Voice 3 control: gate/sync/ring/test + waveform select.</summary>
        [Description("Voice 3: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(VoiceControlBits))]
        VCREG3 = 0x12,

        /// <summary>Voice 3 attack/decay.</summary>
        [Description("Voice 3: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(AttackDecayBits))]
        ATDCY3 = 0x13,

        /// <summary>Voice 3 sustain/release.</summary>
        [Description("Voice 3: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SustainReleaseBits))]
        SUREL3 = 0x14,

        /// <summary>Filter cutoff low 3 bits.</summary>
        [Description("Filter cutoff, low 3 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidCutoffLowBits))]
        FCLO = 0x15,

        /// <summary>Filter cutoff high 8 bits.</summary>
        [Description("Filter cutoff, high 8 bits. Write only; shows the value last written")]
        FCHI = 0x16,

        /// <summary>Resonance (high nibble) + per-voice filter routing (low nibble).</summary>
        [Description("Filter resonance, and which voices go through the filter. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(ResonanceFilterBits))]
        RESFILT = 0x17,

        /// <summary>Filter mode + master volume.</summary>
        [Description("Filter type and main volume. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(ModeVolumeBits))]
        SIGVOL = 0x18,

        /// <summary>Paddle X analog-to-digital value (read-only).</summary>
        [Description("Paddle X position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTX = 0x19,

        /// <summary>Paddle Y analog-to-digital value (read-only).</summary>
        [Description("Paddle Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTY = 0x1A,

        /// <summary>Voice 3 oscillator output, top 8 bits (read-only).</summary>
        [Description("Voice 3: top 8 bits of the waveform, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        OSC3 = 0x1B,

        /// <summary>Voice 3 envelope output (read-only).</summary>
        [Description("Voice 3: level of the envelope, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ENV3 = 0x1C
    }

    /// <summary>Bit layout of a voice control register (VCREGx).</summary>
    [Flags]
    public enum VoiceControlBits : byte
    {
        /// <summary>Gate — start attack when set, start release when cleared.</summary>
        [Description("1 starts attack, decay and sustain; 0 starts release")]
        GATE = 1 << 0,

        /// <summary>Hard-sync this voice to the previous voice's oscillator.</summary>
        [Description("Oscillator starts over with that of the voice before (voice 1 with voice 3)")]
        SYNC = 1 << 1,

        /// <summary>Ring-modulate the triangle with the previous voice.</summary>
        [Description("Triangle is ring modulated by the voice before")]
        RINGMOD = 1 << 2,

        /// <summary>Test — reset and hold the oscillator at 0.</summary>
        [Description("Holds the oscillator at zero")]
        TEST = 1 << 3,

        /// <summary>Triangle waveform enable.</summary>
        [Description("Triangle wave")]
        TRI = 1 << 4,

        /// <summary>Sawtooth waveform enable.</summary>
        [Description("Sawtooth wave")]
        SAW = 1 << 5,

        /// <summary>Pulse waveform enable.</summary>
        [Description("Pulse wave")]
        PUL = 1 << 6,

        /// <summary>Noise waveform enable.</summary>
        [Description("Noise")]
        NOI = 1 << 7
    }

    /// <summary>Bit layout of the resonance / filter-routing register (RESFILT).</summary>
    [Flags]
    public enum ResonanceFilterBits : byte
    {
        /// <summary>Route voice 1 through the filter.</summary>
        [Description("Voice 1 goes through the filter")]
        FILT1 = 1 << 0,

        /// <summary>Route voice 2 through the filter.</summary>
        [Description("Voice 2 goes through the filter")]
        FILT2 = 1 << 1,

        /// <summary>Route voice 3 through the filter.</summary>
        [Description("Voice 3 goes through the filter")]
        FILT3 = 1 << 2,

        /// <summary>Route the external audio input through the filter.</summary>
        [Description("The external input goes through the filter")]
        FILTEX = 1 << 3,

        /// <summary>Resonance bit 0.</summary>
        [System.ComponentModel.Browsable(false)] // part of RES
        RES0 = 1 << 4,

        /// <summary>Resonance bit 1.</summary>
        [System.ComponentModel.Browsable(false)] // part of RES
        RES1 = 1 << 5,

        /// <summary>Resonance bit 2.</summary>
        [System.ComponentModel.Browsable(false)] // part of RES
        RES2 = 1 << 6,

        /// <summary>Resonance bit 3.</summary>
        [System.ComponentModel.Browsable(false)] // part of RES
        RES3 = 1 << 7,

        /// <summary>
        /// Resonance, 0 to 15.
        /// </summary>
        [Description("Resonance, 0 to 15")]
        RES = 0xF0,
    }

    /// <summary>Bit layout of the filter-mode / master-volume register (SIGVOL).</summary>
    [Flags]
    public enum ModeVolumeBits : byte
    {
        /// <summary>Master volume bit 0.</summary>
        [System.ComponentModel.Browsable(false)] // part of VOLUME
        VOL0 = 1 << 0,

        /// <summary>Master volume bit 1.</summary>
        [System.ComponentModel.Browsable(false)] // part of VOLUME
        VOL1 = 1 << 1,

        /// <summary>Master volume bit 2.</summary>
        [System.ComponentModel.Browsable(false)] // part of VOLUME
        VOL2 = 1 << 2,

        /// <summary>Master volume bit 3.</summary>
        [System.ComponentModel.Browsable(false)] // part of VOLUME
        VOL3 = 1 << 3,

        /// <summary>Low-pass filter enable.</summary>
        [Description("Low-pass output of the filter")]
        LP = 1 << 4,

        /// <summary>Band-pass filter enable.</summary>
        [Description("Band-pass output of the filter")]
        BP = 1 << 5,

        /// <summary>High-pass filter enable.</summary>
        [Description("High-pass output of the filter")]
        HP = 1 << 6,

        /// <summary>Disconnect voice 3 from the audio output.</summary>
        [Description("Voice 3 is not heard, unless it goes through the filter")]
        VOICE3OFF = 1 << 7,

        /// <summary>
        /// Main volume, 0 to 15.
        /// </summary>
        [Description("Main volume, 0 to 15")]
        VOLUME = 0x0F,
    }
}
