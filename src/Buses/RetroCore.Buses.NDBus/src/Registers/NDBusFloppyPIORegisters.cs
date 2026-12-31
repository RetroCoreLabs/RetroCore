//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.015.02 ND-100 Functional Description, appendix B.4, pages 286-291
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 132-135
//   ND-11.012.01 Floppy Disk System, section I.4.2
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the programmed I/O floppy controller, as word registers from the device number.
    /// </summary>
    public enum NDBusFloppyPioRegister
    {
        /// <summary>
        /// Read data buffer, IOX base+0.
        /// </summary>
        [Description("Read data buffer, IOX base+0 (RDAT): one word from the interface buffer, the buffer address then goes up by one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadDataBuffer = 0,

        /// <summary>
        /// Write data buffer, IOX base+1.
        /// </summary>
        [Description("Write data buffer, IOX base+1 (WDAT): one word to the interface buffer, the buffer address then goes up by one")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDataBuffer = 1,

        /// <summary>
        /// Read status register number 1, IOX base+2.
        /// </summary>
        [Description("Read status register number 1, IOX base+2 (RSR1)")]
        [ChipRegisterBits(typeof(NDBusFloppyPioStatus1Bits), Access = RegisterAccess.ReadOnly)]
        ReadStatus1 = 2,

        /// <summary>
        /// Write control word, IOX base+3.
        /// </summary>
        [Description("Write control word, IOX base+3 (WCWD)")]
        [ChipRegisterBits(typeof(NDBusFloppyPioControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,

        /// <summary>
        /// Read status register number 2, IOX base+4.
        /// </summary>
        [Description("Read status register number 2, IOX base+4 (RSR2)")]
        [ChipRegisterBits(typeof(NDBusFloppyPioStatus2Bits), Access = RegisterAccess.ReadOnly)]
        ReadStatus2 = 4,

        /// <summary>
        /// Write drive address or write difference, IOX base+5.
        /// </summary>
        [Description("Write drive address or write difference, IOX base+5 (WDAD): bit 0 selects which")]
        [ChipRegisterBits(typeof(NDBusFloppyPioDriveAddressBits), Access = RegisterAccess.WriteOnly)]
        WriteDriveAddress = 5,

        /// <summary>
        /// Read test data, IOX base+6.
        /// </summary>
        [Description("Read test data, IOX base+6 (RTST): in test mode each read puts one test byte into the interface buffer; no data comes back")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadTest = 6,

        /// <summary>
        /// Write sector or write test byte, IOX base+7.
        /// </summary>
        [Description("Write sector or write test byte, IOX base+7 (WSCT): in test mode bits 8-15 are the test byte")]
        [ChipRegisterBits(typeof(NDBusFloppyPioSectorBits), Access = RegisterAccess.WriteOnly)]
        WriteSector = 7,
    }

    /// <summary>
    /// Status register number 1 (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusFloppyPioStatus1Bits : ushort
    {
        /// <summary>
        /// Interrupt enabled, bit 1.
        /// </summary>
        [Description("Interrupt enabled, bit 1")]
        InterruptEnabled = 1 << 1,

        /// <summary>
        /// Device busy, bit 2.
        /// </summary>
        [Description("Device busy, bit 2")]
        Busy = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of the bits in status register 2, bit 4.
        /// </summary>
        [Description("Inclusive OR of the bits in status register 2, bit 4")]
        Error = 1 << 4,

        /// <summary>
        /// Deleted record, bit 5.
        /// </summary>
        [Description("Deleted record, bit 5: the sector read had a deleted data address mark")]
        DeletedRecord = 1 << 5,

        /// <summary>
        /// Read/write complete, bit 6.
        /// </summary>
        [Description("Read/write complete, bit 6")]
        ReadWriteComplete = 1 << 6,

        /// <summary>
        /// Seek complete, bit 7.
        /// </summary>
        [Description("Seek complete, bit 7: also set after recalibrate")]
        SeekComplete = 1 << 7,

        /// <summary>
        /// Time out, bit 8.
        /// </summary>
        [Description("Time out, bit 8 (about 1.5 seconds)")]
        TimeOut = 1 << 8,

        /// <summary>
        /// Buffer address bits 1 and 6 are both on, bit 9.
        /// </summary>
        [Description("Buffer address bits 1 and 6 are both on, bit 9 (used when formatting)")]
        BufferAddress1And6 = 1 << 9,

        /// <summary>
        /// Buffer address bits 1 and 7 are both on, bit 10.
        /// </summary>
        [Description("Buffer address bits 1 and 7 are both on, bit 10 (used when formatting)")]
        BufferAddress1And7 = 1 << 10,

        /// <summary>
        /// Buffer address bits 1 and 8 are both on, bit 11.
        /// </summary>
        [Description("Buffer address bits 1 and 8 are both on, bit 11 (used when formatting)")]
        BufferAddress1And8 = 1 << 11,
    }

    /// <summary>
    /// Control word (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusFloppyPioControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt, bit 1.
        /// </summary>
        [Description("Enable interrupt, bit 1")]
        InterruptEnable = 1 << 1,

        /// <summary>
        /// Test mode, bit 3.
        /// </summary>
        [Description("Test mode, bit 3")]
        TestMode = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4: the selected drive is deselected")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// Clear interface buffer address, bit 5.
        /// </summary>
        [Description("Clear interface buffer address, bit 5")]
        ClearBufferAddress = 1 << 5,

        /// <summary>
        /// Enable time out, bit 6.
        /// </summary>
        [Description("Enable time out, bit 6")]
        EnableTimeOut = 1 << 6,

        /// <summary>
        /// Format track, bit 8.
        /// </summary>
        [Description("Format track, bit 8")]
        FormatTrack = 1 << 8,

        /// <summary>
        /// Write data, bit 9.
        /// </summary>
        [Description("Write data, bit 9")]
        WriteData = 1 << 9,

        /// <summary>
        /// Write deleted data, bit 10.
        /// </summary>
        [Description("Write deleted data, bit 10")]
        WriteDeletedData = 1 << 10,

        /// <summary>
        /// Read ID, bit 11.
        /// </summary>
        [Description("Read ID, bit 11")]
        ReadId = 1 << 11,

        /// <summary>
        /// Read data, bit 12.
        /// </summary>
        [Description("Read data, bit 12")]
        ReadData = 1 << 12,

        /// <summary>
        /// Seek, bit 13.
        /// </summary>
        [Description("Seek, bit 13")]
        Seek = 1 << 13,

        /// <summary>
        /// Recalibrate, bit 14.
        /// </summary>
        [Description("Recalibrate, bit 14")]
        Recalibrate = 1 << 14,

        /// <summary>
        /// Control reset, bit 15.
        /// </summary>
        [Description("Control reset, bit 15")]
        ControlReset = 1 << 15,
    }

    /// <summary>
    /// Status register number 2 (IOX base+4).
    /// </summary>
    [Flags]
    public enum NDBusFloppyPioStatus2Bits : ushort
    {
        /// <summary>
        /// Drive not ready, bit 8.
        /// </summary>
        [Description("Drive not ready, bit 8")]
        DriveNotReady = 1 << 8,

        /// <summary>
        /// Write protect, bit 9.
        /// </summary>
        [Description("Write protect, bit 9: a write was tried on a protected diskette")]
        WriteProtect = 1 << 9,

        /// <summary>
        /// Sector missing or no address mark, bit 11.
        /// </summary>
        [Description("Sector missing or no address mark, bit 11")]
        SectorMissing = 1 << 11,

        /// <summary>
        /// CRC error, bit 12.
        /// </summary>
        [Description("CRC error, bit 12")]
        CrcError = 1 << 12,

        /// <summary>
        /// Data overrun, bit 14.
        /// </summary>
        [Description("Data overrun, bit 14")]
        DataOverrun = 1 << 14,
    }

    /// <summary>
    /// Write drive address or write difference (IOX base+5).
    /// </summary>
    [Flags]
    public enum NDBusFloppyPioDriveAddressBits : ushort
    {
        /// <summary>
        /// Write drive address, bit 0.
        /// </summary>
        [Description("Write drive address, bit 0: 1 is drive address and format, 0 is track difference")]
        SelectDriveAddress = 1 << 0,

        /// <summary>
        /// Drive address, bits 8-10 when bit 0 is 1.
        /// </summary>
        [Description("Drive address, bits 8-10 when bit 0 is 1: unit 0, 1 or 2; when bit 0 is 0, bits 8-14 are the track difference")]
        DriveAddress = 7 << 8,

        /// <summary>
        /// Deselect drives, bit 11 when bit 0 is 1.
        /// </summary>
        [Description("Deselect drives, bit 11 when bit 0 is 1")]
        DeselectDrives = 1 << 11,

        /// <summary>
        /// Format select, bit 14 when bit 0 is 1.
        /// </summary>
        [Description("Format select, bit 14 when bit 0 is 1: with bit 15 on, 1 is 512 bytes a sector and 0 is 256")]
        Format512 = 1 << 14,

        /// <summary>
        /// Format select or direction, bit 15.
        /// </summary>
        [Description("Format select or direction, bit 15: with bit 0 on, 0 is 128 bytes a sector; with bit 0 off, 1 moves in to a higher track")]
        FormatOrDirection = 1 << 15,
    }

    /// <summary>
    /// Write sector (IOX base+7) when not in test mode.
    /// </summary>
    [Flags]
    public enum NDBusFloppyPioSectorBits : ushort
    {
        /// <summary>
        /// Sector, bits 8-14.
        /// </summary>
        [Description("Sector, bits 8-14: the sector for the next read or write; 0 is not allowed")]
        Sector = 127 << 8,

        /// <summary>
        /// Sector auto increment, bit 15.
        /// </summary>
        [Description("Sector auto increment, bit 15")]
        AutoIncrement = 1 << 15,
    }
}
