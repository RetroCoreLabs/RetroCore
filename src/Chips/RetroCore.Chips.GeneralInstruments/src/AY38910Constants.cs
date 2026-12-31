//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/ay38910.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// AY-3-8910 implementation notes. Ported (and refactored) from:
//   ay38910.h — AY-3-8910/2/3 sound chip emulator, zlib/libpng license
//   Copyright (c) 2018 Andre Weissflog
//   https://github.com/floooh/chips/blob/master/chips/ay38910.h
// Sample-generation algorithms validated against MAME ay8910.cpp (BSD-3-Clause, Couriersud).
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>Shared AY-3-8910 constants.</summary>
    internal static class AY38910Constants
    {
        /// <summary>Number of programmable registers on the chip.</summary>
        public const int NumRegisters = 16;

        /// <summary>Fixed-point scale used for sample-error accumulation.</summary>
        public const int FixedPointScale = 16;

        /// <summary>Number of tone channels (A, B, C).</summary>
        public const int NumChannels = 3;

        /// <summary>Length of the DC-adjustment filter buffer.</summary>
        public const int DcAdjustBufferLength = 512;

        /// <summary>Parallel I/O port A.</summary>
        public const int PortA = 0;

        /// <summary>Parallel I/O port B (AY-3-8910 only).</summary>
        public const int PortB = 1;

        // Envelope shape bits.
        internal const int EnvHold = 1 << 0;
        internal const int EnvAlternate = 1 << 1;
        internal const int EnvAttack = 1 << 2;
        internal const int EnvContinue = 1 << 3;
    }

    /// <summary>AY-3-8910 register layout (addresses 0..15). Per-value
    /// <see cref="System.ComponentModel.DescriptionAttribute"/>s are read
    /// by the Cli <c>chip.ports</c> command; the
    /// <see cref="ChipRegisterBitsAttribute"/> on <see cref="Enable"/>
    /// links to <see cref="AY38910EnableBits"/> for per-bit decode.</summary>
    public enum AY38910Register
    {
        /// <summary>Channel A period low byte (8 bits).</summary>
        [System.ComponentModel.Description("Channel A: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodAFine = 0,
        /// <summary>Channel A period high nibble (4 bits).</summary>
        [System.ComponentModel.Description("Channel A: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodACoarse = 1,
        /// <summary>Channel B period low byte.</summary>
        [System.ComponentModel.Description("Channel B: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodBFine = 2,
        /// <summary>Channel B period high nibble.</summary>
        [System.ComponentModel.Description("Channel B: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodBCoarse = 3,
        /// <summary>Channel C period low byte.</summary>
        [System.ComponentModel.Description("Channel C: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodCFine = 4,
        /// <summary>Channel C period high nibble.</summary>
        [System.ComponentModel.Description("Channel C: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodCCoarse = 5,
        /// <summary>Noise generator period (5 bits).</summary>
        [System.ComponentModel.Description("Noise period")]
        [ChipRegisterBits(typeof(AY38910NoiseBits), Access = RegisterAccess.ReadWrite)]
        PeriodNoise = 6,
        /// <summary>Mixer / I/O-direction register. Bits 0-2 = tone enables (active low), 3-5 = noise enables (active low), 6-7 = I/O direction (1=output).</summary>
        [System.ComponentModel.Description("What is heard on each channel (0 = on), and the direction of the two ports")]
        [ChipRegisterBits(typeof(AY38910EnableBits), Access = RegisterAccess.ReadWrite)]
        Enable = 7,
        /// <summary>Channel A amplitude (bits 0-3) or envelope select (bit 4).</summary>
        [System.ComponentModel.Description("Channel A: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpA = 8,
        /// <summary>Channel B amplitude.</summary>
        [System.ComponentModel.Description("Channel B: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpB = 9,
        /// <summary>Channel C amplitude.</summary>
        [System.ComponentModel.Description("Channel C: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpC = 10,
        /// <summary>Envelope period low byte.</summary>
        [System.ComponentModel.Description("Envelope period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EnvPeriodFine = 11,
        /// <summary>Envelope period high byte.</summary>
        [System.ComponentModel.Description("Envelope period, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EnvPeriodCoarse = 12,
        /// <summary>Envelope shape / cycle register (4 bits).</summary>
        [System.ComponentModel.Description("Envelope shape; writing it starts the envelope")]
        [ChipRegisterBits(typeof(AY38910EnvShapeBits), Access = RegisterAccess.ReadWrite)]
        EnvShapeCycle = 13,
        /// <summary>Parallel I/O port A (not on AY-3-8913).</summary>
        [System.ComponentModel.Description("Port A (not on the AY-3-8913)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IoPortA = 14,
        /// <summary>Parallel I/O port B (not on AY-3-8912 / AY-3-8913).</summary>
        [System.ComponentModel.Description("Port B (not on the AY-3-8912 and AY-3-8913)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IoPortB = 15,
    }

    /// <summary>Bit decode for <see cref="AY38910Register.Enable"/> — the mixer + I/O-direction register. Tone/noise enable bits are ACTIVE LOW.</summary>
    [System.Flags]
    public enum AY38910EnableBits : byte
    {
        /// <summary>Bit 0 — Tone A disable (1=disable, 0=enable). Active LOW.</summary>
        [System.ComponentModel.Description("Tone A: 1=disabled, 0=enabled (active LOW)")]
        ToneADisable = 1 << 0,
        /// <summary>Bit 1 — Tone B disable. Active LOW.</summary>
        [System.ComponentModel.Description("Tone B: 1=disabled, 0=enabled (active LOW)")]
        ToneBDisable = 1 << 1,
        /// <summary>Bit 2 — Tone C disable. Active LOW.</summary>
        [System.ComponentModel.Description("Tone C: 1=disabled, 0=enabled (active LOW)")]
        ToneCDisable = 1 << 2,
        /// <summary>Bit 3 — Noise A disable. Active LOW.</summary>
        [System.ComponentModel.Description("Noise on channel A: 1=disabled, 0=enabled (active LOW)")]
        NoiseADisable = 1 << 3,
        /// <summary>Bit 4 — Noise B disable. Active LOW.</summary>
        [System.ComponentModel.Description("Noise on channel B: 1=disabled, 0=enabled (active LOW)")]
        NoiseBDisable = 1 << 4,
        /// <summary>Bit 5 — Noise C disable. Active LOW.</summary>
        [System.ComponentModel.Description("Noise on channel C: 1=disabled, 0=enabled (active LOW)")]
        NoiseCDisable = 1 << 5,
        /// <summary>Bit 6 — I/O port A direction (1=output, 0=input).</summary>
        [System.ComponentModel.Description("I/O port A direction: 1=output, 0=input")]
        IoPortAOutput = 1 << 6,
        /// <summary>Bit 7 — I/O port B direction (1=output, 0=input).</summary>
        [System.ComponentModel.Description("I/O port B direction: 1=output, 0=input")]
        IoPortBOutput = 1 << 7,
    }

    /// <summary>Bit decode for <see cref="AY38910Register.EnvShapeCycle"/> — the 4-bit envelope shape control.</summary>
    [System.Flags]
    public enum AY38910EnvShapeBits : byte
    {
        /// <summary>Bit 0 — Hold (envelope freezes at end of cycle).</summary>
        [System.ComponentModel.Description("Hold — envelope freezes at end of cycle")]
        Hold = 1 << 0,
        /// <summary>Bit 1 — Alternate (envelope inverts each cycle).</summary>
        [System.ComponentModel.Description("Alternate — envelope direction inverts each cycle")]
        Alternate = 1 << 1,
        /// <summary>Bit 2 — Attack (1=rising envelope, 0=falling).</summary>
        [System.ComponentModel.Description("Attack — 1=rising envelope, 0=falling")]
        Attack = 1 << 2,
        /// <summary>Bit 3 — Continue (envelope cycles, otherwise one-shot).</summary>
        [System.ComponentModel.Description("Continue — 1=envelope cycles forever, 0=one-shot")]
        Continue = 1 << 3,
    }

    /// <summary>AY-3-8910 family variant — determines which I/O ports are bonded out.</summary>
    public enum AY38910ChipType
    {
        /// <summary>40-pin package — both Port A and Port B.</summary>
        AY38910 = 0,
        /// <summary>28-pin package — Port A only. The most widely used variant (Tiki-100, Amstrad CPC).</summary>
        AY38912,
        /// <summary>24-pin package — no I/O ports.</summary>
        AY38913
    }
}
