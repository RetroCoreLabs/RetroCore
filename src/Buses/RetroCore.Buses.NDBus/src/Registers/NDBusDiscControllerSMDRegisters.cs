//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-11.020.01 SMD Disk Controller: sec 2 to 2.8 (pages 17 to 27); cards 3043 and 3044
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the storage module disc controller.
    /// </summary>
    public enum NDBusSmdRegister
    {
        /// <summary>
        /// Read memory address, or word count when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+0: read memory address, or word count when bit 15 of the control word is 1; 24 bits in two reads, the low 16 bits first")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMemoryAddress = 0,

        /// <summary>
        /// Load memory address.
        /// </summary>
        [Description("IOX base+1: load memory address; 24 bits in two loads, the high 8 bits first")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadMemoryAddress = 1,

        /// <summary>
        /// Read seek condition, or ECC count when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+2: read seek condition, or ECC count when bit 15 of the control word is 1")]
        [ChipRegisterBits(typeof(NDBusSmdSeekConditionBits), Access = RegisterAccess.ReadOnly)]
        ReadSeekCondition = 2,

        /// <summary>
        /// Load block address I, or block address II when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+3: load block address I, or block address II when bit 15 of the control word is 1")]
        [ChipRegisterBits(typeof(NDBusSmdBlockAddressBits), Access = RegisterAccess.WriteOnly)]
        LoadBlockAddress = 3,

        /// <summary>
        /// Read status register, or ECC pattern when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+4: read status register, or ECC pattern when bit 15 of the control word is 1; also clears the first or second word flip-flops")]
        [ChipRegisterBits(typeof(NDBusSmdStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadStatusRegister = 4,

        /// <summary>
        /// Load control word.
        /// </summary>
        [Description("IOX base+5: load control word")]
        [ChipRegisterBits(typeof(NDBusSmdControlBits), Access = RegisterAccess.WriteOnly)]
        LoadControlWord = 5,

        /// <summary>
        /// Read block address I, or block address II when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+6: read block address I, or block address II when bit 15 of the control word is 1")]
        [ChipRegisterBits(typeof(NDBusSmdBlockAddressBits), Access = RegisterAccess.ReadOnly)]
        ReadBlockAddress = 6,

        /// <summary>
        /// Load word count, 24 bits in two loads with the high 8 bits first, or ECC control when bit 15 of the control word is 1.
        /// </summary>
        [Description("IOX base+7: load word count, 24 bits in two loads with the high 8 bits first, or ECC control when bit 15 of the control word is 1")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadWordCount = 7,
    }

    /// <summary>
    /// Seek condition register of the storage module disc controller.
    /// </summary>
    [Flags]
    public enum NDBusSmdSeekConditionBits : ushort
    {
        /// <summary>
        /// Seek complete on unit 0.
        /// </summary>
        [Description("Bit 0: seek complete on unit 0")]
        SeekCompleteUnit0 = 1 << 0,

        /// <summary>
        /// Seek complete on unit 1.
        /// </summary>
        [Description("Bit 1: seek complete on unit 1")]
        SeekCompleteUnit1 = 1 << 1,

        /// <summary>
        /// Seek complete on unit 2.
        /// </summary>
        [Description("Bit 2: seek complete on unit 2")]
        SeekCompleteUnit2 = 1 << 2,

        /// <summary>
        /// Seek complete on unit 3.
        /// </summary>
        [Description("Bit 3: seek complete on unit 3")]
        SeekCompleteUnit3 = 1 << 3,

        /// <summary>
        /// The selected unit.
        /// </summary>
        [Description("Bits 8 and 9: the selected unit")]
        UnitSelect = 3 << 8,

        /// <summary>
        /// Seek error.
        /// </summary>
        [Description("Bit 11: seek error")]
        SeekError = 1 << 11,

        /// <summary>
        /// Always 1.
        /// </summary>
        [Description("Bit 12: always 1; it is always 0 on the NORD-10 controller")]
        AlwaysOne = 1 << 12,

        /// <summary>
        /// The data error can be corrected with the ECC.
        /// </summary>
        [Description("Bit 13: the data error can be corrected with the ECC")]
        EccCorrectable = 1 << 13,

        /// <summary>
        /// ECC parity error.
        /// </summary>
        [Description("Bit 14: ECC parity error")]
        EccParityError = 1 << 14,

        /// <summary>
        /// The error is in the address field.
        /// </summary>
        [Description("Bit 15: the error is in the address field")]
        AddressField = 1 << 15,
    }

    /// <summary>
    /// Status register of the storage module disc controller.
    /// </summary>
    [Flags]
    public enum NDBusSmdStatusBits : ushort
    {
        /// <summary>
        /// Controller not active, interrupt enabled.
        /// </summary>
        [Description("Bit 0: controller not active, interrupt enabled")]
        ReadyInterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled.
        /// </summary>
        [Description("Bit 1: error interrupt enabled")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Controller active.
        /// </summary>
        [Description("Bit 2: controller active")]
        ControllerActive = 1 << 2,

        /// <summary>
        /// Controller finished with a device operation.
        /// </summary>
        [Description("Bit 3: controller finished with a device operation")]
        OperationFinished = 1 << 3,

        /// <summary>
        /// Inclusive OR of the error bits 5 to 13.
        /// </summary>
        [Description("Bit 4: inclusive OR of the error bits 5 to 13")]
        ErrorSummary = 1 << 4,

        /// <summary>
        /// Illegal load.
        /// </summary>
        [Description("Bit 5: illegal load")]
        IllegalLoad = 1 << 5,

        /// <summary>
        /// Time out.
        /// </summary>
        [Description("Bit 6: time out")]
        TimeOut = 1 << 6,

        /// <summary>
        /// Hardware error.
        /// </summary>
        [Description("Bit 7: hardware error")]
        HardwareError = 1 << 7,

        /// <summary>
        /// Address mismatch.
        /// </summary>
        [Description("Bit 8: address mismatch")]
        AddressMismatch = 1 << 8,

        /// <summary>
        /// Data error.
        /// </summary>
        [Description("Bit 9: data error")]
        DataError = 1 << 9,

        /// <summary>
        /// Compare error.
        /// </summary>
        [Description("Bit 10: compare error")]
        CompareError = 1 << 10,

        /// <summary>
        /// DMA channel error.
        /// </summary>
        [Description("Bit 11: DMA channel error")]
        DmaChannelError = 1 << 11,

        /// <summary>
        /// Abnormal completion.
        /// </summary>
        [Description("Bit 12: abnormal completion")]
        AbnormalCompletion = 1 << 12,

        /// <summary>
        /// Disc unit not ready.
        /// </summary>
        [Description("Bit 13: disc unit not ready")]
        DiscUnitNotReady = 1 << 13,

        /// <summary>
        /// On cylinder.
        /// </summary>
        [Description("Bit 14: on cylinder")]
        OnCylinder = 1 << 14,

        /// <summary>
        /// Bit 15 of the control word.
        /// </summary>
        [Description("Bit 15: bit 15 of the control word; 1 means this word is the ECC pattern, with the pattern in bits 0 to 10")]
        EccPatternBank = 1 << 15,
    }

    /// <summary>
    /// Control word of the storage module disc controller.
    /// </summary>
    [Flags]
    public enum NDBusSmdControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on controller not active.
        /// </summary>
        [Description("Bit 0: enable interrupt on controller not active")]
        EnableReadyInterrupt = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors.
        /// </summary>
        [Description("Bit 1: enable interrupt on errors")]
        EnableErrorInterrupt = 1 << 1,

        /// <summary>
        /// Activate controller.
        /// </summary>
        [Description("Bit 2: activate controller")]
        Activate = 1 << 2,

        /// <summary>
        /// Test mode.
        /// </summary>
        [Description("Bit 3: test mode")]
        TestMode = 1 << 3,

        /// <summary>
        /// Device clear.
        /// </summary>
        [Description("Bit 4: device clear")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// Unit select.
        /// </summary>
        [Description("Bits 7 and 8: unit select")]
        UnitSelect = 3 << 7,

        /// <summary>
        /// Marginal recovery cycle.
        /// </summary>
        [Description("Bit 10: marginal recovery cycle")]
        MarginalRecovery = 1 << 10,

        /// <summary>
        /// Operation.
        /// </summary>
        [Description("Bits 11 to 14: operation; 0 read, 1 write, 2 read parity, 3 compare, 4 initiate seek, 5 write format, 6 seek complete search, 7 return to zero, 8 run ECC, 9 select or release")]
        DeviceOperation = 15 << 11,

        /// <summary>
        /// Selects the second bank of registers.
        /// </summary>
        [Description("Bit 15: selects the second bank of registers")]
        RegisterMultiplex = 1 << 15,
    }

    /// <summary>
    /// Block address I of the storage module disc controller; block address II is the cylinder in the whole word.
    /// </summary>
    [Flags]
    public enum NDBusSmdBlockAddressBits : ushort
    {
        /// <summary>
        /// Sector.
        /// </summary>
        [Description("Bits 0 to 7: sector")]
        Sector = 255 << 0,

        /// <summary>
        /// Surface.
        /// </summary>
        [Description("Bits 8 to 15: surface")]
        Surface = 255 << 8,
    }
}
