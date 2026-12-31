//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8253/8253-5 Programmable Interval Timer, data sheet 231306 (Microprocessor and Peripheral Handbook Vol. 2, 1989, page 6-14 and on)
//   Intel 8254 Programmable Interval Timer, data sheet 231164: control word format, read-back command, status byte
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.PIT
{
    /// <summary>
    /// Registers inside the 8253 and 8254, for the register list of the tools.
    /// </summary>
    public enum I8253InternalRegister
    {
        /// <summary>
        /// Counter 0, the count now.
        /// </summary>
        [Description("Counter 0, the count now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Counter0Count = 0x00,

        /// <summary>
        /// Counter 0, the count written.
        /// </summary>
        [Description("Counter 0, the count written; 0 stands for 65536")]
        Counter0Reload = 0x01,

        /// <summary>
        /// Counter 0, count held by the latch command.
        /// </summary>
        [Description("Counter 0, count held by the latch command")]
        Counter0LatchedCount = 0x02,

        /// <summary>
        /// Counter 0, bytes of the latched count not yet read.
        /// </summary>
        [Description("Counter 0, bytes of the latched count not yet read")]
        [ChipRegisterWidth(1)]
        Counter0LatchedBytes = 0x03,

        /// <summary>
        /// Counter 0, last control word sent to it.
        /// </summary>
        [Description("Counter 0, last control word sent to it")]
        [ChipRegisterBits(typeof(PitControlBits))]
        [ChipRegisterWidth(1)]
        Counter0ControlWord = 0x04,

        /// <summary>
        /// Counter 0, status, as the read-back command of the 8254 gives it.
        /// </summary>
        [Description("Counter 0, status, as the read-back command of the 8254 gives it")]
        [ChipRegisterBits(typeof(PitStatusBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Counter0Status = 0x05,

        /// <summary>
        /// Counter 0, GATE input, 1 = high.
        /// </summary>
        [Description("Counter 0, GATE input, 1 = high")]
        [ChipRegisterWidth(1)]
        Counter0Gate = 0x06,

        /// <summary>
        /// Counter 1, the count now.
        /// </summary>
        [Description("Counter 1, the count now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Counter1Count = 0x10,

        /// <summary>
        /// Counter 1, the count written.
        /// </summary>
        [Description("Counter 1, the count written; 0 stands for 65536")]
        Counter1Reload = 0x11,

        /// <summary>
        /// Counter 1, count held by the latch command.
        /// </summary>
        [Description("Counter 1, count held by the latch command")]
        Counter1LatchedCount = 0x12,

        /// <summary>
        /// Counter 1, bytes of the latched count not yet read.
        /// </summary>
        [Description("Counter 1, bytes of the latched count not yet read")]
        [ChipRegisterWidth(1)]
        Counter1LatchedBytes = 0x13,

        /// <summary>
        /// Counter 1, last control word sent to it.
        /// </summary>
        [Description("Counter 1, last control word sent to it")]
        [ChipRegisterBits(typeof(PitControlBits))]
        [ChipRegisterWidth(1)]
        Counter1ControlWord = 0x14,

        /// <summary>
        /// Counter 1, status, as the read-back command of the 8254 gives it.
        /// </summary>
        [Description("Counter 1, status, as the read-back command of the 8254 gives it")]
        [ChipRegisterBits(typeof(PitStatusBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Counter1Status = 0x15,

        /// <summary>
        /// Counter 1, GATE input, 1 = high.
        /// </summary>
        [Description("Counter 1, GATE input, 1 = high")]
        [ChipRegisterWidth(1)]
        Counter1Gate = 0x16,

        /// <summary>
        /// Counter 2, the count now.
        /// </summary>
        [Description("Counter 2, the count now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Counter2Count = 0x20,

        /// <summary>
        /// Counter 2, the count written.
        /// </summary>
        [Description("Counter 2, the count written; 0 stands for 65536")]
        Counter2Reload = 0x21,

        /// <summary>
        /// Counter 2, count held by the latch command.
        /// </summary>
        [Description("Counter 2, count held by the latch command")]
        Counter2LatchedCount = 0x22,

        /// <summary>
        /// Counter 2, bytes of the latched count not yet read.
        /// </summary>
        [Description("Counter 2, bytes of the latched count not yet read")]
        [ChipRegisterWidth(1)]
        Counter2LatchedBytes = 0x23,

        /// <summary>
        /// Counter 2, last control word sent to it.
        /// </summary>
        [Description("Counter 2, last control word sent to it")]
        [ChipRegisterBits(typeof(PitControlBits))]
        [ChipRegisterWidth(1)]
        Counter2ControlWord = 0x24,

        /// <summary>
        /// Counter 2, status, as the read-back command of the 8254 gives it.
        /// </summary>
        [Description("Counter 2, status, as the read-back command of the 8254 gives it")]
        [ChipRegisterBits(typeof(PitStatusBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Counter2Status = 0x25,

        /// <summary>
        /// Counter 2, GATE input, 1 = high.
        /// </summary>
        [Description("Counter 2, GATE input, 1 = high")]
        [ChipRegisterWidth(1)]
        Counter2Gate = 0x26,
    }

    /// <summary>
    /// Bits of the 8254 status byte.
    /// </summary>
    [Flags]
    public enum PitStatusBits : byte
    {
        /// <summary>
        /// Counts in decimal.
        /// </summary>
        [Description("Counts in decimal (0 = binary)")]
        Bcd = 0x01,

        /// <summary>
        /// Counter mode, 0 to 5.
        /// </summary>
        [Description("Counter mode, 0 to 5")]
        Mode = 0x0E,

        /// <summary>
        /// Read/load.
        /// </summary>
        [Description("Read/load: 1 = low byte, 2 = high byte, 3 = low then high byte")]
        ReadLoad = 0x30,

        /// <summary>
        /// A new count has been written but is not yet in the counter.
        /// </summary>
        [Description("A new count has been written but is not yet in the counter")]
        NullCount = 1 << 6,

        /// <summary>
        /// OUT pin is high.
        /// </summary>
        [Description("OUT pin is high")]
        Output = 1 << 7,
    }
}
