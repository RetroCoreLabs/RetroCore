//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Am9513 System Timing Controller data sheet, figures 7 to 11, 13, 18 and 21
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// The two ports of the Am9513.
    /// </summary>
    public enum Am9513BusRegister
    {
        /// <summary>
        /// The register that the data pointer has chosen; an access may step the pointer on.
        /// </summary>
        [Description("The register that the data pointer has chosen; an access may step the pointer on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x0,

        /// <summary>
        /// Status on read; command on write.
        /// </summary>
        [Description("Status on read; command on write")]
        [ChipRegisterBits(typeof(Am9513StatusBits), Access = RegisterAccess.ReadWrite)]
        StatusOrCommand = 0x2,
    }

    /// <summary>
    /// Registers reached through the data pointer.
    /// </summary>
    public enum Am9513Register
    {
        /// <summary>
        /// Mode of counter 1.
        /// </summary>
        [Description("Mode of counter 1")]
        [ChipRegisterBits(typeof(Am9513CounterModeBits), Access = RegisterAccess.ReadWrite)]
        CounterMode1 = 1,

        /// <summary>
        /// Mode of counter 2.
        /// </summary>
        [Description("Mode of counter 2")]
        [ChipRegisterBits(typeof(Am9513CounterModeBits), Access = RegisterAccess.ReadWrite)]
        CounterMode2 = 2,

        /// <summary>
        /// Mode of counter 3.
        /// </summary>
        [Description("Mode of counter 3")]
        [ChipRegisterBits(typeof(Am9513CounterModeBits), Access = RegisterAccess.ReadWrite)]
        CounterMode3 = 3,

        /// <summary>
        /// Mode of counter 4.
        /// </summary>
        [Description("Mode of counter 4")]
        [ChipRegisterBits(typeof(Am9513CounterModeBits), Access = RegisterAccess.ReadWrite)]
        CounterMode4 = 4,

        /// <summary>
        /// Mode of counter 5.
        /// </summary>
        [Description("Mode of counter 5")]
        [ChipRegisterBits(typeof(Am9513CounterModeBits), Access = RegisterAccess.ReadWrite)]
        CounterMode5 = 5,

        /// <summary>
        /// Value counter 1 starts again from.
        /// </summary>
        [Description("Value counter 1 starts again from")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Load1 = 9,

        /// <summary>
        /// Value counter 2 starts again from.
        /// </summary>
        [Description("Value counter 2 starts again from")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Load2 = 10,

        /// <summary>
        /// Value counter 3 starts again from.
        /// </summary>
        [Description("Value counter 3 starts again from")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Load3 = 11,

        /// <summary>
        /// Value counter 4 starts again from.
        /// </summary>
        [Description("Value counter 4 starts again from")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Load4 = 12,

        /// <summary>
        /// Value counter 5 starts again from.
        /// </summary>
        [Description("Value counter 5 starts again from")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Load5 = 13,

        /// <summary>
        /// Saved count of counter 1, or its second start value.
        /// </summary>
        [Description("Saved count of counter 1, or its second start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Hold1 = 17,

        /// <summary>
        /// Saved count of counter 2, or its second start value.
        /// </summary>
        [Description("Saved count of counter 2, or its second start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Hold2 = 18,

        /// <summary>
        /// Saved count of counter 3, or its second start value.
        /// </summary>
        [Description("Saved count of counter 3, or its second start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Hold3 = 19,

        /// <summary>
        /// Saved count of counter 4, or its second start value.
        /// </summary>
        [Description("Saved count of counter 4, or its second start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Hold4 = 20,

        /// <summary>
        /// Saved count of counter 5, or its second start value.
        /// </summary>
        [Description("Saved count of counter 5, or its second start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Hold5 = 21,

        /// <summary>
        /// Value that counter 1 is compared with.
        /// </summary>
        [Description("Value that counter 1 is compared with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Alarm1 = 7,

        /// <summary>
        /// Value that counter 2 is compared with.
        /// </summary>
        [Description("Value that counter 2 is compared with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Alarm2 = 15,

        /// <summary>
        /// Settings for the whole chip.
        /// </summary>
        [Description("Settings for the whole chip")]
        [ChipRegisterBits(typeof(Am9513MasterModeBits), Access = RegisterAccess.ReadWrite)]
        MasterMode = 23,
    }

    /// <summary>
    /// Bits of the status register.
    /// </summary>
    [Flags]
    public enum Am9513StatusBits : ushort
    {
        /// <summary>
        /// Next byte on an 8-bit bus: 1 = low byte.
        /// </summary>
        [Description("Next byte on an 8-bit bus: 1 = low byte")]
        BytePointer = 1 << 0,

        /// <summary>
        /// Output of counter 1.
        /// </summary>
        [Description("Output of counter 1")]
        Out1 = 1 << 1,

        /// <summary>
        /// Output of counter 2.
        /// </summary>
        [Description("Output of counter 2")]
        Out2 = 1 << 2,

        /// <summary>
        /// Output of counter 3.
        /// </summary>
        [Description("Output of counter 3")]
        Out3 = 1 << 3,

        /// <summary>
        /// Output of counter 4.
        /// </summary>
        [Description("Output of counter 4")]
        Out4 = 1 << 4,

        /// <summary>
        /// Output of counter 5.
        /// </summary>
        [Description("Output of counter 5")]
        Out5 = 1 << 5,
    }

    /// <summary>
    /// Bits of the master mode register.
    /// </summary>
    [Flags]
    public enum Am9513MasterModeBits : ushort
    {
        /// <summary>
        /// Counters 1 and 2 as a clock: 0 = off, 1 to 3 = input divided by 5, 6 or 10.
        /// </summary>
        [Description("Counters 1 and 2 as a clock: 0 = off, 1 to 3 = input divided by 5, 6 or 10")]
        TimeOfDay = 0x0003,

        /// <summary>
        /// Counter 1 is compared with alarm 1.
        /// </summary>
        [Description("Counter 1 is compared with alarm 1")]
        Compare1 = 1 << 2,

        /// <summary>
        /// Counter 2 is compared with alarm 2.
        /// </summary>
        [Description("Counter 2 is compared with alarm 2")]
        Compare2 = 1 << 3,

        /// <summary>
        /// What feeds the frequency output pin.
        /// </summary>
        [Description("What feeds the frequency output pin")]
        FoutSource = 0x00F0,

        /// <summary>
        /// Divider of the frequency output, 0 = 16.
        /// </summary>
        [Description("Divider of the frequency output, 0 = 16")]
        FoutDivider = 0x0F00,

        /// <summary>
        /// The frequency output is off.
        /// </summary>
        [Description("The frequency output is off")]
        FoutOff = 1 << 12,

        /// <summary>
        /// Data bus width: 1 = 16 bits.
        /// </summary>
        [Description("Data bus width: 1 = 16 bits")]
        Bus16 = 1 << 13,

        /// <summary>
        /// The data pointer does not step on.
        /// </summary>
        [Description("The data pointer does not step on")]
        PointerFixed = 1 << 14,

        /// <summary>
        /// The input is divided by tens, not by sixteens.
        /// </summary>
        [Description("The input is divided by tens, not by sixteens")]
        DecimalScaler = 1 << 15,
    }

    /// <summary>
    /// Bits of a counter mode register.
    /// </summary>
    [Flags]
    public enum Am9513CounterModeBits : ushort
    {
        /// <summary>
        /// What the output pin does at the end of the count.
        /// </summary>
        [Description("What the output pin does at the end of the count")]
        OutputControl = 0x0007,

        /// <summary>
        /// Counts up instead of down.
        /// </summary>
        [Description("Counts up instead of down")]
        CountUp = 1 << 3,

        /// <summary>
        /// Counts in decimal digits.
        /// </summary>
        [Description("Counts in decimal digits")]
        Decimal = 1 << 4,

        /// <summary>
        /// Starts again by itself.
        /// </summary>
        [Description("Starts again by itself")]
        Repeat = 1 << 5,

        /// <summary>
        /// Start value alternates between the load and hold registers.
        /// </summary>
        [Description("Start value alternates between the load and hold registers")]
        ReloadLoadOrHold = 1 << 6,

        /// <summary>
        /// The gate pin restarts the counter or chooses the start value.
        /// </summary>
        [Description("The gate pin restarts the counter or chooses the start value")]
        SpecialGate = 1 << 7,

        /// <summary>
        /// What is counted.
        /// </summary>
        [Description("What is counted")]
        Source = 0x0F00,

        /// <summary>
        /// Counts falling edges.
        /// </summary>
        [Description("Counts falling edges")]
        FallingEdge = 1 << 12,

        /// <summary>
        /// How the gate pin lets the counter run.
        /// </summary>
        [Description("How the gate pin lets the counter run")]
        Gate = 0xE000,
    }
}
