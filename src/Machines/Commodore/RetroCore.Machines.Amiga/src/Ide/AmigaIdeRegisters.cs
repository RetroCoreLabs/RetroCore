//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Ide
{
    /// <summary>
    /// The registers of Gayle, as offsets from $DA0000.
    /// </summary>
    /// <remarks>
    /// The page on Gayle named in GayleIdePort.
    /// </remarks>
    public enum GayleRegister
    {
        /// <summary>
        /// State of the IDE interrupt line, and what was written for the card slot.
        /// </summary>
        [Description("State of the IDE interrupt line, and what was written for the card slot")]
        [ChipRegisterBits(typeof(GayleIdeBit), Access = RegisterAccess.ReadWrite)]
        CardStatus = 0x8000,

        /// <summary>
        /// What has asked for an interrupt.
        /// </summary>
        [Description("What has asked for an interrupt")]
        [ChipRegisterBits(typeof(GayleRequestBits), Access = RegisterAccess.ReadWrite)]
        InterruptRequest = 0x9000,

        /// <summary>
        /// What may interrupt.
        /// </summary>
        [Description("What may interrupt")]
        [ChipRegisterBits(typeof(GayleIdeBit), Access = RegisterAccess.ReadWrite)]
        InterruptEnable = 0xA000,

        /// <summary>
        /// Card slot: voltage and speed.
        /// </summary>
        [Description("Card slot: voltage and speed")]
        [ChipRegisterBits(typeof(GayleCardControlBits), Access = RegisterAccess.ReadWrite)]
        CardControl = 0xB000,
    }

    /// <summary>
    /// The top bit is the IDE port.
    /// </summary>
    [Flags]
    public enum GayleIdeBit : byte
    {
        /// <summary>
        /// IDE port.
        /// </summary>
        [Description("IDE port")]
        Ide = 1 << 7,
    }

    /// <summary>
    /// Interrupt request.
    /// </summary>
    [Flags]
    public enum GayleRequestBits : byte
    {
        /// <summary>
        /// Two bits that only hold what is written.
        /// </summary>
        [Description("Two bits that only hold what is written")]
        Storage = 0x03,

        /// <summary>
        /// IDE port.
        /// </summary>
        [Description("IDE port")]
        Ide = 1 << 7,
    }

    /// <summary>
    /// Card control.
    /// </summary>
    [Flags]
    public enum GayleCardControlBits : byte
    {
        /// <summary>
        /// Voltage and speed of the card slot.
        /// </summary>
        [Description("Voltage and speed of the card slot")]
        Value = 0x0F,
    }

    /// <summary>
    /// The register of the Amiga 4000 IDE port, as an offset from $DD2000.
    /// </summary>
    /// <remarks>
    /// The page on hard disk IDE named in A4000IdePort.
    /// </remarks>
    public enum A4000IdeRegister
    {
        /// <summary>
        /// The IDE port has asked for an interrupt. Reading clears it.
        /// </summary>
        [Description("The IDE port has asked for an interrupt. Reading clears it")]
        [ChipRegisterBits(typeof(GayleIdeBit), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptFlag = 0x1020,
    }
}
