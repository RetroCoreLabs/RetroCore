//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-11.015.01 Winchester Disk Controller: sec 3.1 to 3.5 (pages 15 to 19); sec 7.9 and 7.11 for status bit 12; cards 3041 (5.25 inch) and 3038 (8 inch)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the Winchester disc controller.
    /// </summary>
    public enum NDBusWinchesterRegister
    {
        /// <summary>
        /// Read memory address.
        /// </summary>
        [Description("IOX base+0: read memory address; 24 bits in two reads, the low 16 bits first")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMemoryAddress = 0,

        /// <summary>
        /// Load memory address.
        /// </summary>
        [Description("IOX base+1: load memory address; 24 bits in two loads, the high 8 bits first")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadMemoryAddress = 1,

        /// <summary>
        /// Read sector counter.
        /// </summary>
        [Description("IOX base+2: read sector counter; the manual says this register number is not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadSectorCounter = 2,

        /// <summary>
        /// Load block address.
        /// </summary>
        [Description("IOX base+3: load block address; sector and cylinder")]
        [ChipRegisterBits(typeof(NDBusWinchesterBlockAddressBits), Access = RegisterAccess.WriteOnly)]
        LoadBlockAddress = 3,

        /// <summary>
        /// Read status register.
        /// </summary>
        [Description("IOX base+4: read status register; also clears the first or second word flip-flops")]
        [ChipRegisterBits(typeof(NDBusWinchesterStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadStatusRegister = 4,

        /// <summary>
        /// Load control word.
        /// </summary>
        [Description("IOX base+5: load control word")]
        [ChipRegisterBits(typeof(NDBusWinchesterControlBits), Access = RegisterAccess.WriteOnly)]
        LoadControlWord = 5,

        /// <summary>
        /// Read block address.
        /// </summary>
        [Description("IOX base+6: read block address")]
        [ChipRegisterBits(typeof(NDBusWinchesterBlockAddressBits), Access = RegisterAccess.ReadOnly)]
        ReadBlockAddress = 6,

        /// <summary>
        /// Load word count, or the number of steps for a seek.
        /// </summary>
        [Description("IOX base+7: load word count, or the number of steps for a seek")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadWordCount = 7,
    }

    /// <summary>
    /// Status register of the Winchester disc controller.
    /// </summary>
    [Flags]
    public enum NDBusWinchesterStatusBits : ushort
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
        /// Inclusive OR of the error bits.
        /// </summary>
        [Description("Bit 4: inclusive OR of the error bits")]
        ErrorSummary = 1 << 4,

        /// <summary>
        /// On card 3041 a read or write was tried during return to zero.
        /// </summary>
        [Description("Bit 5: on card 3041 a read or write was tried during return to zero; not used and 0 on card 3038")]
        TransferDuringReturnToZero = 1 << 5,

        /// <summary>
        /// Time out.
        /// </summary>
        [Description("Bit 6: time out")]
        TimeOut = 1 << 6,

        /// <summary>
        /// Disc fault or missing clocks.
        /// </summary>
        [Description("Bit 7: disc fault or missing clocks")]
        DiscFault = 1 << 7,

        /// <summary>
        /// Address mismatch.
        /// </summary>
        [Description("Bit 8: address mismatch")]
        AddressMismatch = 1 << 8,

        /// <summary>
        /// CRC error.
        /// </summary>
        [Description("Bit 9: CRC error")]
        CrcError = 1 << 9,

        /// <summary>
        /// Compare error.
        /// </summary>
        [Description("Bit 10: compare error")]
        CompareError = 1 << 10,

        /// <summary>
        /// FIFO over-run or under-run, or DMA channel error.
        /// </summary>
        [Description("Bit 11: FIFO over-run or under-run, or DMA channel error")]
        DmaChannelError = 1 << 11,

        /// <summary>
        /// Not used according to section 3.5.
        /// </summary>
        [Description("Bit 12: not used according to section 3.5; on card 3041 it is the track 0 line of the drive, section 7.11")]
        Track0 = 1 << 12,

        /// <summary>
        /// Always 1 on card 3041.
        /// </summary>
        [Description("Bit 13: always 1 on card 3041; read or write gate active on card 3038")]
        CardTypeOrGateActive = 1 << 13,

        /// <summary>
        /// On cylinder.
        /// </summary>
        [Description("Bit 14: on cylinder")]
        OnCylinder = 1 << 14,

        /// <summary>
        /// Always 0.
        /// </summary>
        [Description("Bit 15: always 0; tells this controller from the 10 megabyte controller")]
        AlwaysZero = 1 << 15,
    }

    /// <summary>
    /// Control word of the Winchester disc controller.
    /// </summary>
    [Flags]
    public enum NDBusWinchesterControlBits : ushort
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
        /// Head select.
        /// </summary>
        [Description("Bits 5 to 8: head select; in operation 6 on card 3038 bit 5 is data strobe early, bit 6 data strobe late and bit 7 reduced write current")]
        HeadSelect = 15 << 5,

        /// <summary>
        /// Unit select.
        /// </summary>
        [Description("Bit 9: unit select")]
        UnitSelect = 1 << 9,

        /// <summary>
        /// Device operation, 0 to 7.
        /// </summary>
        [Description("Bits 11 to 13: device operation, 0 to 7")]
        DeviceOperation = 7 << 11,

        /// <summary>
        /// Seek direction.
        /// </summary>
        [Description("Bit 14: seek direction; 0 is towards cylinder 0")]
        SeekDirection = 1 << 14,

        /// <summary>
        /// Bad track.
        /// </summary>
        [Description("Bit 15: bad track")]
        BadTrack = 1 << 15,
    }

    /// <summary>
    /// Block address of the Winchester disc controller.
    /// </summary>
    [Flags]
    public enum NDBusWinchesterBlockAddressBits : ushort
    {
        /// <summary>
        /// Sector.
        /// </summary>
        [Description("Bits 0 to 4: sector")]
        Sector = 31 << 0,

        /// <summary>
        /// Cylinder.
        /// </summary>
        [Description("Bits 5 to 15: cylinder")]
        Cylinder = 2047 << 5,
    }
}
