//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, 3704 and 3705 Communications Controllers Principles of Operation, GC30-3004-6, October 1979, appendix B: Type 2 and Type 3 CA input p.B-26 to B-31, output p.B-31 to B-35
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// The external registers of the channel adapter, by the number in the Input and Output instructions.
    /// </summary>
    public enum Type2ChannelAdapterRegister
    {
        /// <summary>
        /// X'50' INCWAR.
        /// </summary>
        [Description("X'50' INCWAR: address of the control word for the next channel Write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        InboundControlWordAddress = 0x50,

        /// <summary>
        /// X'51' OUTCWAR.
        /// </summary>
        [Description("X'51' OUTCWAR: address of the control word for the next channel Read")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        OutboundControlWordAddress = 0x51,

        /// <summary>
        /// X'52' CWCNT.
        /// </summary>
        [Description("X'52' CWCNT: bytes left of the last control word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ByteCount = 0x52,

        /// <summary>
        /// X'53' CASNSR.
        /// </summary>
        [Description("X'53' CASNSR: sense byte, and the top address bits")]
        [ChipRegisterBits(typeof(Type2SenseBits), Access = RegisterAccess.ReadWrite)]
        Sense = 0x53,

        /// <summary>
        /// X'54' CASTR.
        /// </summary>
        [Description("X'54' CASTR: status byte for the channel")]
        [ChipRegisterBits(typeof(Type2StatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x54,

        /// <summary>
        /// X'55' CACR.
        /// </summary>
        [Description("X'55' CACR: control latches")]
        [ChipRegisterBits(typeof(Type2ControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x55,

        /// <summary>
        /// X'56' CACHKR.
        /// </summary>
        [Description("X'56' CACHKR: check latches (read) / Reset of the control latches (write)")]
        [ChipRegisterBits(typeof(Type2CheckBits), Access = RegisterAccess.ReadWrite)]
        Check = 0x56,

        /// <summary>
        /// X'57' CAMR.
        /// </summary>
        [Description("X'57' CAMR: mode register; reads 0")]
        [ChipRegisterBits(typeof(Type2ModeBits), Access = RegisterAccess.WriteOnly)]
        Mode = 0x57,

        /// <summary>
        /// X'58' CBODR.
        /// </summary>
        [Description("X'58' CBODR: channel bus out for diagnosis")]
        [ChipRegisterBits(typeof(Type2BusOutBits), Access = RegisterAccess.ReadWrite)]
        BusOut = 0x58,

        /// <summary>
        /// X'59' CSAR.
        /// </summary>
        [Description("X'59' CSAR: storage address of the transfer, low 16 bits")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CycleStealAddress = 0x59,

        /// <summary>
        /// X'5A' CADB.
        /// </summary>
        [Description("X'5A' CADB: the two data bytes, or a nonstandard command in the high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DataBuffer = 0x5A,

        /// <summary>
        /// X'5C' CMDR.
        /// </summary>
        [Description("X'5C' CMDR: the channel command and the kind of the last control word")]
        [ChipRegisterBits(typeof(Type2CommandBits), Access = RegisterAccess.ReadOnly)]
        Command = 0x5C,
    }

    /// <summary>
    /// External register X'53'.
    /// </summary>
    [Flags]
    public enum Type2SenseBits : ushort
    {
        /// <summary>
        /// Byte X of the cycle steal address, storage address bits above 16.
        /// </summary>
        [Description("Byte X of the cycle steal address, storage address bits above 16")]
        AddressTop = 15 << 0,

        /// <summary>
        /// The adapter or the program ended the operation early.
        /// </summary>
        [Description("The adapter or the program ended the operation early")]
        Abort = 1 << 8,

        /// <summary>
        /// No control program has been loaded.
        /// </summary>
        [Description("No control program has been loaded")]
        NotInitialized = 1 << 9,

        /// <summary>
        /// Data check, set by the program.
        /// </summary>
        [Description("Data check, set by the program")]
        DataCheck = 1 << 11,

        /// <summary>
        /// A fault inside the controller.
        /// </summary>
        [Description("A fault inside the controller; never set here")]
        EquipmentCheck = 1 << 12,

        /// <summary>
        /// Wrong parity from the channel.
        /// </summary>
        [Description("Wrong parity from the channel; never set here")]
        BusOutCheck = 1 << 13,

        /// <summary>
        /// A programming error, or the controller has stopped.
        /// </summary>
        [Description("A programming error, or the controller has stopped")]
        InterventionRequired = 1 << 14,

        /// <summary>
        /// The channel command is not a valid one.
        /// </summary>
        [Description("The channel command is not a valid one")]
        CommandReject = 1 << 15,
    }

    /// <summary>
    /// External register X'54'.
    /// </summary>
    [Flags]
    public enum Type2StatusBits : ushort
    {
        /// <summary>
        /// Unit exception.
        /// </summary>
        [Description("Unit exception")]
        UnitException = 1 << 8,

        /// <summary>
        /// Unit check.
        /// </summary>
        [Description("Unit check: the sense byte tells more")]
        UnitCheck = 1 << 9,

        /// <summary>
        /// Device end.
        /// </summary>
        [Description("Device end: the controller is done with the command")]
        DeviceEnd = 1 << 10,

        /// <summary>
        /// Channel end.
        /// </summary>
        [Description("Channel end: the data has been moved")]
        ChannelEnd = 1 << 11,

        /// <summary>
        /// Busy.
        /// </summary>
        [Description("Busy")]
        Busy = 1 << 12,

        /// <summary>
        /// Status modifier.
        /// </summary>
        [Description("Status modifier")]
        StatusModifier = 1 << 14,

        /// <summary>
        /// Attention.
        /// </summary>
        [Description("Attention")]
        Attention = 1 << 15,
    }

    /// <summary>
    /// External register X'55' as read.
    /// </summary>
    [Flags]
    public enum Type2ControlBits : ushort
    {
        /// <summary>
        /// Channel adapter 1 is selected.
        /// </summary>
        [Description("Channel adapter 1 is selected")]
        Adapter1Selected = 1 << 0,

        /// <summary>
        /// Channel adapter 2 is selected.
        /// </summary>
        [Description("Channel adapter 2 is selected; never set here, it is not installed")]
        Adapter2Selected = 1 << 1,

        /// <summary>
        /// A Read was accepted and its device end is not yet taken.
        /// </summary>
        [Description("A Read was accepted and its device end is not yet taken")]
        ReadRemember = 1 << 2,

        /// <summary>
        /// The channel gave a selective or system reset.
        /// </summary>
        [Description("The channel gave a selective or system reset")]
        SystemReset = 1 << 4,

        /// <summary>
        /// The channel stopped the operation or disconnected.
        /// </summary>
        [Description("The channel stopped the operation or disconnected")]
        ChannelStop = 1 << 5,

        /// <summary>
        /// A Write Break was accepted and its device end is not yet taken.
        /// </summary>
        [Description("A Write Break was accepted and its device end is not yet taken")]
        WriteBreakRemember = 1 << 6,

        /// <summary>
        /// The channel chains commands.
        /// </summary>
        [Description("The channel chains commands")]
        CommandChaining = 1 << 7,

        /// <summary>
        /// A channel command is being carried out.
        /// </summary>
        [Description("A channel command is being carried out")]
        Active = 1 << 8,

        /// <summary>
        /// The program has asked for attention status.
        /// </summary>
        [Description("The program has asked for attention status")]
        ProgramAttention = 1 << 9,

        /// <summary>
        /// The program has ended the operation and level 3 follows.
        /// </summary>
        [Description("The program has ended the operation and level 3 follows")]
        ProgramAbort = 1 << 10,

        /// <summary>
        /// The program has asked for a level 3 interrupt.
        /// </summary>
        [Description("The program has asked for a level 3 interrupt")]
        ProgramLevel3 = 1 << 11,

        /// <summary>
        /// OUTCWAR points to a valid control word.
        /// </summary>
        [Description("OUTCWAR points to a valid control word")]
        OutboundValid = 1 << 12,

        /// <summary>
        /// INCWAR points to a valid control word.
        /// </summary>
        [Description("INCWAR points to a valid control word")]
        InboundValid = 1 << 13,

        /// <summary>
        /// The last control word had the zero count override flag.
        /// </summary>
        [Description("The last control word had the zero count override flag")]
        ZeroCountOverride = 1 << 14,

        /// <summary>
        /// The adapter is off the channel for diagnosis.
        /// </summary>
        [Description("The adapter is off the channel for diagnosis")]
        DiagnosticWrap = 1 << 15,
    }

    /// <summary>
    /// External register X'56' as read. Only bits 15 to 13 can come on here.
    /// </summary>
    [Flags]
    public enum Type2CheckBits : ushort
    {
        /// <summary>
        /// A storage address outside the storage or protected.
        /// </summary>
        [Description("A storage address outside the storage or protected")]
        CycleStealAddressCheck = 1 << 13,

        /// <summary>
        /// A control word of the wrong direction, or with count 0.
        /// </summary>
        [Description("A control word of the wrong direction, or with count 0")]
        InvalidControlWord = 1 << 14,

        /// <summary>
        /// A control word address above 64K.
        /// </summary>
        [Description("A control word address above 64K")]
        InvalidControlWordAddress = 1 << 15,
    }

    /// <summary>
    /// External register X'57', write only.
    /// </summary>
    [Flags]
    public enum Type2ModeBits : ushort
    {
        /// <summary>
        /// 1 = go off the channel for diagnosis, 0 = on the channel.
        /// </summary>
        [Description("1 = go off the channel for diagnosis, 0 = on the channel")]
        SetDiagnosticWrap = 1 << 0,

        /// <summary>
        /// Reset the channel stop latch.
        /// </summary>
        [Description("Reset the channel stop latch")]
        ResetChannelStop = 1 << 1,

        /// <summary>
        /// Reset the system reset latch.
        /// </summary>
        [Description("Reset the system reset latch")]
        ResetSystemReset = 1 << 2,

        /// <summary>
        /// 1 = select channel adapter 1, 0 = adapter 2.
        /// </summary>
        [Description("1 = select channel adapter 1, 0 = adapter 2")]
        SelectAdapter1 = 1 << 3,

        /// <summary>
        /// Reset the level 3 interrupt request.
        /// </summary>
        [Description("Reset the level 3 interrupt request")]
        ResetLevel3 = 1 << 4,

        /// <summary>
        /// Reset the level 1 interrupt request and the check latches.
        /// </summary>
        [Description("Reset the level 1 interrupt request and the check latches")]
        ResetLevel1 = 1 << 5,

        /// <summary>
        /// End the operation with the abort sense bit.
        /// </summary>
        [Description("End the operation with the abort sense bit")]
        SetProgramAbort = 1 << 6,

        /// <summary>
        /// Ask for a level 3 interrupt.
        /// </summary>
        [Description("Ask for a level 3 interrupt")]
        SetLevel3 = 1 << 7,

        /// <summary>
        /// Set the not-initialized sense bit.
        /// </summary>
        [Description("Set the not-initialized sense bit")]
        SetNotInitialized = 1 << 8,

        /// <summary>
        /// 1 = answer Sense with unit exception while loading, 0 = stop doing so.
        /// </summary>
        [Description("1 = answer Sense with unit exception while loading, 0 = stop doing so")]
        SetIplUnitException = 1 << 9,

        /// <summary>
        /// Reset the sense unit exception latch, in diagnosis only.
        /// </summary>
        [Description("Reset the sense unit exception latch, in diagnosis only")]
        ResetSenseUnitException = 1 << 10,

        /// <summary>
        /// Set unit check status while loading.
        /// </summary>
        [Description("Set unit check status while loading")]
        SetIplUnitCheck = 1 << 11,

        /// <summary>
        /// Set device end status.
        /// </summary>
        [Description("Set device end status")]
        SetDeviceEnd = 1 << 12,

        /// <summary>
        /// Set channel end status while loading.
        /// </summary>
        [Description("Set channel end status while loading")]
        SetIplChannelEnd = 1 << 14,

        /// <summary>
        /// End a Sense with unit exception.
        /// </summary>
        [Description("End a Sense with unit exception (with engineering change 318882)")]
        SetSenseUnitException = 1 << 15,
    }

    /// <summary>
    /// External register X'58' as read.
    /// </summary>
    [Flags]
    public enum Type2BusOutBits : ushort
    {
        /// <summary>
        /// Byte X of the cycle steal address, on models with short addresses.
        /// </summary>
        [Description("Byte X of the cycle steal address, on models with short addresses")]
        AddressTop = 3 << 0,

        /// <summary>
        /// Channel interface A is enabled.
        /// </summary>
        [Description("Channel interface A is enabled")]
        InterfaceAEnabled = 1 << 3,

        /// <summary>
        /// The channel's bus out lines, in diagnosis only.
        /// </summary>
        [Description("The channel's bus out lines, in diagnosis only")]
        BusOut = 255 << 8,
    }

    /// <summary>
    /// External register X'5C'.
    /// </summary>
    [Flags]
    public enum Type2CommandBits : ushort
    {
        /// <summary>
        /// The command is Write IPL.
        /// </summary>
        [Description("The command is Write IPL (X'05')")]
        WriteIpl = 1 << 0,

        /// <summary>
        /// The command is a nonstandard one, found in X'5A'.
        /// </summary>
        [Description("The command is a nonstandard one, found in X'5A'")]
        Nonstandard = 1 << 3,

        /// <summary>
        /// The last control word was a transfer in channel.
        /// </summary>
        [Description("The last control word was a transfer in channel")]
        TransferInChannel = 1 << 4,

        /// <summary>
        /// The last control word was an IN.
        /// </summary>
        [Description("The last control word was an IN")]
        In = 1 << 5,

        /// <summary>
        /// The last control word was an OUT STOP.
        /// </summary>
        [Description("The last control word was an OUT STOP")]
        OutStop = 1 << 6,

        /// <summary>
        /// The last control word was an OUT.
        /// </summary>
        [Description("The last control word was an OUT")]
        Out = 1 << 7,

        /// <summary>
        /// The command is Write Break.
        /// </summary>
        [Description("The command is Write Break (X'09')")]
        WriteBreak = 1 << 9,

        /// <summary>
        /// The command is Sense.
        /// </summary>
        [Description("The command is Sense (X'04')")]
        Sense = 1 << 11,

        /// <summary>
        /// The command is No-operation.
        /// </summary>
        [Description("The command is No-operation (X'03')")]
        NoOperation = 1 << 12,

        /// <summary>
        /// The command is Read.
        /// </summary>
        [Description("The command is Read (X'02')")]
        Read = 1 << 13,

        /// <summary>
        /// The command is Write.
        /// </summary>
        [Description("The command is Write (X'01')")]
        Write = 1 << 14,

        /// <summary>
        /// The command is Test I/O.
        /// </summary>
        [Description("The command is Test I/O (X'00')")]
        TestIo = 1 << 15,
    }
}
