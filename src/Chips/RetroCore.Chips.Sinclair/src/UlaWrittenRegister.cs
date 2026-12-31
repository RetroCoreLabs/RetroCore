//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// What the ULA holds from the last write to port $FE.
    /// </summary>
    /// <remarks>
    /// Sinclair ZX Spectrum BASIC programming, chapter 23.
    /// </remarks>
    public enum UlaWrittenRegister
    {
        /// <summary>
        /// Border colour, tape and loudspeaker. Write only; shows the value last written.
        /// </summary>
        [Description("Border colour, tape and loudspeaker. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(UlaPortWriteBits))]
        PortFE = 0x00,
    }

    /// <summary>
    /// Port $FE, written.
    /// </summary>
    [Flags]
    public enum UlaPortWriteBits : byte
    {
        /// <summary>
        /// Border colour, 0 to 7.
        /// </summary>
        [Description("Border colour, 0 to 7")]
        Border = 0x07,

        /// <summary>
        /// Tape output.
        /// </summary>
        [Description("Tape output")]
        Mic = 1 << 3,

        /// <summary>
        /// Loudspeaker.
        /// </summary>
        [Description("Loudspeaker")]
        Ear = 1 << 4,
    }
}
