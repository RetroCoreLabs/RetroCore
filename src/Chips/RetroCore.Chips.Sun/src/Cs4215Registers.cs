//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Crystal CS4215 data sheet DS76F2, pages 17 to 24
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers of the CS4215, by the time slot that carries them.
    /// </summary>
    public enum Cs4215Register
    {
        /// <summary>
        /// Control slot 1: output levels and the latch bit.
        /// </summary>
        [Description("Control slot 1: output levels and the latch bit")]
        [ChipRegisterBits(typeof(Cs4215StatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x01,

        /// <summary>
        /// Control slot 2: sample rate and format.
        /// </summary>
        [Description("Control slot 2: sample rate and format")]
        [ChipRegisterBits(typeof(Cs4215DataFormatBits), Access = RegisterAccess.ReadWrite)]
        DataFormat = 0x02,

        /// <summary>
        /// Control slot 3: clock and frame length.
        /// </summary>
        [Description("Control slot 3: clock and frame length")]
        [ChipRegisterBits(typeof(Cs4215SerialControlBits), Access = RegisterAccess.ReadWrite)]
        SerialControl = 0x03,

        /// <summary>
        /// Control slot 4: loopback tests.
        /// </summary>
        [Description("Control slot 4: loopback tests")]
        [ChipRegisterBits(typeof(Cs4215TestBits), Access = RegisterAccess.ReadWrite)]
        Test = 0x04,

        /// <summary>
        /// Control slot 5: two general pins.
        /// </summary>
        [Description("Control slot 5: two general pins")]
        [ChipRegisterBits(typeof(Cs4215ParallelPortBits), Access = RegisterAccess.ReadWrite)]
        ParallelPort = 0x05,

        /// <summary>
        /// Control slot 7: version of the chip.
        /// </summary>
        [Description("Control slot 7: version of the chip")]
        [ChipRegisterBits(typeof(Cs4215VersionBits), Access = RegisterAccess.ReadOnly)]
        Version = 0x07,

        /// <summary>
        /// Data slot 5: left output level, line and headphone on and off.
        /// </summary>
        [Description("Data slot 5: left output level, line and headphone on and off")]
        [ChipRegisterBits(typeof(Cs4215OutputLeftBits), Access = RegisterAccess.ReadWrite)]
        OutputLeft = 0x15,

        /// <summary>
        /// Data slot 6: right output level, speaker on and off.
        /// </summary>
        [Description("Data slot 6: right output level, speaker on and off")]
        [ChipRegisterBits(typeof(Cs4215OutputRightBits), Access = RegisterAccess.ReadWrite)]
        OutputRight = 0x16,

        /// <summary>
        /// Data slot 7: left gain and choice of input.
        /// </summary>
        [Description("Data slot 7: left gain and choice of input")]
        [ChipRegisterBits(typeof(Cs4215InputLeftBits), Access = RegisterAccess.ReadWrite)]
        InputLeft = 0x17,

        /// <summary>
        /// Data slot 8: right gain and how much input is heard.
        /// </summary>
        [Description("Data slot 8: right gain and how much input is heard")]
        [ChipRegisterBits(typeof(Cs4215InputRightBits), Access = RegisterAccess.ReadWrite)]
        InputRight = 0x18,
    }

    /// <summary>
    /// Bits of control slot 1.
    /// </summary>
    [Flags]
    public enum Cs4215StatusBits : byte
    {
        /// <summary>
        /// Tells both sides that control mode ends.
        /// </summary>
        [Description("Tells both sides that control mode ends")]
        ControlLatch = 1 << 2,

        /// <summary>
        /// 0 = louder line and speaker outputs, 1 = softer.
        /// </summary>
        [Description("0 = louder line and speaker outputs, 1 = softer")]
        OutputLevel = 1 << 3,

        /// <summary>
        /// 0 = 20 dB more for the microphone, 1 = none.
        /// </summary>
        [Description("0 = 20 dB more for the microphone, 1 = none")]
        MicrophoneBoostOff = 1 << 4,

        /// <summary>
        /// Always 1.
        /// </summary>
        [Description("Always 1")]
        FixedOne = 1 << 5,
    }

    /// <summary>
    /// Bits of control slot 2.
    /// </summary>
    [Flags]
    public enum Cs4215DataFormatBits : byte
    {
        /// <summary>
        /// 0 = 16-bit, 1 = u-law, 2 = A-law, 3 = 8-bit.
        /// </summary>
        [Description("0 = 16-bit, 1 = u-law, 2 = A-law, 3 = 8-bit")]
        Format = 0x03,

        /// <summary>
        /// 1 = stereo, 0 = mono.
        /// </summary>
        [Description("1 = stereo, 0 = mono")]
        Stereo = 1 << 2,

        /// <summary>
        /// Picks the sample rate, 5.5 to 48 kHz.
        /// </summary>
        [Description("Picks the sample rate, 5.5 to 48 kHz")]
        Rate = 0x38,

        /// <summary>
        /// Takes the constant part out of a recording.
        /// </summary>
        [Description("Takes the constant part out of a recording")]
        HighPassFilter = 1 << 7,
    }

    /// <summary>
    /// Bits of control slot 3.
    /// </summary>
    [Flags]
    public enum Cs4215SerialControlBits : byte
    {
        /// <summary>
        /// 1 = the serial output is off.
        /// </summary>
        [Description("1 = the serial output is off")]
        OutputDisable = 1 << 0,

        /// <summary>
        /// The codec makes the clock and the frames.
        /// </summary>
        [Description("The codec makes the clock and the frames")]
        Master = 1 << 1,

        /// <summary>
        /// 0 = 64, 1 = 128, 2 = 256.
        /// </summary>
        [Description("0 = 64, 1 = 128, 2 = 256")]
        BitsPerFrame = 0x0C,

        /// <summary>
        /// 0 = serial clock, 1 = 24.576 MHz, 2 = 16.9344 MHz, 3 and 4 = clock pin.
        /// </summary>
        [Description("0 = serial clock, 1 = 24.576 MHz, 2 = 16.9344 MHz, 3 and 4 = clock pin")]
        ClockSource = 0x70,

        /// <summary>
        /// Lets the clock go at once when control mode begins.
        /// </summary>
        [Description("Lets the clock go at once when control mode begins")]
        ReleaseAtOnce = 1 << 7,
    }

    /// <summary>
    /// Bits of control slot 4.
    /// </summary>
    [Flags]
    public enum Cs4215TestBits : byte
    {
        /// <summary>
        /// 1 = loop through the converters, 0 = digital only.
        /// </summary>
        [Description("1 = loop through the converters, 0 = digital only")]
        AnalogLoopback = 1 << 0,

        /// <summary>
        /// Loopback test on.
        /// </summary>
        [Description("Loopback test on")]
        LoopbackEnable = 1 << 1,

        /// <summary>
        /// Must be 0.
        /// </summary>
        [Description("Must be 0")]
        FactoryTest = 0xFC,
    }

    /// <summary>
    /// Bits of control slot 5.
    /// </summary>
    [Flags]
    public enum Cs4215ParallelPortBits : byte
    {
        /// <summary>
        /// The two general pins.
        /// </summary>
        [Description("The two general pins")]
        Pins = 0xC0,
    }

    /// <summary>
    /// Bits of control slot 7.
    /// </summary>
    [Flags]
    public enum Cs4215VersionBits : byte
    {
        /// <summary>
        /// 0 = C, 1 = D, 2 = E.
        /// </summary>
        [Description("0 = C, 1 = D, 2 = E")]
        Version = 0x0F,
    }

    /// <summary>
    /// Bits of data slot 5.
    /// </summary>
    [Flags]
    public enum Cs4215OutputLeftBits : byte
    {
        /// <summary>
        /// Left level down in steps of 1.5 dB.
        /// </summary>
        [Description("Left level down in steps of 1.5 dB")]
        Attenuation = 0x3F,

        /// <summary>
        /// Line output on.
        /// </summary>
        [Description("Line output on")]
        LineEnable = 1 << 6,

        /// <summary>
        /// Headphone output on.
        /// </summary>
        [Description("Headphone output on")]
        HeadphoneEnable = 1 << 7,
    }

    /// <summary>
    /// Bits of data slot 6.
    /// </summary>
    [Flags]
    public enum Cs4215OutputRightBits : byte
    {
        /// <summary>
        /// Right level down in steps of 1.5 dB.
        /// </summary>
        [Description("Right level down in steps of 1.5 dB")]
        Attenuation = 0x3F,

        /// <summary>
        /// Speaker on.
        /// </summary>
        [Description("Speaker on")]
        SpeakerEnable = 1 << 6,

        /// <summary>
        /// Recorded samples are not valid yet.
        /// </summary>
        [Description("Recorded samples are not valid yet")]
        Calibrating = 1 << 7,
    }

    /// <summary>
    /// Bits of data slot 7.
    /// </summary>
    [Flags]
    public enum Cs4215InputLeftBits : byte
    {
        /// <summary>
        /// Left gain in steps of 1.5 dB.
        /// </summary>
        [Description("Left gain in steps of 1.5 dB")]
        Gain = 0x0F,

        /// <summary>
        /// 1 = microphone, 0 = line input.
        /// </summary>
        [Description("1 = microphone, 0 = line input")]
        Microphone = 1 << 4,

        /// <summary>
        /// An input was too loud.
        /// </summary>
        [Description("An input was too loud")]
        Overrange = 1 << 5,

        /// <summary>
        /// The two general pins.
        /// </summary>
        [Description("The two general pins")]
        Pins = 0xC0,
    }

    /// <summary>
    /// Bits of data slot 8.
    /// </summary>
    [Flags]
    public enum Cs4215InputRightBits : byte
    {
        /// <summary>
        /// Right gain in steps of 1.5 dB.
        /// </summary>
        [Description("Right gain in steps of 1.5 dB")]
        Gain = 0x0F,

        /// <summary>
        /// Input heard in the output, down in steps of 6 dB; 15 = off.
        /// </summary>
        [Description("Input heard in the output, down in steps of 6 dB; 15 = off")]
        MonitorAttenuation = 0xF0,
    }
}
