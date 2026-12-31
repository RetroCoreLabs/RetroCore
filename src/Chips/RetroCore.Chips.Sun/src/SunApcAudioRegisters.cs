//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Crystal CS4231A data sheet DS139PP2, pages 29 to 42 and table 3
//   No manual of the APC was found. Names, offsets and bits: the public header sys/dev/ic/apcdmareg.h of NetBSD, which takes them from the SunOS header
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers in the audio window of the SPARCstation 5.
    /// </summary>
    public enum SunApcAudioRegister
    {
        /// <summary>
        /// Codec R0: number of the inner register that R1 reaches.
        /// </summary>
        [Description("Codec R0: number of the inner register that R1 reaches")]
        [ChipRegisterBits(typeof(Cs4231IndexBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        CodecIndex = 0x00,

        /// <summary>
        /// Codec R1: the inner register that R0 names.
        /// </summary>
        [Description("Codec R1: the inner register that R0 names")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        CodecData = 0x04,

        /// <summary>
        /// Codec R2: which sample byte is wanted next; a write clears the interrupt.
        /// </summary>
        [Description("Codec R2: which sample byte is wanted next; a write clears the interrupt")]
        [ChipRegisterBits(typeof(Cs4231StatusBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        CodecStatus = 0x08,

        /// <summary>
        /// Codec R3: recorded sample on a read, sample to play on a write; no sample moves yet.
        /// </summary>
        [Description("Codec R3: recorded sample on a read, sample to play on a write; no sample moves yet")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        CodecSamples = 0x0C,

        /// <summary>
        /// Control and status of the transfers.
        /// </summary>
        [Description("Control and status of the transfers")]
        [ChipRegisterBits(typeof(SunApcControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x10,

        /// <summary>
        /// Memory address of the recording buffer.
        /// </summary>
        [Description("Memory address of the recording buffer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureAddress = 0x20,

        /// <summary>
        /// Bytes left in the recording buffer.
        /// </summary>
        [Description("Bytes left in the recording buffer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureCount = 0x24,

        /// <summary>
        /// Address of the recording buffer after this one.
        /// </summary>
        [Description("Address of the recording buffer after this one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureNextAddress = 0x28,

        /// <summary>
        /// Size of the recording buffer after this one.
        /// </summary>
        [Description("Size of the recording buffer after this one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureNextCount = 0x2C,

        /// <summary>
        /// Memory address of the playing buffer.
        /// </summary>
        [Description("Memory address of the playing buffer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackAddress = 0x30,

        /// <summary>
        /// Bytes left in the playing buffer.
        /// </summary>
        [Description("Bytes left in the playing buffer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackCount = 0x34,

        /// <summary>
        /// Address of the playing buffer after this one.
        /// </summary>
        [Description("Address of the playing buffer after this one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackNextAddress = 0x38,

        /// <summary>
        /// Size of the playing buffer after this one.
        /// </summary>
        [Description("Size of the playing buffer after this one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackNextCount = 0x3C,
    }

    /// <summary>
    /// Bits of the codec's index register, R0.
    /// </summary>
    [Flags]
    public enum Cs4231IndexBits : byte
    {
        /// <summary>
        /// Number of the inner register.
        /// </summary>
        [Description("Number of the inner register")]
        Index = 0x1F,

        /// <summary>
        /// Transfers stop while the interrupt bit is set.
        /// </summary>
        [Description("Transfers stop while the interrupt bit is set")]
        TransferRequestDisable = 1 << 5,

        /// <summary>
        /// Rate and format may be changed; the sound is off meanwhile.
        /// </summary>
        [Description("Rate and format may be changed; the sound is off meanwhile")]
        ModeChangeEnable = 1 << 6,

        /// <summary>
        /// The codec cannot answer now (read only).
        /// </summary>
        [Description("The codec cannot answer now (read only)")]
        NotReady = 1 << 7,
    }

    /// <summary>
    /// Bits of the codec's status register, R2.
    /// </summary>
    [Flags]
    public enum Cs4231StatusBits : byte
    {
        /// <summary>
        /// The codec asks for an interrupt.
        /// </summary>
        [Description("The codec asks for an interrupt")]
        Interrupt = 1 << 0,

        /// <summary>
        /// Ready for the next sample byte to play.
        /// </summary>
        [Description("Ready for the next sample byte to play")]
        PlaybackReady = 1 << 1,

        /// <summary>
        /// The byte wanted is one of the left channel.
        /// </summary>
        [Description("The byte wanted is one of the left channel")]
        PlaybackLeft = 1 << 2,

        /// <summary>
        /// The byte wanted is the upper one.
        /// </summary>
        [Description("The byte wanted is the upper one")]
        PlaybackUpper = 1 << 3,

        /// <summary>
        /// A sample came too late or was not fetched in time.
        /// </summary>
        [Description("A sample came too late or was not fetched in time")]
        SampleError = 1 << 4,

        /// <summary>
        /// A recorded byte is waiting.
        /// </summary>
        [Description("A recorded byte is waiting")]
        CaptureReady = 1 << 5,

        /// <summary>
        /// The byte waiting is one of the left channel.
        /// </summary>
        [Description("The byte waiting is one of the left channel")]
        CaptureLeft = 1 << 6,

        /// <summary>
        /// The byte waiting is the upper one.
        /// </summary>
        [Description("The byte waiting is the upper one")]
        CaptureUpper = 1 << 7,
    }

    /// <summary>
    /// Bits of the control and status register.
    /// </summary>
    [Flags]
    public enum SunApcControlBits : uint
    {
        /// <summary>
        /// Resets the chip.
        /// </summary>
        [Description("Resets the chip")]
        Reset = 1u << 0,

        /// <summary>
        /// Recording transfers run.
        /// </summary>
        [Description("Recording transfers run")]
        CaptureGo = 1u << 2,

        /// <summary>
        /// Playing transfers run.
        /// </summary>
        [Description("Playing transfers run")]
        PlaybackGo = 1u << 3,

        /// <summary>
        /// Holds the codec in power down, which resets it.
        /// </summary>
        [Description("Holds the codec in power down, which resets it")]
        CodecPowerDown = 1u << 5,

        /// <summary>
        /// Recording transfers wait.
        /// </summary>
        [Description("Recording transfers wait")]
        CapturePause = 1u << 6,

        /// <summary>
        /// Playing transfers wait.
        /// </summary>
        [Description("Playing transfers wait")]
        PlaybackPause = 1u << 7,

        /// <summary>
        /// Interrupt when the recording pipe is empty.
        /// </summary>
        [Description("Interrupt when the recording pipe is empty")]
        CapturePipeInterruptEnable = 1u << 8,

        /// <summary>
        /// The recording pipe is empty: interrupt; writing 1 clears it.
        /// </summary>
        [Description("The recording pipe is empty: interrupt; writing 1 clears it")]
        CapturePipeInterrupt = 1u << 9,

        /// <summary>
        /// The next recording address is "dirty"; no manual says more.
        /// </summary>
        [Description("The next recording address is \"dirty\"; no manual says more")]
        CaptureNextDirty = 1u << 10,

        /// <summary>
        /// Recorded data were lost.
        /// </summary>
        [Description("Recorded data were lost")]
        CaptureDataLost = 1u << 11,

        /// <summary>
        /// Interrupt when the playing pipe is empty.
        /// </summary>
        [Description("Interrupt when the playing pipe is empty")]
        PlaybackPipeInterruptEnable = 1u << 12,

        /// <summary>
        /// The next playing address is "dirty"; no manual says more.
        /// </summary>
        [Description("The next playing address is \"dirty\"; no manual says more")]
        PlaybackNextDirty = 1u << 13,

        /// <summary>
        /// The playing pipe is empty.
        /// </summary>
        [Description("The playing pipe is empty")]
        PlaybackPipeEmpty = 1u << 14,

        /// <summary>
        /// The playing pipe is empty: interrupt; writing 1 clears it.
        /// </summary>
        [Description("The playing pipe is empty: interrupt; writing 1 clears it")]
        PlaybackPipeInterrupt = 1u << 15,

        /// <summary>
        /// Interrupt on an error.
        /// </summary>
        [Description("Interrupt on an error")]
        ErrorInterruptEnable = 1u << 16,

        /// <summary>
        /// Interrupt from recording.
        /// </summary>
        [Description("Interrupt from recording")]
        CaptureInterruptEnable = 1u << 17,

        /// <summary>
        /// Interrupt from playing.
        /// </summary>
        [Description("Interrupt from playing")]
        PlaybackInterruptEnable = 1u << 18,

        /// <summary>
        /// Interrupts from this chip.
        /// </summary>
        [Description("Interrupts from this chip")]
        InterruptEnable = 1u << 19,

        /// <summary>
        /// General or error interrupt; writing 1 clears it.
        /// </summary>
        [Description("General or error interrupt; writing 1 clears it")]
        ErrorInterrupt = 1u << 20,

        /// <summary>
        /// Recording interrupt; writing 1 clears it.
        /// </summary>
        [Description("Recording interrupt; writing 1 clears it")]
        CaptureInterrupt = 1u << 21,

        /// <summary>
        /// Playing interrupt; writing 1 clears it.
        /// </summary>
        [Description("Playing interrupt; writing 1 clears it")]
        PlaybackInterrupt = 1u << 22,

        /// <summary>
        /// An interrupt is waiting; writing 1 clears it.
        /// </summary>
        [Description("An interrupt is waiting; writing 1 clears it")]
        InterruptPending = 1u << 23,
    }

    /// <summary>
    /// The 32 inner registers of the CS4231A; 16 to 31 only answer in mode 2.
    /// </summary>
    public enum Cs4231Register
    {
        /// <summary>
        /// Left recording: source and gain.
        /// </summary>
        [Description("Left recording: source and gain")]
        [ChipRegisterBits(typeof(Cs4231InputBits), Access = RegisterAccess.ReadWrite)]
        LeftInput = 0,

        /// <summary>
        /// Right recording: source and gain.
        /// </summary>
        [Description("Right recording: source and gain")]
        [ChipRegisterBits(typeof(Cs4231InputBits), Access = RegisterAccess.ReadWrite)]
        RightInput = 1,

        /// <summary>
        /// Left auxiliary input 1 in the mixer.
        /// </summary>
        [Description("Left auxiliary input 1 in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        LeftAux1 = 2,

        /// <summary>
        /// Right auxiliary input 1 in the mixer.
        /// </summary>
        [Description("Right auxiliary input 1 in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        RightAux1 = 3,

        /// <summary>
        /// Left auxiliary input 2 in the mixer.
        /// </summary>
        [Description("Left auxiliary input 2 in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        LeftAux2 = 4,

        /// <summary>
        /// Right auxiliary input 2 in the mixer.
        /// </summary>
        [Description("Right auxiliary input 2 in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        RightAux2 = 5,

        /// <summary>
        /// Left sound output level.
        /// </summary>
        [Description("Left sound output level")]
        [ChipRegisterBits(typeof(Cs4231OutputBits), Access = RegisterAccess.ReadWrite)]
        LeftOutput = 6,

        /// <summary>
        /// Right sound output level.
        /// </summary>
        [Description("Right sound output level")]
        [ChipRegisterBits(typeof(Cs4231OutputBits), Access = RegisterAccess.ReadWrite)]
        RightOutput = 7,

        /// <summary>
        /// Sample rate, and format of the samples played.
        /// </summary>
        [Description("Sample rate, and format of the samples played")]
        [ChipRegisterBits(typeof(Cs4231PlaybackFormatBits), Access = RegisterAccess.ReadWrite)]
        PlaybackFormat = 8,

        /// <summary>
        /// Playing and recording on and off, and how samples are moved.
        /// </summary>
        [Description("Playing and recording on and off, and how samples are moved")]
        [ChipRegisterBits(typeof(Cs4231InterfaceBits), Access = RegisterAccess.ReadWrite)]
        Interface = 9,

        /// <summary>
        /// Interrupt pin and two general outputs.
        /// </summary>
        [Description("Interrupt pin and two general outputs")]
        [ChipRegisterBits(typeof(Cs4231PinControlBits), Access = RegisterAccess.ReadWrite)]
        PinControl = 10,

        /// <summary>
        /// Too loud, too late, and calibration running.
        /// </summary>
        [Description("Too loud, too late, and calibration running")]
        [ChipRegisterBits(typeof(Cs4231ErrorBits), Access = RegisterAccess.ReadOnly)]
        ErrorStatus = 11,

        /// <summary>
        /// Mode 1 or 2, and identity of the chip.
        /// </summary>
        [Description("Mode 1 or 2, and identity of the chip")]
        [ChipRegisterBits(typeof(Cs4231ModeBits), Access = RegisterAccess.ReadWrite)]
        ModeAndId = 12,

        /// <summary>
        /// Recording mixed into what is played.
        /// </summary>
        [Description("Recording mixed into what is played")]
        [ChipRegisterBits(typeof(Cs4231LoopbackBits), Access = RegisterAccess.ReadWrite)]
        Loopback = 13,

        /// <summary>
        /// Sample count between playing interrupts, high byte.
        /// </summary>
        [Description("Sample count between playing interrupts, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackBaseHigh = 14,

        /// <summary>
        /// Sample count between playing interrupts, low byte.
        /// </summary>
        [Description("Sample count between playing interrupts, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaybackBaseLow = 15,

        /// <summary>
        /// Timer, serial port, format changes and output level.
        /// </summary>
        [Description("Timer, serial port, format changes and output level")]
        [ChipRegisterBits(typeof(Cs4231Feature1Bits), Access = RegisterAccess.ReadWrite)]
        Feature1 = 16,

        /// <summary>
        /// High-pass filter and crystals.
        /// </summary>
        [Description("High-pass filter and crystals")]
        [ChipRegisterBits(typeof(Cs4231Feature2Bits), Access = RegisterAccess.ReadWrite)]
        Feature2 = 17,

        /// <summary>
        /// Left line input in the mixer.
        /// </summary>
        [Description("Left line input in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        LeftLine = 18,

        /// <summary>
        /// Right line input in the mixer.
        /// </summary>
        [Description("Right line input in the mixer")]
        [ChipRegisterBits(typeof(Cs4231MixBits), Access = RegisterAccess.ReadWrite)]
        RightLine = 19,

        /// <summary>
        /// Timer start value, low byte; about 10 us a count.
        /// </summary>
        [Description("Timer start value, low byte; about 10 us a count")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TimerLow = 20,

        /// <summary>
        /// Timer start value, high byte.
        /// </summary>
        [Description("Timer start value, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TimerHigh = 21,

        /// <summary>
        /// Freezes the ADPCM coder of a recording.
        /// </summary>
        [Description("Freezes the ADPCM coder of a recording")]
        [ChipRegisterBits(typeof(Cs4231Feature3Bits), Access = RegisterAccess.ReadWrite)]
        Feature3 = 23,

        /// <summary>
        /// Which part asked for the interrupt or lost samples.
        /// </summary>
        [Description("Which part asked for the interrupt or lost samples")]
        [ChipRegisterBits(typeof(Cs4231FeatureStatusBits), Access = RegisterAccess.ReadOnly)]
        FeatureStatus = 24,

        /// <summary>
        /// Version and identity of the chip.
        /// </summary>
        [Description("Version and identity of the chip")]
        [ChipRegisterBits(typeof(Cs4231VersionBits), Access = RegisterAccess.ReadOnly)]
        VersionId = 25,

        /// <summary>
        /// Mono input and output.
        /// </summary>
        [Description("Mono input and output")]
        [ChipRegisterBits(typeof(Cs4231MonoBits), Access = RegisterAccess.ReadWrite)]
        MonoControl = 26,

        /// <summary>
        /// Format of the samples recorded.
        /// </summary>
        [Description("Format of the samples recorded")]
        [ChipRegisterBits(typeof(Cs4231CaptureFormatBits), Access = RegisterAccess.ReadWrite)]
        CaptureFormat = 28,

        /// <summary>
        /// Sample count between recording interrupts, high byte.
        /// </summary>
        [Description("Sample count between recording interrupts, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureBaseHigh = 30,

        /// <summary>
        /// Sample count between recording interrupts, low byte.
        /// </summary>
        [Description("Sample count between recording interrupts, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CaptureBaseLow = 31,
    }

    /// <summary>
    /// Bits of an input control register.
    /// </summary>
    [Flags]
    public enum Cs4231InputBits : byte
    {
        /// <summary>
        /// Gain in steps of 1.5 dB.
        /// </summary>
        [Description("Gain in steps of 1.5 dB")]
        Gain = 0x0F,

        /// <summary>
        /// 20 dB more for the microphone.
        /// </summary>
        [Description("20 dB more for the microphone")]
        MicrophoneBoost = 1 << 5,

        /// <summary>
        /// 0 = line, 1 = auxiliary 1, 2 = microphone, 3 = our own output.
        /// </summary>
        [Description("0 = line, 1 = auxiliary 1, 2 = microphone, 3 = our own output")]
        Source = 0xC0,
    }

    /// <summary>
    /// Bits of a mixer input register.
    /// </summary>
    [Flags]
    public enum Cs4231MixBits : byte
    {
        /// <summary>
        /// 8 = 0 dB; each step more is 1.5 dB less.
        /// </summary>
        [Description("8 = 0 dB; each step more is 1.5 dB less")]
        Level = 0x1F,

        /// <summary>
        /// Input off.
        /// </summary>
        [Description("Input off")]
        Mute = 1 << 7,
    }

    /// <summary>
    /// Bits of an output control register.
    /// </summary>
    [Flags]
    public enum Cs4231OutputBits : byte
    {
        /// <summary>
        /// Level down in steps of 1.5 dB.
        /// </summary>
        [Description("Level down in steps of 1.5 dB")]
        Attenuation = 0x3F,

        /// <summary>
        /// Output off.
        /// </summary>
        [Description("Output off")]
        Mute = 1 << 7,
    }

    /// <summary>
    /// Bits of the sample rate and playback format register.
    /// </summary>
    [Flags]
    public enum Cs4231PlaybackFormatBits : byte
    {
        /// <summary>
        /// Clock: 0 = 24.576 MHz, 1 = 16.9344 MHz.
        /// </summary>
        [Description("Clock: 0 = 24.576 MHz, 1 = 16.9344 MHz")]
        Crystal2 = 1 << 0,

        /// <summary>
        /// Picks the sample rate, 5.5 to 48 kHz.
        /// </summary>
        [Description("Picks the sample rate, 5.5 to 48 kHz")]
        ClockDivide = 0x0E,

        /// <summary>
        /// 1 = stereo, 0 = mono.
        /// </summary>
        [Description("1 = stereo, 0 = mono")]
        Stereo = 1 << 4,

        /// <summary>
        /// 0 = 8-bit, 1 = u-law, 2 = 16-bit little-endian, 3 = A-law, 5 = ADPCM, 6 = 16-bit big-endian.
        /// </summary>
        [Description("0 = 8-bit, 1 = u-law, 2 = 16-bit little-endian, 3 = A-law, 5 = ADPCM, 6 = 16-bit big-endian")]
        Format = 0xE0,
    }

    /// <summary>
    /// Bits of the interface configuration register.
    /// </summary>
    [Flags]
    public enum Cs4231InterfaceBits : byte
    {
        /// <summary>
        /// Playing on.
        /// </summary>
        [Description("Playing on")]
        PlaybackEnable = 1 << 0,

        /// <summary>
        /// Recording on.
        /// </summary>
        [Description("Recording on")]
        CaptureEnable = 1 << 1,

        /// <summary>
        /// One transfer channel for both.
        /// </summary>
        [Description("One transfer channel for both")]
        SingleDma = 1 << 2,

        /// <summary>
        /// 0 = none, 1 = converters, 2 = output only, 3 = full.
        /// </summary>
        [Description("0 = none, 1 = converters, 2 = output only, 3 = full")]
        Calibration = 0x18,

        /// <summary>
        /// The processor writes the samples, no DMA.
        /// </summary>
        [Description("The processor writes the samples, no DMA")]
        PlaybackByProgram = 1 << 6,

        /// <summary>
        /// The processor reads the samples, no DMA.
        /// </summary>
        [Description("The processor reads the samples, no DMA")]
        CaptureByProgram = 1 << 7,
    }

    /// <summary>
    /// Bits of the pin control register.
    /// </summary>
    [Flags]
    public enum Cs4231PinControlBits : byte
    {
        /// <summary>
        /// The interrupt pin follows the interrupt bit.
        /// </summary>
        [Description("The interrupt pin follows the interrupt bit")]
        InterruptEnable = 1 << 1,

        /// <summary>
        /// Dither on 8-bit recordings.
        /// </summary>
        [Description("Dither on 8-bit recordings")]
        DitherEnable = 1 << 3,

        /// <summary>
        /// Level of pin XCTL0.
        /// </summary>
        [Description("Level of pin XCTL0")]
        Output0 = 1 << 6,

        /// <summary>
        /// Level of pin XCTL1.
        /// </summary>
        [Description("Level of pin XCTL1")]
        Output1 = 1 << 7,
    }

    /// <summary>
    /// Bits of the error status register.
    /// </summary>
    [Flags]
    public enum Cs4231ErrorBits : byte
    {
        /// <summary>
        /// How far the left input is too loud.
        /// </summary>
        [Description("How far the left input is too loud")]
        LeftOverrange = 0x03,

        /// <summary>
        /// How far the right input is too loud.
        /// </summary>
        [Description("How far the right input is too loud")]
        RightOverrange = 0x0C,

        /// <summary>
        /// A transfer request is active.
        /// </summary>
        [Description("A transfer request is active")]
        DmaRequest = 1 << 4,

        /// <summary>
        /// Calibration is running.
        /// </summary>
        [Description("Calibration is running")]
        Calibrating = 1 << 5,

        /// <summary>
        /// A sample to play came too late.
        /// </summary>
        [Description("A sample to play came too late")]
        PlaybackUnderrun = 1 << 6,

        /// <summary>
        /// A recorded sample was not fetched in time.
        /// </summary>
        [Description("A recorded sample was not fetched in time")]
        CaptureOverrun = 1 << 7,
    }

    /// <summary>
    /// Bits of the mode and identity register.
    /// </summary>
    [Flags]
    public enum Cs4231ModeBits : byte
    {
        /// <summary>
        /// Identity, 1010 (read only).
        /// </summary>
        [Description("Identity, 1010 (read only)")]
        ChipId = 0x0F,

        /// <summary>
        /// Registers 16 to 31 are there.
        /// </summary>
        [Description("Registers 16 to 31 are there")]
        Mode2 = 1 << 6,

        /// <summary>
        /// Always 1.
        /// </summary>
        [Description("Always 1")]
        AlwaysOne = 1 << 7,
    }

    /// <summary>
    /// Bits of the loopback control register.
    /// </summary>
    [Flags]
    public enum Cs4231LoopbackBits : byte
    {
        /// <summary>
        /// Recorded samples are mixed into the output.
        /// </summary>
        [Description("Recorded samples are mixed into the output")]
        Enable = 1 << 0,

        /// <summary>
        /// Level down in steps of 1.5 dB.
        /// </summary>
        [Description("Level down in steps of 1.5 dB")]
        Attenuation = 0xFC,
    }

    /// <summary>
    /// Bits of alternate feature enable 1.
    /// </summary>
    [Flags]
    public enum Cs4231Feature1Bits : byte
    {
        /// <summary>
        /// Silence when no sample comes, instead of the last one.
        /// </summary>
        [Description("Silence when no sample comes, instead of the last one")]
        ZeroOnUnderrun = 1 << 0,

        /// <summary>
        /// Samples go over the serial port.
        /// </summary>
        [Description("Samples go over the serial port")]
        SerialPortEnable = 1 << 1,

        /// <summary>
        /// 0 = 64-bit enhanced, 1 = 64-bit, 2 = 32-bit.
        /// </summary>
        [Description("0 = 64-bit enhanced, 1 = 64-bit, 2 = 32-bit")]
        SerialFormat = 0x0C,

        /// <summary>
        /// The playback format may be changed.
        /// </summary>
        [Description("The playback format may be changed")]
        PlaybackChangeEnable = 1 << 4,

        /// <summary>
        /// The recording format may be changed.
        /// </summary>
        [Description("The recording format may be changed")]
        CaptureChangeEnable = 1 << 5,

        /// <summary>
        /// The timer runs; not built.
        /// </summary>
        [Description("The timer runs; not built")]
        TimerEnable = 1 << 6,

        /// <summary>
        /// Outputs 3 dB louder.
        /// </summary>
        [Description("Outputs 3 dB louder")]
        OutputLevelHigh = 1 << 7,
    }

    /// <summary>
    /// Bits of alternate feature enable 2.
    /// </summary>
    [Flags]
    public enum Cs4231Feature2Bits : byte
    {
        /// <summary>
        /// Takes the constant part out of a recording.
        /// </summary>
        [Description("Takes the constant part out of a recording")]
        HighPassFilter = 1 << 0,

        /// <summary>
        /// Both crystals always run.
        /// </summary>
        [Description("Both crystals always run")]
        BothCrystals = 1 << 1,

        /// <summary>
        /// Holds the ADPCM decoder at zero.
        /// </summary>
        [Description("Holds the ADPCM decoder at zero")]
        PlaybackAdpcmReset = 1 << 2,

        /// <summary>
        /// Must be 0.
        /// </summary>
        [Description("Must be 0")]
        FactoryTest = 0xF0,
    }

    /// <summary>
    /// Bits of alternate feature enable 3.
    /// </summary>
    [Flags]
    public enum Cs4231Feature3Bits : byte
    {
        /// <summary>
        /// The ADPCM coder of the recording stands still.
        /// </summary>
        [Description("The ADPCM coder of the recording stands still")]
        CaptureAdpcmFreeze = 1 << 0,
    }

    /// <summary>
    /// Bits of the alternate feature status register.
    /// </summary>
    [Flags]
    public enum Cs4231FeatureStatusBits : byte
    {
        /// <summary>
        /// No sample was there to play.
        /// </summary>
        [Description("No sample was there to play")]
        PlaybackUnderrun = 1 << 0,

        /// <summary>
        /// A sample was written into a full buffer.
        /// </summary>
        [Description("A sample was written into a full buffer")]
        PlaybackOverrun = 1 << 1,

        /// <summary>
        /// A recorded sample found the buffer full.
        /// </summary>
        [Description("A recorded sample found the buffer full")]
        CaptureOverrun = 1 << 2,

        /// <summary>
        /// More samples were read than recorded.
        /// </summary>
        [Description("More samples were read than recorded")]
        CaptureUnderrun = 1 << 3,

        /// <summary>
        /// Interrupt from playing.
        /// </summary>
        [Description("Interrupt from playing")]
        PlaybackInterrupt = 1 << 4,

        /// <summary>
        /// Interrupt from recording.
        /// </summary>
        [Description("Interrupt from recording")]
        CaptureInterrupt = 1 << 5,

        /// <summary>
        /// Interrupt from the timer.
        /// </summary>
        [Description("Interrupt from the timer")]
        TimerInterrupt = 1 << 6,
    }

    /// <summary>
    /// Bits of the version register.
    /// </summary>
    [Flags]
    public enum Cs4231VersionBits : byte
    {
        /// <summary>
        /// Identity of the chip.
        /// </summary>
        [Description("Identity of the chip")]
        ChipId = 0x07,

        /// <summary>
        /// 101 = CS4231A.
        /// </summary>
        [Description("101 = CS4231A")]
        Version = 0xE0,
    }

    /// <summary>
    /// Bits of the mono input and output register.
    /// </summary>
    [Flags]
    public enum Cs4231MonoBits : byte
    {
        /// <summary>
        /// Mono input level down in steps of 3 dB.
        /// </summary>
        [Description("Mono input level down in steps of 3 dB")]
        InputAttenuation = 0x0F,

        /// <summary>
        /// Mono input goes straight to the mono output.
        /// </summary>
        [Description("Mono input goes straight to the mono output")]
        Bypass = 1 << 5,

        /// <summary>
        /// Mono output off.
        /// </summary>
        [Description("Mono output off")]
        OutputMute = 1 << 6,

        /// <summary>
        /// Mono input off.
        /// </summary>
        [Description("Mono input off")]
        InputMute = 1 << 7,
    }

    /// <summary>
    /// Bits of the capture format register.
    /// </summary>
    [Flags]
    public enum Cs4231CaptureFormatBits : byte
    {
        /// <summary>
        /// 1 = stereo, 0 = mono.
        /// </summary>
        [Description("1 = stereo, 0 = mono")]
        Stereo = 1 << 4,

        /// <summary>
        /// 0 = 8-bit, 1 = u-law, 2 = 16-bit little-endian, 3 = A-law, 5 = ADPCM, 6 = 16-bit big-endian.
        /// </summary>
        [Description("0 = 8-bit, 1 = u-law, 2 = 16-bit little-endian, 3 = A-law, 5 = ADPCM, 6 = 16-bit big-endian")]
        Format = 0xE0,
    }
}
