//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V Platform-Level Interrupt Controller Specification, sections "Memory Map", "Interrupt Priorities" to "Interrupt Completion"
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// Bits of a priority.
    /// </summary>
    [Flags]
    public enum PlicPriorityBits : uint
    {
        /// <summary>
        /// Priority, 0 to 7.
        /// </summary>
        [Description("Priority, 0 to 7")]
        Priority = 0x00000007u,
    }
}
