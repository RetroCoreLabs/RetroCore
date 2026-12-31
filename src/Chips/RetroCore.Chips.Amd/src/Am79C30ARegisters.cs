//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   AMD ISDN Data Book (1989), Am79C30A/32A Data Sheet, pages 1-9 to 1-11, 1-13, 1-18, 1-21 to 1-26, 1-35, 1-36 and 1-41 to 1-45
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// Registers the processor reaches directly.
    /// </summary>
    public enum Am79C30ABusRegister
    {
        /// <summary>
        /// IR on read: what asks for an interrupt; a read clears it. CR on write: picks a register.
        /// </summary>
        [Description("IR on read: what asks for an interrupt; a read clears it. CR on write: picks a register")]
        [ChipRegisterBits(typeof(Am79C30AInterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptOrCommand = 0,

        /// <summary>
        /// DR: next byte of the register that was picked; an access steps on.
        /// </summary>
        [Description("DR: next byte of the register that was picked; an access steps on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 1,
    }

    /// <summary>
    /// Registers reached through the command register.
    /// </summary>
    public enum Am79C30ARegister
    {
        /// <summary>
        /// INIT: power mode, interrupt pin and clock output.
        /// </summary>
        [Description("INIT: power mode, interrupt pin and clock output")]
        [ChipRegisterBits(typeof(Am79C30AInitBits), Access = RegisterAccess.ReadWrite)]
        Init = 0,

        /// <summary>
        /// LSR: state of the ISDN line and of the hook switch.
        /// </summary>
        [Description("LSR: state of the ISDN line and of the hook switch")]
        [ChipRegisterBits(typeof(Am79C30ALsrBits), Access = RegisterAccess.ReadOnly)]
        LiuStatus = 1,

        /// <summary>
        /// LPR: priority on the D channel.
        /// </summary>
        [Description("LPR: priority on the D channel")]
        [ChipRegisterBits(typeof(Am79C30ALprBits), Access = RegisterAccess.ReadWrite)]
        LiuPriority = 2,

        /// <summary>
        /// LMR1: line transmitter and receiver on and off.
        /// </summary>
        [Description("LMR1: line transmitter and receiver on and off")]
        [ChipRegisterBits(typeof(Am79C30ALmr1Bits), Access = RegisterAccess.ReadWrite)]
        LiuMode1 = 3,

        /// <summary>
        /// LMR2: D channel loops and line interrupts.
        /// </summary>
        [Description("LMR2: D channel loops and line interrupts")]
        [ChipRegisterBits(typeof(Am79C30ALmr2Bits), Access = RegisterAccess.ReadWrite)]
        LiuMode2 = 4,

        /// <summary>
        /// MF: grouping of line frames.
        /// </summary>
        [Description("MF: grouping of line frames")]
        [ChipRegisterBits(typeof(Am79C30AMfBits), Access = RegisterAccess.ReadWrite)]
        Multiframe = 5,

        /// <summary>
        /// MFSB: S bits received and state of the grouping.
        /// </summary>
        [Description("MFSB: S bits received and state of the grouping")]
        [ChipRegisterBits(typeof(Am79C30AMfsbBits), Access = RegisterAccess.ReadOnly)]
        MultiframeStatus = 6,

        /// <summary>
        /// MFQB: Q bits to send, as last written.
        /// </summary>
        [Description("MFQB: Q bits to send, as last written")]
        [ChipRegisterBits(typeof(Am79C30AMfqbBits), Access = RegisterAccess.ReadOnly)]
        MultiframeQ = 7,

        /// <summary>
        /// MCR1: joins two sound or data channels.
        /// </summary>
        [Description("MCR1: joins two sound or data channels")]
        [ChipRegisterBits(typeof(Am79C30AMcrBits), Access = RegisterAccess.ReadWrite)]
        MuxControl1 = 8,

        /// <summary>
        /// MCR2: joins two sound or data channels.
        /// </summary>
        [Description("MCR2: joins two sound or data channels")]
        [ChipRegisterBits(typeof(Am79C30AMcrBits), Access = RegisterAccess.ReadWrite)]
        MuxControl2 = 9,

        /// <summary>
        /// MCR3: joins two sound or data channels.
        /// </summary>
        [Description("MCR3: joins two sound or data channels")]
        [ChipRegisterBits(typeof(Am79C30AMcrBits), Access = RegisterAccess.ReadWrite)]
        MuxControl3 = 10,

        /// <summary>
        /// MCR4: interrupt and bit order of the processor's channels.
        /// </summary>
        [Description("MCR4: interrupt and bit order of the processor's channels")]
        [ChipRegisterBits(typeof(Am79C30AMcr4Bits), Access = RegisterAccess.ReadWrite)]
        MuxControl4 = 11,

        /// <summary>
        /// X: number h0 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h0 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter0 = 12,

        /// <summary>
        /// X: number h1 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h1 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter1 = 14,

        /// <summary>
        /// X: number h2 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h2 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter2 = 16,

        /// <summary>
        /// X: number h3 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h3 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter3 = 18,

        /// <summary>
        /// X: number h4 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h4 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter4 = 20,

        /// <summary>
        /// X: number h5 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h5 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter5 = 22,

        /// <summary>
        /// X: number h6 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h6 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter6 = 24,

        /// <summary>
        /// X: number h7 of the filter for recorded sound.
        /// </summary>
        [Description("X: number h7 of the filter for recorded sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitFilter7 = 26,

        /// <summary>
        /// R: number h0 of the filter for played sound.
        /// </summary>
        [Description("R: number h0 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter0 = 28,

        /// <summary>
        /// R: number h1 of the filter for played sound.
        /// </summary>
        [Description("R: number h1 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter1 = 30,

        /// <summary>
        /// R: number h2 of the filter for played sound.
        /// </summary>
        [Description("R: number h2 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter2 = 32,

        /// <summary>
        /// R: number h3 of the filter for played sound.
        /// </summary>
        [Description("R: number h3 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter3 = 34,

        /// <summary>
        /// R: number h4 of the filter for played sound.
        /// </summary>
        [Description("R: number h4 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter4 = 36,

        /// <summary>
        /// R: number h5 of the filter for played sound.
        /// </summary>
        [Description("R: number h5 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter5 = 38,

        /// <summary>
        /// R: number h6 of the filter for played sound.
        /// </summary>
        [Description("R: number h6 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter6 = 40,

        /// <summary>
        /// R: number h7 of the filter for played sound.
        /// </summary>
        [Description("R: number h7 of the filter for played sound")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveFilter7 = 42,

        /// <summary>
        /// GX: gain of recorded sound, coded.
        /// </summary>
        [Description("GX: gain of recorded sound, coded")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitGain = 44,

        /// <summary>
        /// GR: gain of played sound, coded.
        /// </summary>
        [Description("GR: gain of played sound, coded")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveGain = 46,

        /// <summary>
        /// GER: extra gain for earphone or loudspeaker, coded.
        /// </summary>
        [Description("GER: extra gain for earphone or loudspeaker, coded")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        EarphoneGain = 48,

        /// <summary>
        /// STG: how much of the microphone is heard in the earphone, coded.
        /// </summary>
        [Description("STG: how much of the microphone is heard in the earphone, coded")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        SidetoneGain = 50,

        /// <summary>
        /// FTGR1: pitch of tone 1.
        /// </summary>
        [Description("FTGR1: pitch of tone 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ToneFrequency1 = 52,

        /// <summary>
        /// FTGR2: pitch of tone 2.
        /// </summary>
        [Description("FTGR2: pitch of tone 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ToneFrequency2 = 53,

        /// <summary>
        /// ATGR1: loudness of tone 1.
        /// </summary>
        [Description("ATGR1: loudness of tone 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ToneLoudness1 = 54,

        /// <summary>
        /// ATGR2: loudness of tone 2.
        /// </summary>
        [Description("ATGR2: loudness of tone 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ToneLoudness2 = 55,

        /// <summary>
        /// MMR1: sound code and which filters are used.
        /// </summary>
        [Description("MMR1: sound code and which filters are used")]
        [ChipRegisterBits(typeof(Am79C30AMmr1Bits), Access = RegisterAccess.ReadWrite)]
        MapMode1 = 56,

        /// <summary>
        /// MMR2: sound input, output and tones.
        /// </summary>
        [Description("MMR2: sound input, output and tones")]
        [ChipRegisterBits(typeof(Am79C30AMmr2Bits), Access = RegisterAccess.ReadWrite)]
        MapMode2 = 57,

        /// <summary>
        /// FRAR1: first address byte of wanted packets, set 1.
        /// </summary>
        [Description("FRAR1: first address byte of wanted packets, set 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FirstAddress1 = 58,

        /// <summary>
        /// FRAR2: first address byte of wanted packets, set 2.
        /// </summary>
        [Description("FRAR2: first address byte of wanted packets, set 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FirstAddress2 = 59,

        /// <summary>
        /// FRAR3: first address byte of wanted packets, set 3.
        /// </summary>
        [Description("FRAR3: first address byte of wanted packets, set 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FirstAddress3 = 60,

        /// <summary>
        /// FRAR4: first address byte of wanted packets, set 4.
        /// </summary>
        [Description("FRAR4: first address byte of wanted packets, set 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FirstAddress4 = 61,

        /// <summary>
        /// SRAR1: second address byte of wanted packets, set 1.
        /// </summary>
        [Description("SRAR1: second address byte of wanted packets, set 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondAddress1 = 62,

        /// <summary>
        /// SRAR2: second address byte of wanted packets, set 2.
        /// </summary>
        [Description("SRAR2: second address byte of wanted packets, set 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondAddress2 = 63,

        /// <summary>
        /// SRAR3: second address byte of wanted packets, set 3.
        /// </summary>
        [Description("SRAR3: second address byte of wanted packets, set 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondAddress3 = 64,

        /// <summary>
        /// SRAR4: second address byte of wanted packets, set 4.
        /// </summary>
        [Description("SRAR4: second address byte of wanted packets, set 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondAddress4 = 65,

        /// <summary>
        /// TAR: address put on packets that are sent.
        /// </summary>
        [Description("TAR: address put on packets that are sent")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitAddress = 66,

        /// <summary>
        /// DRLR: longest packet that is accepted, in bytes.
        /// </summary>
        [Description("DRLR: longest packet that is accepted, in bytes")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ReceiveLimit = 68,

        /// <summary>
        /// DTCR: length of the packet to send, in bytes.
        /// </summary>
        [Description("DTCR: length of the packet to send, in bytes")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        TransmitCount = 70,

        /// <summary>
        /// DMR1: packet interrupts and address sets in use.
        /// </summary>
        [Description("DMR1: packet interrupts and address sets in use")]
        [ChipRegisterBits(typeof(Am79C30ADmr1Bits), Access = RegisterAccess.ReadWrite)]
        DlcMode1 = 72,

        /// <summary>
        /// DMR2: which packet errors interrupt.
        /// </summary>
        [Description("DMR2: which packet errors interrupt")]
        [ChipRegisterBits(typeof(Am79C30ADmr2Bits), Access = RegisterAccess.ReadWrite)]
        DlcMode2 = 73,

        /// <summary>
        /// DMR3: which packet events interrupt.
        /// </summary>
        [Description("DMR3: which packet events interrupt")]
        [ChipRegisterBits(typeof(Am79C30ADmr3Bits), Access = RegisterAccess.ReadWrite)]
        DlcMode3 = 74,

        /// <summary>
        /// DMR4: buffer levels and address rules.
        /// </summary>
        [Description("DMR4: buffer levels and address rules")]
        [ChipRegisterBits(typeof(Am79C30ADmr4Bits), Access = RegisterAccess.ReadWrite)]
        DlcMode4 = 75,

        /// <summary>
        /// DRCR: length of the packet received, in bytes.
        /// </summary>
        [Description("DRCR: length of the packet received, in bytes")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(2)]
        ReceiveCount = 76,

        /// <summary>
        /// RNGR1: random number, low byte.
        /// </summary>
        [Description("RNGR1: random number, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Random1 = 78,

        /// <summary>
        /// RNGR2: random number, high byte.
        /// </summary>
        [Description("RNGR2: random number, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Random2 = 79,

        /// <summary>
        /// ASR: which address set the packet matched.
        /// </summary>
        [Description("ASR: which address set the packet matched")]
        [ChipRegisterBits(typeof(Am79C30AAsrBits), Access = RegisterAccess.ReadOnly)]
        AddressStatus = 80,
    }

    /// <summary>
    /// Bits of the interrupt register.
    /// </summary>
    [Flags]
    public enum Am79C30AInterruptBits : byte
    {
        /// <summary>
        /// The D channel wants more data to send.
        /// </summary>
        [Description("The D channel wants more data to send")]
        TransmitThreshold = 1 << 0,

        /// <summary>
        /// The D channel has data to read.
        /// </summary>
        [Description("The D channel has data to read")]
        ReceiveThreshold = 1 << 1,

        /// <summary>
        /// Something changed in D-channel status register 1.
        /// </summary>
        [Description("Something changed in D-channel status register 1")]
        DlcStatus1 = 1 << 2,

        /// <summary>
        /// A packet error, or a packet was lost.
        /// </summary>
        [Description("A packet error, or a packet was lost")]
        DlcError = 1 << 3,

        /// <summary>
        /// The Bb or Bc buffer must be read or filled.
        /// </summary>
        [Description("The Bb or Bc buffer must be read or filled")]
        BChannel = 1 << 4,

        /// <summary>
        /// Something changed on the line or the hook switch.
        /// </summary>
        [Description("Something changed on the line or the hook switch")]
        LineStatus = 1 << 5,

        /// <summary>
        /// Something changed in D-channel status register 2.
        /// </summary>
        [Description("Something changed in D-channel status register 2")]
        DlcStatus2 = 1 << 6,

        /// <summary>
        /// Something changed in the grouping of line frames.
        /// </summary>
        [Description("Something changed in the grouping of line frames")]
        MultiframeEvent = 1 << 7,
    }

    /// <summary>
    /// Bits of the INIT register.
    /// </summary>
    [Flags]
    public enum Am79C30AInitBits : byte
    {
        /// <summary>
        /// Power mode: 0 = idle.
        /// </summary>
        [Description("Power mode: 0 = idle")]
        PowerMode = 0x03,

        /// <summary>
        /// The interrupt pin stays quiet.
        /// </summary>
        [Description("The interrupt pin stays quiet")]
        DisableInterrupt = 1 << 2,

        /// <summary>
        /// Rate of the clock output pin.
        /// </summary>
        [Description("Rate of the clock output pin")]
        ClockDivider = 0x38,

        /// <summary>
        /// Give up the D-channel packet being received.
        /// </summary>
        [Description("Give up the D-channel packet being received")]
        AbortReceive = 1 << 6,

        /// <summary>
        /// Give up the D-channel packet being sent.
        /// </summary>
        [Description("Give up the D-channel packet being sent")]
        AbortTransmit = 1 << 7,
    }

    /// <summary>
    /// Bits of the line status register; a read clears bits 3, 4, 5 and 7.
    /// </summary>
    [Flags]
    public enum Am79C30ALsrBits : byte
    {
        /// <summary>
        /// State of the line: 0 = F2 up to 6 = F8.
        /// </summary>
        [Description("State of the line: 0 = F2 up to 6 = F8")]
        LineState = 0x07,

        /// <summary>
        /// The line went to state F3 (switched off).
        /// </summary>
        [Description("The line went to state F3 (switched off)")]
        ChangedToF3 = 1 << 3,

        /// <summary>
        /// The line went to or from state F7 (working).
        /// </summary>
        [Description("The line went to or from state F7 (working)")]
        ChangedF7 = 1 << 4,

        /// <summary>
        /// The line went to or from state F8 (lost its frames).
        /// </summary>
        [Description("The line went to or from state F8 (lost its frames)")]
        ChangedF8 = 1 << 5,

        /// <summary>
        /// State of the hook switch.
        /// </summary>
        [Description("State of the hook switch")]
        HookSwitch = 1 << 6,

        /// <summary>
        /// The hook switch moved.
        /// </summary>
        [Description("The hook switch moved")]
        HookChanged = 1 << 7,
    }

    /// <summary>
    /// Bits of the priority register.
    /// </summary>
    [Flags]
    public enum Am79C30ALprBits : byte
    {
        /// <summary>
        /// Priority level, 0 to 15.
        /// </summary>
        [Description("Priority level, 0 to 15")]
        Priority = 0x0F,
    }

    /// <summary>
    /// Bits of line mode register 1.
    /// </summary>
    [Flags]
    public enum Am79C30ALmr1Bits : byte
    {
        /// <summary>
        /// Channel B1 is sent.
        /// </summary>
        [Description("Channel B1 is sent")]
        SendB1 = 1 << 0,

        /// <summary>
        /// Channel B2 is sent.
        /// </summary>
        [Description("Channel B2 is sent")]
        SendB2 = 1 << 1,

        /// <summary>
        /// The frame bit is not sent.
        /// </summary>
        [Description("The frame bit is not sent")]
        DisableF = 1 << 2,

        /// <summary>
        /// The extra frame bit is not sent.
        /// </summary>
        [Description("The extra frame bit is not sent")]
        DisableFa = 1 << 3,

        /// <summary>
        /// Ask for the line to be started.
        /// </summary>
        [Description("Ask for the line to be started")]
        RequestActivation = 1 << 4,

        /// <summary>
        /// Go from state F8 to F3.
        /// </summary>
        [Description("Go from state F8 to F3")]
        LeaveF8 = 1 << 5,

        /// <summary>
        /// Line transmitter and receiver are on.
        /// </summary>
        [Description("Line transmitter and receiver are on")]
        EnableLine = 1 << 6,
    }

    /// <summary>
    /// Bits of line mode register 2.
    /// </summary>
    [Flags]
    public enum Am79C30ALmr2Bits : byte
    {
        /// <summary>
        /// The D channel is sent back from the chip.
        /// </summary>
        [Description("The D channel is sent back from the chip")]
        LoopAtChip = 1 << 0,

        /// <summary>
        /// The D channel is sent back from the line unit.
        /// </summary>
        [Description("The D channel is sent back from the line unit")]
        LoopAtLine = 1 << 1,

        /// <summary>
        /// Does not give way when another set uses the D channel.
        /// </summary>
        [Description("Does not give way when another set uses the D channel")]
        DisableBackOff = 1 << 2,

        /// <summary>
        /// A change to state F3 interrupts.
        /// </summary>
        [Description("A change to state F3 interrupts")]
        InterruptF3 = 1 << 3,

        /// <summary>
        /// A change to or from state F8 interrupts.
        /// </summary>
        [Description("A change to or from state F8 interrupts")]
        InterruptF8 = 1 << 4,

        /// <summary>
        /// A move of the hook switch interrupts.
        /// </summary>
        [Description("A move of the hook switch interrupts")]
        InterruptHook = 1 << 5,

        /// <summary>
        /// A change to or from state F7 interrupts.
        /// </summary>
        [Description("A change to or from state F7 interrupts")]
        InterruptF7 = 1 << 6,
    }

    /// <summary>
    /// Bits of the multiframe register.
    /// </summary>
    [Flags]
    public enum Am79C30AMfBits : byte
    {
        /// <summary>
        /// Look for groups of line frames.
        /// </summary>
        [Description("Look for groups of line frames")]
        Enable = 1 << 0,

        /// <summary>
        /// S bits received interrupt.
        /// </summary>
        [Description("S bits received interrupt")]
        InterruptSData = 1 << 1,

        /// <summary>
        /// An empty Q buffer interrupts.
        /// </summary>
        [Description("An empty Q buffer interrupts")]
        InterruptQEmpty = 1 << 2,

        /// <summary>
        /// A change of grouping interrupts.
        /// </summary>
        [Description("A change of grouping interrupts")]
        InterruptSync = 1 << 3,

        /// <summary>
        /// The groups have been found (read only).
        /// </summary>
        [Description("The groups have been found (read only)")]
        Synchronized = 1 << 6,
    }

    /// <summary>
    /// Bits of the S-bit buffer; a read clears it.
    /// </summary>
    [Flags]
    public enum Am79C30AMfsbBits : byte
    {
        /// <summary>
        /// S bits received, S1 lowest.
        /// </summary>
        [Description("S bits received, S1 lowest")]
        SBits = 0x1F,

        /// <summary>
        /// New S bits are here.
        /// </summary>
        [Description("New S bits are here")]
        SDataAvailable = 1 << 5,

        /// <summary>
        /// The Q buffer can be filled.
        /// </summary>
        [Description("The Q buffer can be filled")]
        QEmpty = 1 << 6,

        /// <summary>
        /// The grouping was found or lost.
        /// </summary>
        [Description("The grouping was found or lost")]
        SyncChanged = 1 << 7,
    }

    /// <summary>
    /// Bits of the Q-bit buffer.
    /// </summary>
    [Flags]
    public enum Am79C30AMfqbBits : byte
    {
        /// <summary>
        /// Q bits to send, Q1 lowest.
        /// </summary>
        [Description("Q bits to send, Q1 lowest")]
        QBits = 0x0F,

        /// <summary>
        /// Q bit to send while no grouping is found.
        /// </summary>
        [Description("Q bit to send while no grouping is found")]
        QUnsynchronized = 1 << 4,
    }

    /// <summary>
    /// Bits of a channel switch register. 0 none, 1 B1, 2 B2, 3 Ba sound, 4 Bb and 5 Bc processor, 6 Bd, 7 Be, 8 Bf serial port.
    /// </summary>
    [Flags]
    public enum Am79C30AMcrBits : byte
    {
        /// <summary>
        /// Channel at one end.
        /// </summary>
        [Description("Channel at one end")]
        Port2 = 0x0F,

        /// <summary>
        /// Channel at the other end.
        /// </summary>
        [Description("Channel at the other end")]
        Port1 = 0xF0,
    }

    /// <summary>
    /// Bits of channel switch register 4.
    /// </summary>
    [Flags]
    public enum Am79C30AMcr4Bits : byte
    {
        /// <summary>
        /// A byte in Bb or Bc interrupts.
        /// </summary>
        [Description("A byte in Bb or Bc interrupts")]
        InterruptBChannel = 1 << 3,

        /// <summary>
        /// Bb sends its lowest bit first.
        /// </summary>
        [Description("Bb sends its lowest bit first")]
        ReverseBb = 1 << 4,

        /// <summary>
        /// Bc sends its lowest bit first.
        /// </summary>
        [Description("Bc sends its lowest bit first")]
        ReverseBc = 1 << 5,
    }

    /// <summary>
    /// Bits of sound mode register 1.
    /// </summary>
    [Flags]
    public enum Am79C30AMmr1Bits : byte
    {
        /// <summary>
        /// Sound code: 1 = A-law, 0 = mu-law.
        /// </summary>
        [Description("Sound code: 1 = A-law, 0 = mu-law")]
        ALaw = 1 << 0,

        /// <summary>
        /// GX is used.
        /// </summary>
        [Description("GX is used")]
        UseTransmitGain = 1 << 1,

        /// <summary>
        /// GR is used.
        /// </summary>
        [Description("GR is used")]
        UseReceiveGain = 1 << 2,

        /// <summary>
        /// GER is used.
        /// </summary>
        [Description("GER is used")]
        UseEarphoneGain = 1 << 3,

        /// <summary>
        /// The X filter is used.
        /// </summary>
        [Description("The X filter is used")]
        UseTransmitFilter = 1 << 4,

        /// <summary>
        /// The R filter is used.
        /// </summary>
        [Description("The R filter is used")]
        UseReceiveFilter = 1 << 5,

        /// <summary>
        /// STG is used.
        /// </summary>
        [Description("STG is used")]
        UseSidetone = 1 << 6,

        /// <summary>
        /// Played sound comes back as recorded sound.
        /// </summary>
        [Description("Played sound comes back as recorded sound")]
        DigitalLoop = 1 << 7,
    }

    /// <summary>
    /// Bits of sound mode register 2.
    /// </summary>
    [Flags]
    public enum Am79C30AMmr2Bits : byte
    {
        /// <summary>
        /// Sound input: 1 = AINB, 0 = AINA.
        /// </summary>
        [Description("Sound input: 1 = AINB, 0 = AINA")]
        InputB = 1 << 0,

        /// <summary>
        /// Sound output: 1 = loudspeaker, 0 = earphone.
        /// </summary>
        [Description("Sound output: 1 = loudspeaker, 0 = earphone")]
        Loudspeaker = 1 << 1,

        /// <summary>
        /// Two tones for dialling.
        /// </summary>
        [Description("Two tones for dialling")]
        TouchTones = 1 << 2,

        /// <summary>
        /// Single tone.
        /// </summary>
        [Description("Single tone")]
        ToneGenerator = 1 << 3,

        /// <summary>
        /// Ringing tone.
        /// </summary>
        [Description("Ringing tone")]
        Ringer = 1 << 4,

        /// <summary>
        /// Low hum is not filtered away.
        /// </summary>
        [Description("Low hum is not filtered away")]
        DisableHighPass = 1 << 5,

        /// <summary>
        /// The recorder does not correct its zero level.
        /// </summary>
        [Description("The recorder does not correct its zero level")]
        DisableAutoZero = 1 << 6,
    }

    /// <summary>
    /// Bits of D-channel mode register 1.
    /// </summary>
    [Flags]
    public enum Am79C30ADmr1Bits : byte
    {
        /// <summary>
        /// Room for data to send interrupts.
        /// </summary>
        [Description("Room for data to send interrupts")]
        InterruptTransmit = 1 << 0,

        /// <summary>
        /// Data received interrupts.
        /// </summary>
        [Description("Data received interrupts")]
        InterruptReceive = 1 << 1,

        /// <summary>
        /// TAR is put on packets.
        /// </summary>
        [Description("TAR is put on packets")]
        UseTransmitAddress = 1 << 2,

        /// <summary>
        /// The end of a received packet interrupts.
        /// </summary>
        [Description("The end of a received packet interrupts")]
        InterruptPacketEnd = 1 << 3,

        /// <summary>
        /// Which address sets are used, set 1 lowest.
        /// </summary>
        [Description("Which address sets are used, set 1 lowest")]
        UseAddressSets = 0xF0,
    }

    /// <summary>
    /// Bits of D-channel mode register 2.
    /// </summary>
    [Flags]
    public enum Am79C30ADmr2Bits : byte
    {
        /// <summary>
        /// A packet given up by the sender interrupts.
        /// </summary>
        [Description("A packet given up by the sender interrupts")]
        InterruptAbort = 1 << 0,

        /// <summary>
        /// A packet that is no whole number of bytes interrupts.
        /// </summary>
        [Description("A packet that is no whole number of bytes interrupts")]
        InterruptOddBits = 1 << 1,

        /// <summary>
        /// A collision interrupts.
        /// </summary>
        [Description("A collision interrupts")]
        InterruptCollision = 1 << 2,

        /// <summary>
        /// A wrong checksum interrupts.
        /// </summary>
        [Description("A wrong checksum interrupts")]
        InterruptChecksum = 1 << 3,

        /// <summary>
        /// An overflow error interrupts.
        /// </summary>
        [Description("An overflow error interrupts")]
        InterruptTooLong = 1 << 4,

        /// <summary>
        /// An underflow error interrupts.
        /// </summary>
        [Description("An underflow error interrupts")]
        InterruptTooShort = 1 << 5,

        /// <summary>
        /// Data received but not fetched in time interrupts.
        /// </summary>
        [Description("Data received but not fetched in time interrupts")]
        InterruptOverrun = 1 << 6,

        /// <summary>
        /// Data to send that came too late interrupts.
        /// </summary>
        [Description("Data to send that came too late interrupts")]
        InterruptUnderrun = 1 << 7,
    }

    /// <summary>
    /// Bits of D-channel mode register 3.
    /// </summary>
    [Flags]
    public enum Am79C30ADmr3Bits : byte
    {
        /// <summary>
        /// A packet with a wanted address interrupts.
        /// </summary>
        [Description("A packet with a wanted address interrupts")]
        InterruptAddress = 1 << 0,

        /// <summary>
        /// The end of a sent packet interrupts.
        /// </summary>
        [Description("The end of a sent packet interrupts")]
        InterruptSent = 1 << 1,

        /// <summary>
        /// The last byte of a received packet interrupts.
        /// </summary>
        [Description("The last byte of a received packet interrupts")]
        InterruptLastReceived = 1 << 2,

        /// <summary>
        /// A received byte interrupts.
        /// </summary>
        [Description("A received byte interrupts")]
        InterruptByteReady = 1 << 3,

        /// <summary>
        /// The last byte of a sent packet interrupts.
        /// </summary>
        [Description("The last byte of a sent packet interrupts")]
        InterruptLastSent = 1 << 4,

        /// <summary>
        /// An empty place in the send buffer interrupts.
        /// </summary>
        [Description("An empty place in the send buffer interrupts")]
        InterruptBufferFree = 1 << 5,

        /// <summary>
        /// A lost packet interrupts.
        /// </summary>
        [Description("A lost packet interrupts")]
        InterruptLost = 1 << 6,

        /// <summary>
        /// The checksum is handed over with the packet.
        /// </summary>
        [Description("The checksum is handed over with the packet")]
        KeepChecksum = 1 << 7,
    }

    /// <summary>
    /// Bits of D-channel mode register 4.
    /// </summary>
    [Flags]
    public enum Am79C30ADmr4Bits : byte
    {
        /// <summary>
        /// Bytes received before an interrupt: 1, 2, 4 or 8.
        /// </summary>
        [Description("Bytes received before an interrupt: 1, 2, 4 or 8")]
        ReceiveLevel = 0x03,

        /// <summary>
        /// Empty places before an interrupt: 1, 2, 4 or 8.
        /// </summary>
        [Description("Empty places before an interrupt: 1, 2, 4 or 8")]
        TransmitLevel = 0x0C,

        /// <summary>
        /// Flags are sent between packets.
        /// </summary>
        [Description("Flags are sent between packets")]
        FlagFill = 1 << 4,

        /// <summary>
        /// Address bytes compared: 0 = both, 1 = first, 2 = second.
        /// </summary>
        [Description("Address bytes compared: 0 = both, 1 = first, 2 = second")]
        AddressBytes = 0x60,

        /// <summary>
        /// The command/response bit must match too.
        /// </summary>
        [Description("The command/response bit must match too")]
        CompareResponseBit = 1 << 7,
    }

    /// <summary>
    /// Bits of the address status register.
    /// </summary>
    [Flags]
    public enum Am79C30AAsrBits : byte
    {
        /// <summary>
        /// Address sets that matched, set 1 lowest.
        /// </summary>
        [Description("Address sets that matched, set 1 lowest")]
        MatchedSets = 0x0F,
    }
}
