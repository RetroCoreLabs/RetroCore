//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, sections 4.8 to 4.11
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Bits of the user DVMA enable register.
    /// </summary>
    [Flags]
    public enum Sun3UdvmaBits : byte
    {
        /// <summary>
        /// Devices may reach context 0.
        /// </summary>
        [Description("Devices may reach context 0")]
        Context0 = 1 << 0,

        /// <summary>
        /// Devices may reach context 1.
        /// </summary>
        [Description("Devices may reach context 1")]
        Context1 = 1 << 1,

        /// <summary>
        /// Devices may reach context 2.
        /// </summary>
        [Description("Devices may reach context 2")]
        Context2 = 1 << 2,

        /// <summary>
        /// Devices may reach context 3.
        /// </summary>
        [Description("Devices may reach context 3")]
        Context3 = 1 << 3,

        /// <summary>
        /// Devices may reach context 4.
        /// </summary>
        [Description("Devices may reach context 4")]
        Context4 = 1 << 4,

        /// <summary>
        /// Devices may reach context 5.
        /// </summary>
        [Description("Devices may reach context 5")]
        Context5 = 1 << 5,

        /// <summary>
        /// Devices may reach context 6.
        /// </summary>
        [Description("Devices may reach context 6")]
        Context6 = 1 << 6,

        /// <summary>
        /// Devices may reach context 7.
        /// </summary>
        [Description("Devices may reach context 7")]
        Context7 = 1 << 7,
    }

    /// <summary>
    /// Bits of the diagnostic register.
    /// </summary>
    [Flags]
    public enum Sun3DiagLedBits : byte
    {
        /// <summary>
        /// One light each: 0 = lit.
        /// </summary>
        [Description("One light each: 0 = lit")]
        Lights = 0xFF,
    }
}
