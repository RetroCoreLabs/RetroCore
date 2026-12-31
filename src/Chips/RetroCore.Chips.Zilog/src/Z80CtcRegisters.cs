//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z80 CPU Peripherals User Manual, Z80 CTC chapter, channel control word, time constant and interrupt vector
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog
{
    /// <summary>
    /// The four ports of the CTC.
    /// </summary>
    public enum Z80CtcPort
    {
        /// <summary>
        /// Read: count left in channel 0. Write: control word, time constant or vector.
        /// </summary>
        [Description("Read: count left in channel 0. Write: control word, time constant or vector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel0 = 0,

        /// <summary>
        /// Read: count left in channel 1. Write: control word or time constant.
        /// </summary>
        [Description("Read: count left in channel 1. Write: control word or time constant")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1 = 1,

        /// <summary>
        /// Read: count left in channel 2. Write: control word or time constant.
        /// </summary>
        [Description("Read: count left in channel 2. Write: control word or time constant")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2 = 2,

        /// <summary>
        /// Read: count left in channel 3. Write: control word or time constant.
        /// </summary>
        [Description("Read: count left in channel 3. Write: control word or time constant")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel3 = 3,
    }

    /// <summary>
    /// What was written to one CTC channel.
    /// </summary>
    public enum Z80CtcRegister
    {
        /// <summary>
        /// Mode of the channel.
        /// </summary>
        [Description("Mode of the channel")]
        [ChipRegisterBits(typeof(Z80CtcControlBits), Access = RegisterAccess.ReadOnly)]
        ControlWord = 0,

        /// <summary>
        /// Value the count starts from; 0 = 256.
        /// </summary>
        [Description("Value the count starts from; 0 = 256")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        TimeConstant = 1,

        /// <summary>
        /// Interrupt vector, bits 7 to 3, shared by the four channels.
        /// </summary>
        [Description("Interrupt vector, bits 7 to 3, shared by the four channels")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Vector = 2,
    }

    /// <summary>
    /// Bits of the channel control word.
    /// </summary>
    [Flags]
    public enum Z80CtcControlBits : byte
    {
        /// <summary>
        /// Always 1 in a control word.
        /// </summary>
        [Description("Always 1 in a control word")]
        ControlWord = 1 << 0,

        /// <summary>
        /// The channel waits for a time constant.
        /// </summary>
        [Description("The channel waits for a time constant")]
        Stopped = 1 << 1,

        /// <summary>
        /// The next write is the time constant.
        /// </summary>
        [Description("The next write is the time constant")]
        TimeConstantFollows = 1 << 2,

        /// <summary>
        /// Timer mode: 1 = clock divided by 256, 0 = by 16.
        /// </summary>
        [Description("Timer mode: 1 = clock divided by 256, 0 = by 16")]
        Prescaler256 = 1 << 5,

        /// <summary>
        /// 1 = counts pulses on its input pin, 0 = counts the clock.
        /// </summary>
        [Description("1 = counts pulses on its input pin, 0 = counts the clock")]
        CounterMode = 1 << 6,

        /// <summary>
        /// Reaching zero interrupts.
        /// </summary>
        [Description("Reaching zero interrupts")]
        InterruptEnable = 1 << 7,
    }
}
