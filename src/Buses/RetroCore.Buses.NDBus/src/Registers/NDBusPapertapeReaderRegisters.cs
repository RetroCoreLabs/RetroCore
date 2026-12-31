//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.015.02 ND-100 Functional Description, appendix B.2, page 284
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 224-225
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the paper tape reader interface, as word registers from the device number.
    /// </summary>
    public enum NDBusPapertapeReaderRegister
    {
        /// <summary>
        /// Read character, IOX base+0.
        /// </summary>
        [Description("Read character, IOX base+0: the document says that the same character may be read several times")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadCharacter = 0,

        /// <summary>
        /// Not used, IOX base+1.
        /// </summary>
        [Description("Not used, IOX base+1")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteUnused = 1,

        /// <summary>
        /// Status word, IOX base+2.
        /// </summary>
        [Description("Status word, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusPapertapeReaderStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Control word, IOX base+3.
        /// </summary>
        [Description("Control word, IOX base+3")]
        [ChipRegisterBits(typeof(NDBusPapertapeReaderControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }

    /// <summary>
    /// Status word of the paper tape reader (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusPapertapeReaderStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled on ready for transfer, bit 0.
        /// </summary>
        [Description("Interrupt enabled on ready for transfer, bit 0")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Reader active, bit 2.
        /// </summary>
        [Description("Reader active, bit 2")]
        ReaderActive = 1 << 2,

        /// <summary>
        /// Reader ready for transfer, bit 3.
        /// </summary>
        [Description("Reader ready for transfer, bit 3: a character has been read")]
        ReadyForTransfer = 1 << 3,
    }

    /// <summary>
    /// Control word of the paper tape reader (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusPapertapeReaderControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on ready for transfer, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2: start reading the next character on the tape")]
        Activate = 1 << 2,

        /// <summary>
        /// Test, bit 3.
        /// </summary>
        [Description("Test, bit 3: the interface can be tested without a reader")]
        Test = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4")]
        DeviceClear = 1 << 4,
    }
}
