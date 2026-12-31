//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   AST Research, Async Cluster Adapter User's Manual, 000344-001A, June 1986, p.4-1 to 4-6, figures 4-1 and 4-2 (vector register), as cited in AstFourPortCard.cs
//   National Semiconductor NS16450: the bit lists of the Ns16550 enums are used as they are
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The interrupt identification of the NS16450.
    /// </summary>
    [Flags]
    public enum AstFourPortInterruptIdBits : byte
    {
        /// <summary>
        /// 1 = no interrupt waits, 0 = one does.
        /// </summary>
        [Description("1 = no interrupt waits, 0 = one does")]
        NoneWaiting = 1 << 0,

        /// <summary>
        /// Which one.
        /// </summary>
        [Description("Which one: 3 = line status, 2 = a byte received, 1 = transmitter empty, 0 = modem status")]
        Source = 3 << 1,
    }

    /// <summary>
    /// The interrupt vector, channel 4 only; on channels 1 to 3 the port is a plain byte.
    /// </summary>
    [Flags]
    public enum AstFourPortVectorBits : byte
    {
        /// <summary>
        /// 0 = channel 1 asks for an interrupt.
        /// </summary>
        [Description("0 = channel 1 asks for an interrupt")]
        Channel1Quiet = 1 << 0,

        /// <summary>
        /// 0 = channel 2 asks for an interrupt.
        /// </summary>
        [Description("0 = channel 2 asks for an interrupt")]
        Channel2Quiet = 1 << 1,

        /// <summary>
        /// 0 = channel 3 asks for an interrupt.
        /// </summary>
        [Description("0 = channel 3 asks for an interrupt")]
        Channel3Quiet = 1 << 2,

        /// <summary>
        /// 0 = channel 4 asks for an interrupt.
        /// </summary>
        [Description("0 = channel 4 asks for an interrupt")]
        Channel4Quiet = 1 << 3,

        /// <summary>
        /// Not used, reads 7.
        /// </summary>
        [Description("Not used, reads 7")]
        NotUsed = 7 << 4,

        /// <summary>
        /// 1 = the card's shared interrupt line is on.
        /// </summary>
        [Description("1 = the card's shared interrupt line is on")]
        GlobalInterruptEnable = 1 << 7,
    }
}
