//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-11.010.01 NORD-10 Hawk Disk Controller: sec 1.1 and 1.2 (pages 8 to 10), sec 3.1 (block address), sec 6 (status), sec 7 (control word, page 52)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the 10 megabyte cartridge disc controller.
    /// </summary>
    public enum NDBusHawkRegister
    {
        /// <summary>
        /// Read memory address.
        /// </summary>
        [Description("IOX base+0: read memory address; the low 16 bits of the address of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadCoreAddress = 0,

        /// <summary>
        /// Load memory address.
        /// </summary>
        [Description("IOX base+1: load memory address; the low 16 bits, bits 16 and 17 are in the control word")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadCoreAddress = 1,

        /// <summary>
        /// Read sector counter.
        /// </summary>
        [Description("IOX base+2: read sector counter; the sector now under the heads")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadSectorCounter = 2,

        /// <summary>
        /// Load block address.
        /// </summary>
        [Description("IOX base+3: load block address; sector, surface, cylinder and disc")]
        [ChipRegisterBits(typeof(NDBusHawkBlockAddressBits), Access = RegisterAccess.WriteOnly)]
        LoadBlockAddress = 3,

        /// <summary>
        /// Read status register.
        /// </summary>
        [Description("IOX base+4: read status register")]
        [ChipRegisterBits(typeof(NDBusHawkStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatusRegister = 4,

        /// <summary>
        /// Load control word.
        /// </summary>
        [Description("IOX base+5: load control word")]
        [ChipRegisterBits(typeof(NDBusHawkControlBits), Access = RegisterAccess.WriteOnly)]
        LoadControlWord = 5,

        /// <summary>
        /// Read block address.
        /// </summary>
        [Description("IOX base+6: read block address; the manual gives it for test mode only")]
        [ChipRegisterBits(typeof(NDBusHawkBlockAddressBits), Access = RegisterAccess.ReadOnly)]
        ReadBlockAddress = 6,

        /// <summary>
        /// Load word counter.
        /// </summary>
        [Description("IOX base+7: load word counter; the number of words to transfer")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadWordCounter = 7,
    }

    /// <summary>
    /// Status register of the 10 megabyte cartridge disc controller.
    /// </summary>
    [Flags]
    public enum NDBusHawkStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer, interrupt enabled.
        /// </summary>
        [Description("Bit 0: ready for transfer, interrupt enabled")]
        ReadyInterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled.
        /// </summary>
        [Description("Bit 1: error interrupt enabled")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active.
        /// </summary>
        [Description("Bit 2: device active")]
        DeviceActive = 1 << 2,

        /// <summary>
        /// Device ready for transfer.
        /// </summary>
        [Description("Bit 3: device ready for transfer")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of the error bits 5 to 11.
        /// </summary>
        [Description("Bit 4: inclusive OR of the error bits 5 to 11")]
        ErrorSummary = 1 << 4,

        /// <summary>
        /// Write protect violate.
        /// </summary>
        [Description("Bit 5: write protect violate")]
        WriteProtectViolate = 1 << 5,

        /// <summary>
        /// Time out, after 300 milliseconds.
        /// </summary>
        [Description("Bit 6: time out, after 300 milliseconds")]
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
        /// Parity error.
        /// </summary>
        [Description("Bit 9: parity error")]
        ParityError = 1 << 9,

        /// <summary>
        /// Compare error.
        /// </summary>
        [Description("Bit 10: compare error")]
        CompareError = 1 << 10,

        /// <summary>
        /// Missing clock or clocks.
        /// </summary>
        [Description("Bit 11: missing clock or clocks")]
        MissingClock = 1 << 11,

        /// <summary>
        /// Transfer complete.
        /// </summary>
        [Description("Bit 12: transfer complete")]
        TransferComplete = 1 << 12,

        /// <summary>
        /// Transfer on.
        /// </summary>
        [Description("Bit 13: transfer on")]
        TransferOn = 1 << 13,

        /// <summary>
        /// On cylinder.
        /// </summary>
        [Description("Bit 14: on cylinder")]
        OnCylinder = 1 << 14,

        /// <summary>
        /// Bit 15 of the control word that was loaded last.
        /// </summary>
        [Description("Bit 15: bit 15 of the control word that was loaded last")]
        PreviousWriteFormat = 1 << 15,
    }

    /// <summary>
    /// Control word of the 10 megabyte cartridge disc controller.
    /// </summary>
    [Flags]
    public enum NDBusHawkControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on device ready for transfer.
        /// </summary>
        [Description("Bit 0: enable interrupt on device ready for transfer")]
        EnableReadyInterrupt = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors.
        /// </summary>
        [Description("Bit 1: enable interrupt on errors")]
        EnableErrorInterrupt = 1 << 1,

        /// <summary>
        /// Activate device.
        /// </summary>
        [Description("Bit 2: activate device")]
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
        /// Bit 16 of the memory address.
        /// </summary>
        [Description("Bit 5: bit 16 of the memory address")]
        AddressBit16 = 1 << 5,

        /// <summary>
        /// Bit 17 of the memory address.
        /// </summary>
        [Description("Bit 6: bit 17 of the memory address")]
        AddressBit17 = 1 << 6,

        /// <summary>
        /// Unit select.
        /// </summary>
        [Description("Bits 9 and 10: unit select")]
        UnitSelect = 3 << 9,

        /// <summary>
        /// Device operation.
        /// </summary>
        [Description("Bits 11 and 12: device operation; 0 read, 1 write, 2 read parity, 3 compare")]
        DeviceOperation = 3 << 11,

        /// <summary>
        /// Marginal recovery.
        /// </summary>
        [Description("Bit 14: marginal recovery")]
        MarginalRecovery = 1 << 14,

        /// <summary>
        /// Write format.
        /// </summary>
        [Description("Bit 15: write format")]
        WriteFormat = 1 << 15,
    }

    /// <summary>
    /// Block address of the 10 megabyte cartridge disc controller.
    /// </summary>
    [Flags]
    public enum NDBusHawkBlockAddressBits : ushort
    {
        /// <summary>
        /// Sector.
        /// </summary>
        [Description("Bits 0 to 4: sector")]
        Sector = 31 << 0,

        /// <summary>
        /// Surface.
        /// </summary>
        [Description("Bit 5: surface")]
        Surface = 1 << 5,

        /// <summary>
        /// Cylinder.
        /// </summary>
        [Description("Bits 6 to 14: cylinder")]
        Cylinder = 511 << 6,

        /// <summary>
        /// 1 is the fixed disc, 0 the removable one.
        /// </summary>
        [Description("Bit 15: 1 is the fixed disc, 0 the removable one")]
        FixedDisc = 1 << 15,
    }
}
