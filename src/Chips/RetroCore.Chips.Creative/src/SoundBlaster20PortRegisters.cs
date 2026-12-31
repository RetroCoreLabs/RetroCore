//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Creative Labs, Sound Blaster Series Hardware Programming Guide: chapter 2 Table 2-1 DSP I/O Ports, appendix A SB2.0 I/O Address Map, Table A-5 and A-6 (p.A-4)
//   Yamaha, YM3812 Application Manual, LSI-2438124, June 1994, p.23 (status byte), as cited in the YM3812 class; not read again for this list
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The DSP reset port.
    /// </summary>
    [Flags]
    public enum SoundBlaster20ResetBits : byte
    {
        /// <summary>
        /// 1 = the DSP is held in reset, 0 = it runs.
        /// </summary>
        [Description("1 = the DSP is held in reset, 0 = it runs")]
        Reset = 1 << 0,
    }

    /// <summary>
    /// The status byte of the FM chip.
    /// </summary>
    [Flags]
    public enum SoundBlaster20FmStatusBits : byte
    {
        /// <summary>
        /// Timer 2 has run out.
        /// </summary>
        [Description("Timer 2 has run out")]
        Timer2 = 1 << 5,

        /// <summary>
        /// Timer 1 has run out.
        /// </summary>
        [Description("Timer 1 has run out")]
        Timer1 = 1 << 6,

        /// <summary>
        /// One of the timers has run out and asks for an interrupt.
        /// </summary>
        [Description("One of the timers has run out and asks for an interrupt")]
        Interrupt = 1 << 7,
    }
}
