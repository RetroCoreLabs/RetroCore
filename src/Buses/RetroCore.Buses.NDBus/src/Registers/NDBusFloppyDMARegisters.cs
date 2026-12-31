//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-11.021.1 Floppy and Streamer Controller 3106 3112, sections 3.1 (IOX registers), 3.6 (control word) and 3.7 (hardware status word)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the DMA floppy and streamer controller, as word registers from the device number.
    /// </summary>
    public enum NDBusFloppyDmaRegister
    {
        /// <summary>
        /// Read data, IOX base+0.
        /// </summary>
        [Description("IOX base+0: read data; the data-out register, which holds status word 1 after a command")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadData = 0,

        /// <summary>
        /// Not used, IOX base+1.
        /// </summary>
        [Description("Not used, IOX base+1")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteUnused = 1,

        /// <summary>
        /// Read status, IOX base+2.
        /// </summary>
        [Description("Read status, IOX base+2: the hardware status word")]
        [ChipRegisterBits(typeof(NDBusFloppyDmaStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Load control word, IOX base+3.
        /// </summary>
        [Description("Load control word, IOX base+3: starts the controller")]
        [ChipRegisterBits(typeof(NDBusFloppyDmaControlBits), Access = RegisterAccess.WriteOnly)]
        LoadControl = 3,

        /// <summary>
        /// Read status, IOX base+4.
        /// </summary>
        [Description("Read status, IOX base+4: the same word as IOX base+2, for the load microprograms of the CPU")]
        [ChipRegisterBits(typeof(NDBusFloppyDmaStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatusCopy = 4,

        /// <summary>
        /// Load pointer high, IOX base+5.
        /// </summary>
        [Description("Load pointer high, IOX base+5: command block address bits 16-23")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadPointerHigh = 5,

        /// <summary>
        /// Not used, IOX base+6.
        /// </summary>
        [Description("Not used, IOX base+6")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadUnused = 6,

        /// <summary>
        /// Load pointer low, IOX base+7.
        /// </summary>
        [Description("Load pointer low, IOX base+7: command block address bits 0-15, also data in some test modes")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadPointerLow = 7,
    }

    /// <summary>
    /// Hardware status word (IOX base+2 and IOX base+4).
    /// </summary>
    [Flags]
    public enum NDBusFloppyDmaStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled on ready for transfer, bit 1.
        /// </summary>
        [Description("Interrupt enabled on ready for transfer, bit 1")]
        InterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// OR of errors, bit 4.
        /// </summary>
        [Description("OR of errors, bit 4")]
        Error = 1 << 4,

        /// <summary>
        /// Streamer active, bit 6.
        /// </summary>
        [Description("Streamer active, bit 6")]
        StreamerActive = 1 << 6,

        /// <summary>
        /// Hard error, bit 7.
        /// </summary>
        [Description("Hard error, bit 7: DMA transfer")]
        HardError = 1 << 7,

        /// <summary>
        /// Streamer interface, bit 14.
        /// </summary>
        [Description("Streamer interface, bit 14")]
        StreamerInterface = 1 << 14,

        /// <summary>
        /// Dual density controller, bit 15.
        /// </summary>
        [Description("Dual density controller, bit 15: always 1 on this card")]
        DualDensityController = 1 << 15,
    }

    /// <summary>
    /// Hardware control word (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusFloppyDmaControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on ready for transfer, bit 1.
        /// </summary>
        [Description("Enable interrupt on ready for transfer, bit 1")]
        InterruptEnable = 1 << 1,

        /// <summary>
        /// Activate autoload, bit 2.
        /// </summary>
        [Description("Activate autoload, bit 2: load the floppy monitor from the diskette")]
        ActivateAutoload = 1 << 2,

        /// <summary>
        /// Test mode, bit 3.
        /// </summary>
        [Description("Test mode, bit 3: bits 9-15 are the test number")]
        TestMode = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4: deselects the drive")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// Enable streamer, bit 5.
        /// </summary>
        [Description("Enable streamer, bit 5: the command goes to the tape")]
        EnableStreamer = 1 << 5,

        /// <summary>
        /// Fetch command and execute, bit 8.
        /// </summary>
        [Description("Fetch command and execute, bit 8")]
        FetchCommandAndExecute = 1 << 8,

        /// <summary>
        /// Test number in test mode, bits 9-15.
        /// </summary>
        [Description("Test number in test mode, bits 9-15; for a floppy command 9 step rate, 10 in use, 11 disable precompensation, 12 96 tpi, 13 compare")]
        TestNumberOrModifiers = 127 << 9,
    }
}
