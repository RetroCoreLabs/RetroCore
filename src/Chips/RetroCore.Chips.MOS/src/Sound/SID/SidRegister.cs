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
        /// <summary>
        /// Voice 1 frequency low byte.
        /// </summary>
        [Description("Voice 1: frequency, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ1LO = 0x00,

        /// <summary>
        /// Voice 1 frequency high byte.
        /// </summary>
        [Description("Voice 1: frequency, high byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ1HI = 0x01,

        /// <summary>
        /// Voice 1 pulse width low byte.
        /// </summary>
        [Description("Voice 1: pulse width, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW1LO = 0x02,

        /// <summary>
        /// Voice 1 pulse width high nibble.
        /// </summary>
        [Description("Voice 1: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW1HI = 0x03,

        /// <summary>
        /// Voice 1 control: gate/sync/ring/test + waveform select.
        /// </summary>
        [Description("Voice 1: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidVoiceControlBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        VCREG1 = 0x04,

        /// <summary>
        /// Voice 1 attack (high nibble) / decay (low nibble).
        /// </summary>
        [Description("Voice 1: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidAttackDecayBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        ATDCY1 = 0x05,

        /// <summary>
        /// Voice 1 sustain (high nibble) / release (low nibble).
        /// </summary>
        [Description("Voice 1: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidSustainReleaseBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        SUREL1 = 0x06,

        /// <summary>
        /// Voice 2 frequency low byte.
        /// </summary>
        [Description("Voice 2: frequency, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ2LO = 0x07,

        /// <summary>
        /// Voice 2 frequency high byte.
        /// </summary>
        [Description("Voice 2: frequency, high byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ2HI = 0x08,

        /// <summary>
        /// Voice 2 pulse width low byte.
        /// </summary>
        [Description("Voice 2: pulse width, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW2LO = 0x09,

        /// <summary>
        /// Voice 2 pulse width high nibble.
        /// </summary>
        [Description("Voice 2: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW2HI = 0x0A,

        /// <summary>
        /// Voice 2 control: gate/sync/ring/test + waveform select.
        /// </summary>
        [Description("Voice 2: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidVoiceControlBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        VCREG2 = 0x0B,

        /// <summary>
        /// Voice 2 attack/decay.
        /// </summary>
        [Description("Voice 2: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidAttackDecayBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        ATDCY2 = 0x0C,

        /// <summary>
        /// Voice 2 sustain/release.
        /// </summary>
        [Description("Voice 2: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidSustainReleaseBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        SUREL2 = 0x0D,

        /// <summary>
        /// Voice 3 frequency low byte.
        /// </summary>
        [Description("Voice 3: frequency, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ3LO = 0x0E,

        /// <summary>
        /// Voice 3 frequency high byte.
        /// </summary>
        [Description("Voice 3: frequency, high byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FREQ3HI = 0x0F,

        /// <summary>
        /// Voice 3 pulse width low byte.
        /// </summary>
        [Description("Voice 3: pulse width, low byte. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW3LO = 0x10,

        /// <summary>
        /// Voice 3 pulse width high nibble.
        /// </summary>
        [Description("Voice 3: pulse width, high 4 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidPulseHighBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        PW3HI = 0x11,

        /// <summary>
        /// Voice 3 control: gate/sync/ring/test + waveform select.
        /// </summary>
        [Description("Voice 3: control, waveform and gate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidVoiceControlBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        VCREG3 = 0x12,

        /// <summary>
        /// Voice 3 attack/decay.
        /// </summary>
        [Description("Voice 3: attack and decay time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidAttackDecayBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        ATDCY3 = 0x13,

        /// <summary>
        /// Voice 3 sustain/release.
        /// </summary>
        [Description("Voice 3: sustain level and release time. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidSustainReleaseBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        SUREL3 = 0x14,

        /// <summary>
        /// Filter cutoff low 3 bits.
        /// </summary>
        [Description("Filter cutoff, low 3 bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidCutoffLowBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FCLO = 0x15,

        /// <summary>
        /// Filter cutoff high 8 bits.
        /// </summary>
        [Description("Filter cutoff, high 8 bits. Write only; shows the value last written")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        FCHI = 0x16,

        /// <summary>
        /// Resonance (high nibble) + per-voice filter routing (low nibble).
        /// </summary>
        [Description("Filter resonance, and which voices go through the filter. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidResonanceFilterBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        RESFILT = 0x17,

        /// <summary>
        /// Filter mode + master volume.
        /// </summary>
        [Description("Filter type and main volume. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SidModeVolumeBits), Access = RegisterAccess.WriteOnly, DebugReadGivesWrittenValue = true)]
        SIGVOL = 0x18,

        /// <summary>
        /// Paddle X analog-to-digital value (read-only).
        /// </summary>
        [Description("Paddle X position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTX = 0x19,

        /// <summary>
        /// Paddle Y analog-to-digital value (read-only).
        /// </summary>
        [Description("Paddle Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        POTY = 0x1A,

        /// <summary>
        /// Voice 3 oscillator output, top 8 bits (read-only).
        /// </summary>
        [Description("Voice 3: top 8 bits of the waveform, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        OSC3 = 0x1B,

        /// <summary>
        /// Voice 3 envelope output (read-only).
        /// </summary>
        [Description("Voice 3: level of the envelope, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ENV3 = 0x1C
    }
}
