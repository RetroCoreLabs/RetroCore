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
    /// Numbers of the AY-3-8910 family.
    /// </summary>
    public static class AY38910Constants
    {
        /// <summary>
        /// The registers of the chip (GI page 7).
        /// </summary>
        public const int NumRegisters = 16;

        /// <summary>
        /// The tone channels A, B and C.
        /// </summary>
        public const int NumChannels = 3;

        /// <summary>
        /// The number of port A in the two port delegates.
        /// </summary>
        public const int PortA = 0;

        /// <summary>
        /// The number of port B in the two port delegates.
        /// </summary>
        public const int PortB = 1;
    }

    /// <summary>
    /// The registers of the AY-3-8910 family and of the YM2149. GI counts them in octal: its R10 is register 8 and
    /// its R17 is register 15.
    /// </summary>
    public enum AY38910Register
    {
        /// <summary>
        /// Channel A: tone period, low byte.
        /// </summary>
        [Description("Channel A: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodAFine = 0,

        /// <summary>
        /// Channel A: tone period, high 4 bits.
        /// </summary>
        [Description("Channel A: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodACoarse = 1,

        /// <summary>
        /// Channel B: tone period, low byte.
        /// </summary>
        [Description("Channel B: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodBFine = 2,

        /// <summary>
        /// Channel B: tone period, high 4 bits.
        /// </summary>
        [Description("Channel B: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodBCoarse = 3,

        /// <summary>
        /// Channel C: tone period, low byte.
        /// </summary>
        [Description("Channel C: tone period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PeriodCFine = 4,

        /// <summary>
        /// Channel C: tone period, high 4 bits.
        /// </summary>
        [Description("Channel C: tone period, high 4 bits")]
        [ChipRegisterBits(typeof(AY38910CoarseBits), Access = RegisterAccess.ReadWrite)]
        PeriodCCoarse = 5,

        /// <summary>
        /// Noise period.
        /// </summary>
        [Description("Noise period")]
        [ChipRegisterBits(typeof(AY38910NoiseBits), Access = RegisterAccess.ReadWrite)]
        PeriodNoise = 6,

        /// <summary>
        /// What is heard on each channel (0 = on), and the direction of the two ports.
        /// </summary>
        [Description("What is heard on each channel (0 = on), and the direction of the two ports")]
        [ChipRegisterBits(typeof(AY38910EnableBits), Access = RegisterAccess.ReadWrite)]
        Enable = 7,

        /// <summary>
        /// Channel A: volume.
        /// </summary>
        [Description("Channel A: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpA = 8,

        /// <summary>
        /// Channel B: volume.
        /// </summary>
        [Description("Channel B: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpB = 9,

        /// <summary>
        /// Channel C: volume.
        /// </summary>
        [Description("Channel C: volume")]
        [ChipRegisterBits(typeof(AY38910AmplitudeBits), Access = RegisterAccess.ReadWrite)]
        AmpC = 10,

        /// <summary>
        /// Envelope period, low byte.
        /// </summary>
        [Description("Envelope period, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EnvPeriodFine = 11,

        /// <summary>
        /// Envelope period, high byte.
        /// </summary>
        [Description("Envelope period, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EnvPeriodCoarse = 12,

        /// <summary>
        /// Envelope shape; writing it starts the envelope.
        /// </summary>
        [Description("Envelope shape; writing it starts the envelope")]
        [ChipRegisterBits(typeof(AY38910EnvShapeBits), Access = RegisterAccess.ReadWrite)]
        EnvShapeCycle = 13,

        /// <summary>
        /// Port A (not on the AY-3-8913).
        /// </summary>
        [Description("Port A (not on the AY-3-8913)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IoPortA = 14,

        /// <summary>
        /// Port B (not on the AY-3-8912 and AY-3-8913).
        /// </summary>
        [Description("Port B (not on the AY-3-8912 and AY-3-8913)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IoPortB = 15,
    }

    /// <summary>
    /// Register 7. A 0 lets the tone or the noise through (GI page 21).
    /// </summary>
    [Flags]
    public enum AY38910EnableBits : byte
    {
        /// <summary>
        /// Tone A: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Tone A: 1=disabled, 0=enabled (active LOW)")]
        ToneADisable = 1 << 0,

        /// <summary>
        /// Tone B: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Tone B: 1=disabled, 0=enabled (active LOW)")]
        ToneBDisable = 1 << 1,

        /// <summary>
        /// Tone C: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Tone C: 1=disabled, 0=enabled (active LOW)")]
        ToneCDisable = 1 << 2,

        /// <summary>
        /// Noise on channel A: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Noise on channel A: 1=disabled, 0=enabled (active LOW)")]
        NoiseADisable = 1 << 3,

        /// <summary>
        /// Noise on channel B: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Noise on channel B: 1=disabled, 0=enabled (active LOW)")]
        NoiseBDisable = 1 << 4,

        /// <summary>
        /// Noise on channel C: 1=disabled, 0=enabled (active LOW).
        /// </summary>
        [Description("Noise on channel C: 1=disabled, 0=enabled (active LOW)")]
        NoiseCDisable = 1 << 5,

        /// <summary>
        /// I/O port A direction: 1=output, 0=input.
        /// </summary>
        [Description("I/O port A direction: 1=output, 0=input")]
        IoPortAOutput = 1 << 6,

        /// <summary>
        /// I/O port B direction: 1=output, 0=input.
        /// </summary>
        [Description("I/O port B direction: 1=output, 0=input")]
        IoPortBOutput = 1 << 7,
    }

    /// <summary>
    /// Register 13, the shape of the envelope (GI pages 25 and 26).
    /// </summary>
    [Flags]
    public enum AY38910EnvShapeBits : byte
    {
        /// <summary>
        /// Hold — envelope freezes at end of cycle.
        /// </summary>
        [Description("Hold — envelope freezes at end of cycle")]
        Hold = 1 << 0,

        /// <summary>
        /// Alternate — envelope direction inverts each cycle.
        /// </summary>
        [Description("Alternate — envelope direction inverts each cycle")]
        Alternate = 1 << 1,

        /// <summary>
        /// Attack — 1=rising envelope, 0=falling.
        /// </summary>
        [Description("Attack — 1=rising envelope, 0=falling")]
        Attack = 1 << 2,

        /// <summary>
        /// Continue — 1=envelope cycles forever, 0=one-shot.
        /// </summary>
        [Description("Continue — 1=envelope cycles forever, 0=one-shot")]
        Continue = 1 << 3,
    }

    /// <summary>
    /// The three packages of the chip. They differ in the ports only (data sheet page 5-18).
    /// </summary>
    public enum AY38910ChipType
    {
        /// <summary>
        /// 40 pins, ports A and B.
        /// </summary>
        AY38910 = 0,

        /// <summary>
        /// 28 pins, port A.
        /// </summary>
        AY38912,

        /// <summary>
        /// 24 pins, no port.
        /// </summary>
        AY38913,
    }

    /// <summary>
    /// How a board brings the three sound outputs together.
    /// </summary>
    public enum AY38910OutputWiring
    {
        /// <summary>
        /// The three pins are one wire with one resistor to ground, as in GI's own circuit (GI page 34, Fig. 16).
        /// Two loud channels are then less than twice as loud as one.
        /// </summary>
        TiedTogether = 0,

        /// <summary>
        /// Each pin has a resistor of its own into an amplifier that holds their far end steady, as on the ZX
        /// Spectrum 128. The channels add up in full.
        /// </summary>
        OwnResistors,
    }
}
