//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   SWIM Chip User's Reference, rev 1.5, pages 10-29, as summed up in src/docs/hardware/MAC-FLOPPY-IWM-SWIM-SONY-SPEC-NOTES.md, sections 3 and 4
//   Inside Macintosh, the disk hardware section, table of the IWM lines (dBase addresses): the sixteen soft switches
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.FDD.SWIM
{
    /// <summary>
    /// Registers behind the sixteen addresses of the floppy controller.
    /// </summary>
    public enum SwimInternalRegister
    {
        /// <summary>
        /// State of the chip.
        /// </summary>
        [Description("State of the chip: the register set in use and what the data path does")]
        [ChipRegisterBits(typeof(SwimChipStateBits), Access = RegisterAccess.ReadOnly)]
        ChipState = 0,

        /// <summary>
        /// The eight switches of the IWM set.
        /// </summary>
        [Description("The eight switches of the IWM set")]
        [ChipRegisterBits(typeof(SwimIwmSwitchBits), Access = RegisterAccess.ReadOnly)]
        IwmSwitches = 1,

        /// <summary>
        /// IWM data register.
        /// </summary>
        [Description("IWM data register; a real read may empty it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        IwmData = 2,

        /// <summary>
        /// IWM mode register, write only on the chip.
        /// </summary>
        [Description("IWM mode register, write only on the chip: the last value written")]
        [ChipRegisterBits(typeof(SwimIwmModeBits), Access = RegisterAccess.WriteOnly)]
        IwmMode = 3,

        /// <summary>
        /// IWM status register.
        /// </summary>
        [Description("IWM status register")]
        [ChipRegisterBits(typeof(SwimIwmStatusBits), Access = RegisterAccess.ReadOnly)]
        IwmStatus = 4,

        /// <summary>
        /// IWM write handshake register.
        /// </summary>
        [Description("IWM write handshake register")]
        [ChipRegisterBits(typeof(SwimIwmHandshakeBits), Access = RegisterAccess.ReadOnly)]
        IwmHandshake = 5,

        /// <summary>
        /// ISM data register.
        /// </summary>
        [Description("ISM data register; a real read takes the byte out of the buffer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        IsmData = 8,

        /// <summary>
        /// ISM mark register, the same buffer.
        /// </summary>
        [Description("ISM mark register, the same buffer; reading a mark byte here is no error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        IsmMark = 9,

        /// <summary>
        /// ISM error register.
        /// </summary>
        [Description("ISM error register; a real read clears it")]
        [ChipRegisterBits(typeof(SwimIsmErrorBits), Access = RegisterAccess.ReadHasSideEffects)]
        IsmError = 10,

        /// <summary>
        /// ISM parameter RAM.
        /// </summary>
        [Description("ISM parameter RAM: the byte the counter points at; a real read moves the counter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        IsmParameter = 11,

        /// <summary>
        /// ISM phase lines.
        /// </summary>
        [Description("ISM phase lines")]
        [ChipRegisterBits(typeof(SwimIsmPhaseBits), Access = RegisterAccess.ReadWrite)]
        IsmPhases = 12,

        /// <summary>
        /// ISM setup register.
        /// </summary>
        [Description("ISM setup register")]
        [ChipRegisterBits(typeof(SwimIsmSetupBits), Access = RegisterAccess.ReadWrite)]
        IsmSetup = 13,

        /// <summary>
        /// ISM mode register, also the status register.
        /// </summary>
        [Description("ISM mode register, also the status register; written by a clear address and a set address")]
        [ChipRegisterBits(typeof(SwimIsmModeBits), Access = RegisterAccess.ReadWrite)]
        IsmMode = 14,

        /// <summary>
        /// ISM handshake register.
        /// </summary>
        [Description("ISM handshake register")]
        [ChipRegisterBits(typeof(SwimIsmHandshakeBits), Access = RegisterAccess.ReadOnly)]
        IsmHandshake = 15,

        /// <summary>
        /// IWM configuration, written through ISM address 2 while ACTION is 0.
        /// </summary>
        [Description("IWM configuration, written through ISM address 2 while ACTION is 0")]
        [ChipRegisterBits(typeof(SwimIwmConfigurationBits), Access = RegisterAccess.WriteOnly)]
        IsmIwmConfiguration = 16,

        /// <summary>
        /// ISM parameter RAM counter, 0 to 15.
        /// </summary>
        [Description("ISM parameter RAM counter, 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        IsmParameterCounter = 17,
    }

    /// <summary>
    /// State of the chip, put together for the tools and not a register of the chip.
    /// </summary>
    [Flags]
    public enum SwimChipStateBits : byte
    {
        /// <summary>
        /// ISM register set in use, bit 0.
        /// </summary>
        [Description("ISM register set in use, bit 0; 0 is the IWM set")]
        IsmSelected = 1 << 0,

        /// <summary>
        /// The IWM is writing to the disk, bit 1.
        /// </summary>
        [Description("The IWM is writing to the disk, bit 1")]
        Writing = 1 << 1,

        /// <summary>
        /// A drive is enabled, bit 2.
        /// </summary>
        [Description("A drive is enabled, bit 2")]
        DriveEnabled = 1 << 2,

        /// <summary>
        /// The enabled drive is the external one, bit 3.
        /// </summary>
        [Description("The enabled drive is the external one, bit 3")]
        ExternalDrive = 1 << 3,

        /// <summary>
        /// SEL line from the VIA, bit 4.
        /// </summary>
        [Description("SEL line from the VIA, bit 4")]
        HeadSelect = 1 << 4,

        /// <summary>
        /// Bytes in the ISM buffer, bits 5-6.
        /// </summary>
        [Description("Bytes in the ISM buffer, bits 5-6")]
        BytesWaiting = 3 << 5,
    }

    /// <summary>
    /// Switches of the IWM set.
    /// </summary>
    [Flags]
    public enum SwimIwmSwitchBits : byte
    {
        /// <summary>
        /// PHASE0, the CA0 line, bit 0.
        /// </summary>
        [Description("PHASE0, the CA0 line, bit 0")]
        Phase0 = 1 << 0,

        /// <summary>
        /// PHASE1, the CA1 line, bit 1.
        /// </summary>
        [Description("PHASE1, the CA1 line, bit 1")]
        Phase1 = 1 << 1,

        /// <summary>
        /// PHASE2, the CA2 line, bit 2.
        /// </summary>
        [Description("PHASE2, the CA2 line, bit 2")]
        Phase2 = 1 << 2,

        /// <summary>
        /// PHASE3, the LSTRB line, bit 3.
        /// </summary>
        [Description("PHASE3, the LSTRB line, bit 3")]
        Phase3 = 1 << 3,

        /// <summary>
        /// MotorOn, bit 4.
        /// </summary>
        [Description("MotorOn, bit 4: enables the selected drive")]
        MotorOn = 1 << 4,

        /// <summary>
        /// Drive select, bit 5.
        /// </summary>
        [Description("Drive select, bit 5: 0 internal, 1 external")]
        DriveSelect = 1 << 5,

        /// <summary>
        /// L6, bit 6.
        /// </summary>
        [Description("L6, bit 6: register select")]
        L6 = 1 << 6,

        /// <summary>
        /// L7, bit 7.
        /// </summary>
        [Description("L7, bit 7: register select")]
        L7 = 1 << 7,
    }

    /// <summary>
    /// IWM mode register.
    /// </summary>
    [Flags]
    public enum SwimIwmModeBits : byte
    {
        /// <summary>
        /// Latch mode, bit 0.
        /// </summary>
        [Description("Latch mode, bit 0")]
        LatchMode = 1 << 0,

        /// <summary>
        /// Asynchronous handshake, bit 1.
        /// </summary>
        [Description("Asynchronous handshake, bit 1")]
        Asynchronous = 1 << 1,

        /// <summary>
        /// Timer off, bit 2.
        /// </summary>
        [Description("Timer off, bit 2: the drive stops at once when MotorOn is cleared")]
        TimerDisabled = 1 << 2,

        /// <summary>
        /// Fast mode, bit 3.
        /// </summary>
        [Description("Fast mode, bit 3: bit cells of 2 microseconds")]
        FastMode = 1 << 3,

        /// <summary>
        /// 8 MHz timing, bit 4.
        /// </summary>
        [Description("8 MHz timing, bit 4: divide the clock by 8 and not by 7")]
        EightMegahertz = 1 << 4,

        /// <summary>
        /// Test mode, bit 5.
        /// </summary>
        [Description("Test mode, bit 5")]
        TestMode = 1 << 5,

        /// <summary>
        /// ISM select, bit 6.
        /// </summary>
        [Description("ISM select, bit 6: written 1, 0, 1, 1 it selects the ISM set")]
        IsmSelect = 1 << 6,
    }

    /// <summary>
    /// IWM status register.
    /// </summary>
    [Flags]
    public enum SwimIwmStatusBits : byte
    {
        /// <summary>
        /// Bits 0-4 of the mode register.
        /// </summary>
        [Description("Bits 0-4 of the mode register")]
        Mode = 31 << 0,

        /// <summary>
        /// One of the drives is enabled, bit 5.
        /// </summary>
        [Description("One of the drives is enabled, bit 5")]
        DriveEnabled = 1 << 5,

        /// <summary>
        /// SENSE line, bit 7.
        /// </summary>
        [Description("SENSE line, bit 7: the drive register that CA0, CA1, CA2 and SEL address")]
        Sense = 1 << 7,
    }

    /// <summary>
    /// IWM write handshake register.
    /// </summary>
    [Flags]
    public enum SwimIwmHandshakeBits : byte
    {
        /// <summary>
        /// Writing with no underrun, bit 6.
        /// </summary>
        [Description("Writing with no underrun, bit 6")]
        NoUnderrun = 1 << 6,

        /// <summary>
        /// Write buffer empty, bit 7.
        /// </summary>
        [Description("Write buffer empty, bit 7")]
        BufferEmpty = 1 << 7,
    }

    /// <summary>
    /// ISM error register.
    /// </summary>
    [Flags]
    public enum SwimIsmErrorBits : byte
    {
        /// <summary>
        /// Underrun, bit 0.
        /// </summary>
        [Description("Underrun, bit 0")]
        Underrun = 1 << 0,

        /// <summary>
        /// A mark byte was read through the data register, bit 1.
        /// </summary>
        [Description("A mark byte was read through the data register, bit 1")]
        MarkInDataRegister = 1 << 1,

        /// <summary>
        /// Overrun, bit 2.
        /// </summary>
        [Description("Overrun, bit 2")]
        Overrun = 1 << 2,

        /// <summary>
        /// Correction error, bit 3.
        /// </summary>
        [Description("Correction error, bit 3")]
        Correction = 1 << 3,

        /// <summary>
        /// Transition too narrow, bit 4.
        /// </summary>
        [Description("Transition too narrow, bit 4")]
        TooNarrow = 1 << 4,

        /// <summary>
        /// Transition too wide, bit 5.
        /// </summary>
        [Description("Transition too wide, bit 5")]
        TooWide = 1 << 5,

        /// <summary>
        /// Unresolved transition, bit 6.
        /// </summary>
        [Description("Unresolved transition, bit 6")]
        Unresolved = 1 << 6,
    }

    /// <summary>
    /// ISM phase register.
    /// </summary>
    [Flags]
    public enum SwimIsmPhaseBits : byte
    {
        /// <summary>
        /// Level of PHASE0, the CA0 line, bit 0.
        /// </summary>
        [Description("Level of PHASE0, the CA0 line, bit 0")]
        Phase0 = 1 << 0,

        /// <summary>
        /// Level of PHASE1, the CA1 line, bit 1.
        /// </summary>
        [Description("Level of PHASE1, the CA1 line, bit 1")]
        Phase1 = 1 << 1,

        /// <summary>
        /// Level of PHASE2, the CA2 line, bit 2.
        /// </summary>
        [Description("Level of PHASE2, the CA2 line, bit 2")]
        Phase2 = 1 << 2,

        /// <summary>
        /// Level of PHASE3, the LSTRB line, bit 3.
        /// </summary>
        [Description("Level of PHASE3, the LSTRB line, bit 3")]
        Phase3 = 1 << 3,

        /// <summary>
        /// PHASE0 is an output, bit 4.
        /// </summary>
        [Description("PHASE0 is an output, bit 4")]
        Phase0Output = 1 << 4,

        /// <summary>
        /// PHASE1 is an output, bit 5.
        /// </summary>
        [Description("PHASE1 is an output, bit 5")]
        Phase1Output = 1 << 5,

        /// <summary>
        /// PHASE2 is an output, bit 6.
        /// </summary>
        [Description("PHASE2 is an output, bit 6")]
        Phase2Output = 1 << 6,

        /// <summary>
        /// PHASE3 is an output, bit 7.
        /// </summary>
        [Description("PHASE3 is an output, bit 7")]
        Phase3Output = 1 << 7,
    }

    /// <summary>
    /// ISM setup register.
    /// </summary>
    [Flags]
    public enum SwimIsmSetupBits : byte
    {
        /// <summary>
        /// The Q3/HDSEL pin is an output, bit 0.
        /// </summary>
        [Description("The Q3/HDSEL pin is an output, bit 0")]
        HeadSelectOutput = 1 << 0,

        /// <summary>
        /// State of the 3.5SEL pin, inverted, bit 1.
        /// </summary>
        [Description("State of the 3.5SEL pin, inverted, bit 1")]
        Select35 = 1 << 1,

        /// <summary>
        /// GCR mode, bit 2.
        /// </summary>
        [Description("GCR mode, bit 2")]
        Gcr = 1 << 2,

        /// <summary>
        /// Clock divided by 2, bit 3.
        /// </summary>
        [Description("Clock divided by 2, bit 3")]
        HalfClock = 1 << 3,

        /// <summary>
        /// Error correction on, bit 4.
        /// </summary>
        [Description("Error correction on, bit 4")]
        ErrorCorrection = 1 << 4,

        /// <summary>
        /// Pulses on the data lines, bit 5.
        /// </summary>
        [Description("Pulses on the data lines, bit 5; 0 is transitions")]
        Pulses = 1 << 5,

        /// <summary>
        /// Trans-space machine off, bit 6.
        /// </summary>
        [Description("Trans-space machine off, bit 6: needed for GCR")]
        BypassTransSpace = 1 << 6,

        /// <summary>
        /// MotorOn timer on, bit 7.
        /// </summary>
        [Description("MotorOn timer on, bit 7")]
        MotorTimer = 1 << 7,
    }

    /// <summary>
    /// ISM mode register, read back as the status register.
    /// </summary>
    [Flags]
    public enum SwimIsmModeBits : byte
    {
        /// <summary>
        /// Clear the buffer, bit 0.
        /// </summary>
        [Description("Clear the buffer, bit 0")]
        ClearBuffer = 1 << 0,

        /// <summary>
        /// Drive 1 enabled, bit 1.
        /// </summary>
        [Description("Drive 1 enabled, bit 1")]
        EnableDrive1 = 1 << 1,

        /// <summary>
        /// Drive 2 enabled, bit 2.
        /// </summary>
        [Description("Drive 2 enabled, bit 2")]
        EnableDrive2 = 1 << 2,

        /// <summary>
        /// ACTION, bit 3.
        /// </summary>
        [Description("ACTION, bit 3: starts the read or the write")]
        Action = 1 << 3,

        /// <summary>
        /// Write, bit 4.
        /// </summary>
        [Description("Write, bit 4; 0 is read")]
        Write = 1 << 4,

        /// <summary>
        /// Level of HDSEL, bit 5.
        /// </summary>
        [Description("Level of HDSEL, bit 5")]
        HeadSelect = 1 << 5,

        /// <summary>
        /// ISM set in use, bit 6.
        /// </summary>
        [Description("ISM set in use, bit 6: clearing it goes back to the IWM set")]
        IsmSelect = 1 << 6,

        /// <summary>
        /// MotorOn, bit 7.
        /// </summary>
        [Description("MotorOn, bit 7")]
        MotorOn = 1 << 7,
    }

    /// <summary>
    /// ISM handshake register.
    /// </summary>
    [Flags]
    public enum SwimIsmHandshakeBits : byte
    {
        /// <summary>
        /// The next byte is a mark byte, bit 0.
        /// </summary>
        [Description("The next byte is a mark byte, bit 0")]
        MarkNext = 1 << 0,

        /// <summary>
        /// CRC error, bit 1.
        /// </summary>
        [Description("CRC error, bit 1")]
        CrcError = 1 << 1,

        /// <summary>
        /// Level of RDDATA, bit 2.
        /// </summary>
        [Description("Level of RDDATA, bit 2")]
        ReadData = 1 << 2,

        /// <summary>
        /// Level of SENSE, bit 3.
        /// </summary>
        [Description("Level of SENSE, bit 3")]
        Sense = 1 << 3,

        /// <summary>
        /// MotorOn is set or its timer runs, bit 4.
        /// </summary>
        [Description("MotorOn is set or its timer runs, bit 4")]
        MotorOn = 1 << 4,

        /// <summary>
        /// A bit of the error register is set, bit 5.
        /// </summary>
        [Description("A bit of the error register is set, bit 5")]
        Error = 1 << 5,

        /// <summary>
        /// Two bytes to read, or room for two, bit 6.
        /// </summary>
        [Description("Two bytes to read, or room for two, bit 6")]
        TwoBytes = 1 << 6,

        /// <summary>
        /// A byte to read, or room for one, bit 7.
        /// </summary>
        [Description("A byte to read, or room for one, bit 7")]
        OneByte = 1 << 7,
    }

    /// <summary>
    /// IWM configuration register of the SWIM.
    /// </summary>
    [Flags]
    public enum SwimIwmConfigurationBits : byte
    {
        /// <summary>
        /// Latch asynchronous as synchronous, bit 5.
        /// </summary>
        [Description("Latch asynchronous as synchronous, bit 5")]
        LatchAsSynchronous = 1 << 5,

        /// <summary>
        /// IWM timer twice as long, bit 6.
        /// </summary>
        [Description("IWM timer twice as long, bit 6")]
        DoubleTimer = 1 << 6,

        /// <summary>
        /// The IWM timer can be stopped, bit 7.
        /// </summary>
        [Description("The IWM timer can be stopped, bit 7")]
        KillTimer = 1 << 7,
    }
}
