//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Enum listing the different IRQ's a CPU can be triggered on
    /// </summary>
    [Flags]
    public enum IrqType : byte
    {
        /// <summary>
        /// Used to clear all Irq flags
        /// </summary>
        NONE = 0,

        /// <summary>
        /// If set, the Reset pin has been triggered
        /// </summary>
        RESET = 1 << 0,

        /// <summary>
        /// If set, the NMI pin has been triggered
        /// </summary>
        NMI = 1 << 1,

        /// <summary>
        /// If set, the IRQ pin has been triggered
        /// </summary>
        IRQ = 1 << 2,


        /// <summary>
        /// If set, the FIRQ pin has been triggered
        /// MC 6809 specific
        /// </summary>
        FIRQ = 1 << 3,

        /// <summary>
        /// If FlagRDY is set, it means the CPU is forced to stop executing
        /// </summary>
        RDY = 1 << 4,
    }
}
