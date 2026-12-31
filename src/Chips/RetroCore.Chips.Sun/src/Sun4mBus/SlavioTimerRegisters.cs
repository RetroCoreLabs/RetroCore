//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   801-3137-10 SPARCclassic Engine OEM Technical Manual, Part Three, NCR89C105 Chip Specification,
//   Table 6-25 and Figures 6-14 to 6-18 (pages 6-41 to 6-45)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the counter each processor has.
    /// </summary>
    public enum SlavioProcessorCounterRegister
    {
        /// <summary>
        /// Limit, or the high word in user timer mode; a read clears the interrupt.
        /// </summary>
        [Description("Limit, or the high word in user timer mode; a read clears the interrupt")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.ReadHasSideEffects)]
        Limit = 0x0,

        /// <summary>
        /// Present count, or the low word in user timer mode.
        /// </summary>
        [Description("Present count, or the low word in user timer mode")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.ReadWrite)]
        Counter = 0x4,

        /// <summary>
        /// Sets the limit without starting the count again.
        /// </summary>
        [Description("Sets the limit without starting the count again")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.WriteOnly)]
        LimitKeepCount = 0x8,

        /// <summary>
        /// Starts and stops the user timer.
        /// </summary>
        [Description("Starts and stops the user timer")]
        [ChipRegisterBits(typeof(SlavioUserTimerRunBits), Access = RegisterAccess.ReadWrite)]
        UserTimerRun = 0xC,
    }

    /// <summary>
    /// Registers of the counter shared by all processors.
    /// </summary>
    public enum SlavioSystemCounterRegister
    {
        /// <summary>
        /// Limit; a read clears the interrupt.
        /// </summary>
        [Description("Limit; a read clears the interrupt")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.ReadHasSideEffects)]
        Limit = 0x0,

        /// <summary>
        /// Present count.
        /// </summary>
        [Description("Present count")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.ReadOnly)]
        Counter = 0x4,

        /// <summary>
        /// Sets the limit without starting the count again.
        /// </summary>
        [Description("Sets the limit without starting the count again")]
        [ChipRegisterBits(typeof(SlavioCounterBits), Access = RegisterAccess.WriteOnly)]
        LimitKeepCount = 0x8,

        /// <summary>
        /// Picks counter or user timer for each processor.
        /// </summary>
        [Description("Picks counter or user timer for each processor")]
        [ChipRegisterBits(typeof(SlavioTimerConfigurationBits), Access = RegisterAccess.ReadWrite)]
        Configuration = 0x10,
    }

    /// <summary>
    /// Bits of the count and limit registers.
    /// </summary>
    [Flags]
    public enum SlavioCounterBits : uint
    {
        /// <summary>
        /// Count or limit in steps of 500 ns.
        /// </summary>
        [Description("Count or limit in steps of 500 ns")]
        Value = 0x7FFFFE00u,

        /// <summary>
        /// The count has reached the limit.
        /// </summary>
        [Description("The count has reached the limit")]
        LimitReached = 1u << 31,
    }

    /// <summary>
    /// Bits of the user timer start and stop register.
    /// </summary>
    [Flags]
    public enum SlavioUserTimerRunBits : uint
    {
        /// <summary>
        /// 1 = the user timer counts, 0 = it stands still.
        /// </summary>
        [Description("1 = the user timer counts, 0 = it stands still")]
        Run = 1u << 0,
    }

    /// <summary>
    /// Bits of the timer configuration register.
    /// </summary>
    [Flags]
    public enum SlavioTimerConfigurationBits : uint
    {
        /// <summary>
        /// Processor 0: 1 = user timer, 0 = counter with interrupt.
        /// </summary>
        [Description("Processor 0: 1 = user timer, 0 = counter with interrupt")]
        Processor0UserTimer = 1u << 0,

        /// <summary>
        /// Processor 1: 1 = user timer, 0 = counter with interrupt.
        /// </summary>
        [Description("Processor 1: 1 = user timer, 0 = counter with interrupt")]
        Processor1UserTimer = 1u << 1,

        /// <summary>
        /// Processor 2: 1 = user timer, 0 = counter with interrupt.
        /// </summary>
        [Description("Processor 2: 1 = user timer, 0 = counter with interrupt")]
        Processor2UserTimer = 1u << 2,

        /// <summary>
        /// Processor 3: 1 = user timer, 0 = counter with interrupt.
        /// </summary>
        [Description("Processor 3: 1 = user timer, 0 = counter with interrupt")]
        Processor3UserTimer = 1u << 3,
    }
}
