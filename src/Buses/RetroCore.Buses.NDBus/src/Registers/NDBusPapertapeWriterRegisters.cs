//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.015.02 ND-100 Functional Description, appendix B.3, page 285
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 226-227
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the paper tape punch interface, as word registers from the device number.
    /// </summary>
    public enum NDBusPapertapeWriterRegister
    {
        /// <summary>
        /// Read data, IOX base+0.
        /// </summary>
        [Description("Read data, IOX base+0: reads back the buffer register, only used in test mode")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadData = 0,

        /// <summary>
        /// Write data word, IOX base+1.
        /// </summary>
        [Description("Write data word, IOX base+1: the 8 bits to be punched")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteData = 1,

        /// <summary>
        /// Read status word, IOX base+2.
        /// </summary>
        [Description("Read status word, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusPapertapeWriterStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Write control word, IOX base+3.
        /// </summary>
        [Description("Write control word, IOX base+3")]
        [ChipRegisterBits(typeof(NDBusPapertapeWriterControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }

    /// <summary>
    /// Status word of the paper tape punch (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusPapertapeWriterStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled, bit 0.
        /// </summary>
        [Description("Interrupt enabled, bit 0")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready, bit 3.
        /// </summary>
        [Description("Device ready, bit 3")]
        Ready = 1 << 3,
    }

    /// <summary>
    /// Control word of the paper tape punch (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusPapertapeWriterControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt, bit 0.
        /// </summary>
        [Description("Enable interrupt, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2: punch the character now in the buffer")]
        Activate = 1 << 2,

        /// <summary>
        /// Test, bit 3.
        /// </summary>
        [Description("Test, bit 3: the buffer register can be read back")]
        Test = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4")]
        DeviceClear = 1 << 4,
    }
}
