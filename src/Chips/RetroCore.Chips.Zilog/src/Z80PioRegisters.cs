//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z80 CPU Peripherals User Manual, Z80 PIO chapter, sections on programming the PIO
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog
{
    /// <summary>
    /// Ports of the PIO with the channel on address line 0.
    /// </summary>
    public enum Z80PioStandardPort
    {
        /// <summary>
        /// Port A data; an access can start the handshake again.
        /// </summary>
        [Description("Port A data; an access can start the handshake again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataA = 0,

        /// <summary>
        /// Port B data; an access can start the handshake again.
        /// </summary>
        [Description("Port B data; an access can start the handshake again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataB = 1,

        /// <summary>
        /// Port A control word.
        /// </summary>
        [Description("Port A control word")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ControlA = 2,

        /// <summary>
        /// Port B control word.
        /// </summary>
        [Description("Port B control word")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ControlB = 3,
    }

    /// <summary>
    /// Ports of the PIO with control or data on address line 0.
    /// </summary>
    public enum Z80PioAlternatePort
    {
        /// <summary>
        /// Port A data; an access can start the handshake again.
        /// </summary>
        [Description("Port A data; an access can start the handshake again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataA = 0,

        /// <summary>
        /// Port A control word.
        /// </summary>
        [Description("Port A control word")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ControlA = 1,

        /// <summary>
        /// Port B data; an access can start the handshake again.
        /// </summary>
        [Description("Port B data; an access can start the handshake again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataB = 2,

        /// <summary>
        /// Port B control word.
        /// </summary>
        [Description("Port B control word")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ControlB = 3,
    }

    /// <summary>
    /// What was written to one PIO port.
    /// </summary>
    public enum Z80PioRegister
    {
        /// <summary>
        /// How the port works.
        /// </summary>
        [Description("How the port works")]
        [ChipRegisterBits(typeof(Z80PioModeBits), Access = RegisterAccess.ReadOnly)]
        Mode = 0,

        /// <summary>
        /// In mode 3: which lines are inputs, one bit each.
        /// </summary>
        [Description("In mode 3: which lines are inputs, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        InputLines = 1,

        /// <summary>
        /// In mode 3: lines that are not watched, one bit each.
        /// </summary>
        [Description("In mode 3: lines that are not watched, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        InterruptMask = 2,

        /// <summary>
        /// When the port interrupts.
        /// </summary>
        [Description("When the port interrupts")]
        [ChipRegisterBits(typeof(Z80PioInterruptBits), Access = RegisterAccess.ReadOnly)]
        InterruptControl = 3,

        /// <summary>
        /// Interrupt vector.
        /// </summary>
        [Description("Interrupt vector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Vector = 4,

        /// <summary>
        /// Last byte written to the data port.
        /// </summary>
        [Description("Last byte written to the data port")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        OutputLatch = 5,

        /// <summary>
        /// Last byte taken in from the pins.
        /// </summary>
        [Description("Last byte taken in from the pins")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        InputLatch = 6,
    }

    /// <summary>
    /// Bits of the mode value.
    /// </summary>
    [Flags]
    public enum Z80PioModeBits : byte
    {
        /// <summary>
        /// 0 = output, 1 = input, 2 = both ways, 3 = each line by itself.
        /// </summary>
        [Description("0 = output, 1 = input, 2 = both ways, 3 = each line by itself")]
        Mode = 0x03,
    }

    /// <summary>
    /// Bits of the interrupt control word.
    /// </summary>
    [Flags]
    public enum Z80PioInterruptBits : byte
    {
        /// <summary>
        /// The next control word is the mask.
        /// </summary>
        [Description("The next control word is the mask")]
        MaskFollows = 1 << 4,

        /// <summary>
        /// Lines are watched for: 1 = high, 0 = low.
        /// </summary>
        [Description("Lines are watched for: 1 = high, 0 = low")]
        ActiveHigh = 1 << 5,

        /// <summary>
        /// Interrupts when: 1 = all watched lines agree, 0 = any does.
        /// </summary>
        [Description("Interrupts when: 1 = all watched lines agree, 0 = any does")]
        AllLines = 1 << 6,

        /// <summary>
        /// The port may interrupt.
        /// </summary>
        [Description("The port may interrupt")]
        InterruptEnable = 1 << 7,
    }
}
