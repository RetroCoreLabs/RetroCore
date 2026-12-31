//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.016.01 NORD-100 Input/Output System, appendix B.3, PDF pages 186-187 (line printer interface for CDC 9380)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the line printer interface, as word registers from the device number.
    /// </summary>
    public enum NDBusLinePrinterRegister
    {
        /// <summary>
        /// Read data word, IOX base+0.
        /// </summary>
        [Description("Read data word, IOX base+0: reads back the buffer register in test mode")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadData = 0,

        /// <summary>
        /// Write data word, IOX base+1.
        /// </summary>
        [Description("Write data word, IOX base+1: a character into the buffer register; codes 0-37 octal are ignored except HT, LF, FF, CR and 20-33 octal")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteData = 1,

        /// <summary>
        /// Read status word, IOX base+2.
        /// </summary>
        [Description("Read status word, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusLinePrinterStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Write control word, IOX base+3.
        /// </summary>
        [Description("Write control word, IOX base+3")]
        [ChipRegisterBits(typeof(NDBusLinePrinterControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }

    /// <summary>
    /// Status word of the line printer (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusLinePrinterStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled on ready, bit 0.
        /// </summary>
        [Description("Interrupt enabled on ready, bit 0")]
        ReadyInterruptEnabled = 1 << 0,

        /// <summary>
        /// Interrupt enabled on error, bit 1.
        /// </summary>
        [Description("Interrupt enabled on error, bit 1")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Ready for transfer, bit 3.
        /// </summary>
        [Description("Ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Error, bit 4.
        /// </summary>
        [Description("Error, bit 4: bit 5 or 6 is set")]
        Error = 1 << 4,

        /// <summary>
        /// Line printer not ready, bit 5.
        /// </summary>
        [Description("Line printer not ready, bit 5")]
        NotReady = 1 << 5,

        /// <summary>
        /// Out of paper, bit 6.
        /// </summary>
        [Description("Out of paper, bit 6")]
        OutOfPaper = 1 << 6,

        /// <summary>
        /// Compressed pitch, bit 7.
        /// </summary>
        [Description("Compressed pitch, bit 7")]
        CompressedPitch = 1 << 7,

        /// <summary>
        /// LP9 is on, bit 8.
        /// </summary>
        [Description("LP9 is on, bit 8: the data on the lines is format information")]
        FormatInformation = 1 << 8,

        /// <summary>
        /// Inhibit, bit 9.
        /// </summary>
        [Description("Inhibit, bit 9: illegal character in the buffer")]
        IllegalCharacter = 1 << 9,

        /// <summary>
        /// Band detect, bits 11-12.
        /// </summary>
        [Description("Band detect, bits 11-12: bit 11 alone is 96 characters, bit 12 alone 64, both 48, none 128")]
        BandDetect = 3 << 11,
    }

    /// <summary>
    /// Control word of the line printer (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusLinePrinterControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on ready for transfer, bit 0")]
        ReadyInterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on error, bit 1.
        /// </summary>
        [Description("Enable interrupt on error, bit 1")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2: print the character now in the buffer")]
        Activate = 1 << 2,

        /// <summary>
        /// Test, bit 3.
        /// </summary>
        [Description("Test, bit 3: the buffer register can be read back")]
        Test = 1 << 3,

        /// <summary>
        /// Device and interface clear, bit 4.
        /// </summary>
        [Description("Device and interface clear, bit 4")]
        Clear = 1 << 4,
    }
}
