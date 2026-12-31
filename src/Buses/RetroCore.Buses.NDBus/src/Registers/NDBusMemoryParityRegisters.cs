//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 242-243 (parity part of the clock and parity card 1210)
//   ND-06.015.02 ND-100 Functional Description, device table page 298 (4-7 octal is Memory Parity N-12/N-42)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the memory parity interface, as word registers from the device number.
    /// </summary>
    public enum NDBusMemoryParityRegister
    {
        /// <summary>
        /// Read error address, IOX 4.
        /// </summary>
        [Description("Read error address, IOX 4: the last used memory address, held after a parity error until it is read; reading clears status bits 2-6")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadErrorAddress = 0,

        /// <summary>
        /// Read status word, IOX 6.
        /// </summary>
        [Description("Read status word, IOX 6")]
        [ChipRegisterBits(typeof(NDBusMemoryParityStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Write control word, IOX 7.
        /// </summary>
        [Description("Write control word, IOX 7")]
        [ChipRegisterBits(typeof(NDBusMemoryParityControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }

    /// <summary>
    /// Status word of the memory parity interface (IOX 6).
    /// </summary>
    [Flags]
    public enum NDBusMemoryParityStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled, bit 0.
        /// </summary>
        [Description("Interrupt enabled, bit 0 (IF, level 13)")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Error during instruction fetch, bit 2.
        /// </summary>
        [Description("Error during instruction fetch, bit 2 (F)")]
        Fetch = 1 << 2,

        /// <summary>
        /// Error during DMA, bit 3.
        /// </summary>
        [Description("Error during DMA, bit 3 (DMA)")]
        Dma = 1 << 3,

        /// <summary>
        /// Parity error in the right byte, bit 4.
        /// </summary>
        [Description("Parity error in the right byte, bit 4 (RB, data bits 0-7)")]
        RightByte = 1 << 4,

        /// <summary>
        /// Parity error in the left byte, bit 5.
        /// </summary>
        [Description("Parity error in the left byte, bit 5 (LB, data bits 8-15)")]
        LeftByte = 1 << 5,

        /// <summary>
        /// Parity error has occurred, bit 6.
        /// </summary>
        [Description("Parity error has occurred, bit 6 (BLC): address and status are locked while it is set")]
        ParityError = 1 << 6,
    }

    /// <summary>
    /// Control word of the memory parity interface (IOX 7).
    /// </summary>
    [Flags]
    public enum NDBusMemoryParityControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt, bit 0.
        /// </summary>
        [Description("Enable interrupt, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Activate, bit 2.
        /// </summary>
        [Description("Activate, bit 2: clear the interrupt condition and get ready for the next error")]
        Activate = 1 << 2,
    }
}
