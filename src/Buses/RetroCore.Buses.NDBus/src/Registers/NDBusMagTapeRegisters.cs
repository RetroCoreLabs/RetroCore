//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   SINTRAN III source, STC magtape driver SMAGT (sections 50.1 to 50.11 of the listing s3vs-4.symb, NDInsight repository)
//   ND-06.015.02 ND-100 Functional Description, appendix D.12 (card 3020: device numbers and lamps)
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 122-130 (register numbers and standard bits 0-4 of the older NORD-10 tape controllers)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the STC magnetic tape controller 3020, as word registers from the device number.
    /// </summary>
    public enum NDBusMagTapeRegister
    {
        /// <summary>
        /// Read memory address, IOX base+0.
        /// </summary>
        [Description("Read memory address, IOX base+0: the driver reads it twice, first bits 0-15 and then the high part")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMemoryAddress = 0,

        /// <summary>
        /// Load memory address, IOX base+1.
        /// </summary>
        [Description("Load memory address, IOX base+1: the driver writes it twice, first the high part and then bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadMemoryAddress = 1,

        /// <summary>
        /// Read status, IOX base+2.
        /// </summary>
        [Description("Read status, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusMagTapeStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Load control word, IOX base+3.
        /// </summary>
        [Description("Load control word, IOX base+3")]
        [ChipRegisterBits(typeof(NDBusMagTapeControlBits), Access = RegisterAccess.WriteOnly)]
        LoadControl = 3,

        /// <summary>
        /// Read sense 1, IOX base+4.
        /// </summary>
        [Description("Read sense 1, IOX base+4: state of the selected tape unit")]
        [ChipRegisterBits(typeof(NDBusMagTapeSense1Bits), Access = RegisterAccess.ReadOnly)]
        ReadSense1 = 4,

        /// <summary>
        /// Load command register, IOX base+5.
        /// </summary>
        [Description("Load command register, IOX base+5: function, unit and density, or the number of the sense byte to read at IOX base+6")]
        [ChipRegisterBits(typeof(NDBusMagTapeCommandBits), Access = RegisterAccess.WriteOnly)]
        LoadCommand = 5,

        /// <summary>
        /// Read sense byte, IOX base+6.
        /// </summary>
        [Description("Read sense byte, IOX base+6: the byte that was selected at IOX base+5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadSense2 = 6,

        /// <summary>
        /// Load word count, IOX base+7.
        /// </summary>
        [Description("Load word count, IOX base+7: the driver writes it twice, first bits 16-23 and then bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadWordCount = 7,
    }

    /// <summary>
    /// Status word (IOX base+2), the bits the SINTRAN driver tests.
    /// </summary>
    [Flags]
    public enum NDBusMagTapeStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer, bit 3.
        /// </summary>
        [Description("Ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Error, bit 4.
        /// </summary>
        [Description("Error, bit 4")]
        Error = 1 << 4,

        /// <summary>
        /// An odd number of bytes was read, bit 6.
        /// </summary>
        [Description("An odd number of bytes was read, bit 6")]
        OddByteCount = 1 << 6,
    }

    /// <summary>
    /// Control word (IOX base+3), the bits the SINTRAN driver sets.
    /// </summary>
    [Flags]
    public enum NDBusMagTapeControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on ready for transfer, bit 0")]
        ReadyInterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors, bit 1.
        /// </summary>
        [Description("Enable interrupt on errors, bit 1")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2")]
        Activate = 1 << 2,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4: clears the interface")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// Clear tape subsystem, bit 5.
        /// </summary>
        [Description("Clear tape subsystem, bit 5: the driver sets it together with bit 4 for that function")]
        ClearTapeSubsystem = 1 << 5,
    }

    /// <summary>
    /// Sense 1 (IOX base+4), the bits the SINTRAN driver tests.
    /// </summary>
    [Flags]
    public enum NDBusMagTapeSense1Bits : ushort
    {
        /// <summary>
        /// End of tape, bit 1.
        /// </summary>
        [Description("End of tape, bit 1")]
        EndOfTape = 1 << 1,

        /// <summary>
        /// Beginning of tape, bit 2.
        /// </summary>
        [Description("Beginning of tape, bit 2")]
        BeginningOfTape = 1 << 2,

        /// <summary>
        /// Write protected, bit 3.
        /// </summary>
        [Description("Write protected, bit 3: 0 means that the write enable ring is present")]
        WriteProtected = 1 << 3,

        /// <summary>
        /// Rewinding, bit 4.
        /// </summary>
        [Description("Rewinding, bit 4")]
        Rewinding = 1 << 4,

        /// <summary>
        /// End of file, bit 7.
        /// </summary>
        [Description("End of file, bit 7")]
        EndOfFile = 1 << 7,

        /// <summary>
        /// Density is 800 bpi, bit 9.
        /// </summary>
        [Description("Density is 800 bpi, bit 9")]
        Density800 = 1 << 9,

        /// <summary>
        /// Bit 10, on in both the ready and the rewinding state of a unit.
        /// </summary>
        [Description("Bit 10, on in both the ready and the rewinding state of a unit")]
        OnLine = 1 << 10,

        /// <summary>
        /// Density is 6250 bpi, bit 11.
        /// </summary>
        [Description("Density is 6250 bpi, bit 11")]
        Density6250 = 1 << 11,

        /// <summary>
        /// Drive ready, bit 12.
        /// </summary>
        [Description("Drive ready, bit 12: the driver takes the unit as ready when bits 10 and 12 are both on")]
        DriveReady = 1 << 12,

        /// <summary>
        /// Still busy, bit 15.
        /// </summary>
        [Description("Still busy, bit 15")]
        Busy = 1 << 15,
    }

    /// <summary>
    /// Command register (IOX base+5).
    /// </summary>
    [Flags]
    public enum NDBusMagTapeCommandBits : ushort
    {
        /// <summary>
        /// Number of the sense byte to read at IOX base+6, bits 0-3.
        /// </summary>
        [Description("Number of the sense byte to read at IOX base+6, bits 0-3")]
        SenseByte = 15 << 0,

        /// <summary>
        /// Function, bits 8-11.
        /// </summary>
        [Description("Function, bits 8-11: for example 2 read, 6 write, 3 write tape mark, 7 rewind")]
        Function = 15 << 8,

        /// <summary>
        /// Unit number, bits 12-13.
        /// </summary>
        [Description("Unit number, bits 12-13")]
        Unit = 3 << 12,

        /// <summary>
        /// Density, bits 14-15.
        /// </summary>
        [Description("Density, bits 14-15: 0 is 1600 bpi, 1 is 6250, 2 is 800")]
        Density = 3 << 14,
    }
}
