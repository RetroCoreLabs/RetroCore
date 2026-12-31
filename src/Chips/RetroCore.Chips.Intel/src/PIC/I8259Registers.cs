//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8259A Programmable Interrupt Controller, data sheet 231468: figure 7 (initialization command words) and figure 8 (operation command words), and the text on each
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.PIC
{
    /// <summary>
    /// Registers inside the 8259A, for the register list of the tools.
    /// </summary>
    public enum I8259InternalRegister
    {
        /// <summary>
        /// IRR, requests waiting to be taken.
        /// </summary>
        [Description("IRR, requests waiting to be taken")]
        [ChipRegisterBits(typeof(I8259IrqBits), Access = RegisterAccess.ReadOnly)]
        InterruptRequest = 0x00,

        /// <summary>
        /// ISR, requests being served, until the end of interrupt command.
        /// </summary>
        [Description("ISR, requests being served, until the end of interrupt command")]
        [ChipRegisterBits(typeof(I8259IrqBits), Access = RegisterAccess.ReadOnly)]
        InService = 0x01,

        /// <summary>
        /// IMR, 1 = masked.
        /// </summary>
        [Description("IMR, 1 = masked")]
        [ChipRegisterBits(typeof(I8259IrqBits), Access = RegisterAccess.ReadWrite)]
        InterruptMask = 0x02,

        /// <summary>
        /// Level of the request inputs IR0 to IR7.
        /// </summary>
        [Description("Level of the request inputs IR0 to IR7")]
        [ChipRegisterBits(typeof(I8259IrqBits))]
        RequestLines = 0x03,

        /// <summary>
        /// ICW1 as last written.
        /// </summary>
        [Description("ICW1 as last written: cascade, trigger mode")]
        [ChipRegisterBits(typeof(I8259Icw1Bits))]
        Icw1 = 0x04,

        /// <summary>
        /// ICW2 as last written.
        /// </summary>
        [Description("ICW2 as last written: vector of IR0, bits 7 to 3")]
        Icw2 = 0x05,

        /// <summary>
        /// ICW3 as last written.
        /// </summary>
        [Description("ICW3 as last written: on the master, the inputs with a slave; on a slave, its number in bits 2 to 0")]
        Icw3 = 0x06,

        /// <summary>
        /// ICW4 as last written.
        /// </summary>
        [Description("ICW4 as last written: processor type, automatic end of interrupt")]
        [ChipRegisterBits(typeof(I8259Icw4Bits))]
        Icw4 = 0x07,

        /// <summary>
        /// Interrupt vector given for IR0.
        /// </summary>
        [Description("Interrupt vector given for IR0")]
        VectorBase = 0x08,

        /// <summary>
        /// Request input that has the highest priority now.
        /// </summary>
        [Description("Request input that has the highest priority now")]
        HighestPriority = 0x09,

        /// <summary>
        /// What the command port reads.
        /// </summary>
        [Description("What the command port reads: 0 = IRR, 1 = ISR")]
        ReadSelect = 0x0A,

        /// <summary>
        /// Priority rotates at each automatic end of interrupt.
        /// </summary>
        [Description("Priority rotates at each automatic end of interrupt: 1 = on")]
        RotateInAutomaticEoi = 0x0B,

        /// <summary>
        /// Step of the initialization sequence.
        /// </summary>
        [Description("Step of the initialization sequence; the next write to the data port is this command word")]
        InitializationStep = 0x0C,
    }

    /// <summary>
    /// Bits of initialization command word 1.
    /// </summary>
    [Flags]
    public enum I8259Icw1Bits : byte
    {
        /// <summary>
        /// ICW4 follows.
        /// </summary>
        [Description("ICW4 follows")]
        Icw4Needed = 1 << 0,

        /// <summary>
        /// Only one 8259A.
        /// </summary>
        [Description("Only one 8259A (0 = cascade, ICW3 follows)")]
        Single = 1 << 1,

        /// <summary>
        /// Call address interval of 4 bytes.
        /// </summary>
        [Description("Call address interval of 4 bytes (0 = 8); MCS-80/85 only")]
        CallInterval4 = 1 << 2,

        /// <summary>
        /// Level triggered inputs.
        /// </summary>
        [Description("Level triggered inputs (0 = edge triggered)")]
        LevelTriggered = 1 << 3,

        /// <summary>
        /// Always 1, this is what makes the write an ICW1.
        /// </summary>
        [Description("Always 1, this is what makes the write an ICW1")]
        Icw1Mark = 1 << 4,

        /// <summary>
        /// Vector address bits 7 to 5.
        /// </summary>
        [Description("Vector address bits 7 to 5; MCS-80/85 only")]
        VectorA7To5 = 7 << 5,
    }

    /// <summary>
    /// Bits of initialization command word 4.
    /// </summary>
    [Flags]
    public enum I8259Icw4Bits : byte
    {
        /// <summary>
        /// 8086 mode.
        /// </summary>
        [Description("8086 mode (0 = MCS-80/85)")]
        Mode8086 = 1 << 0,

        /// <summary>
        /// Automatic end of interrupt.
        /// </summary>
        [Description("Automatic end of interrupt")]
        AutomaticEoi = 1 << 1,

        /// <summary>
        /// Master in buffered mode.
        /// </summary>
        [Description("Master in buffered mode (0 = slave)")]
        BufferedMaster = 1 << 2,

        /// <summary>
        /// Buffered mode.
        /// </summary>
        [Description("Buffered mode")]
        Buffered = 1 << 3,

        /// <summary>
        /// Special fully nested mode.
        /// </summary>
        [Description("Special fully nested mode")]
        SpecialFullyNested = 1 << 4,
    }
}
