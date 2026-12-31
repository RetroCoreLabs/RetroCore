//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Chips and Technologies, CS4031 CHIPSet data sheet, revision 1.0, May 1993: Port B, port 61h p.29; Fast CPU Reset and GATEA20, port 92h p.41
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Port 61h of an AT, one register.
    /// </summary>
    public enum PcAtPortBRegister
    {
        /// <summary>
        /// Port B.
        /// </summary>
        [Description("Port B: timer 2 gate, speaker, error checks and their latches")]
        [ChipRegisterBits(typeof(PcAtPortBBits), Access = RegisterAccess.ReadWrite)]
        PortB = 0,
    }

    /// <summary>
    /// Port 61h. Bits 3-0 are written and read, bits 7-4 are read only.
    /// </summary>
    [Flags]
    public enum PcAtPortBBits : byte
    {
        /// <summary>
        /// 1 = timer 2 may count.
        /// </summary>
        [Description("1 = timer 2 may count")]
        Timer2Gate = 1 << 0,

        /// <summary>
        /// 1 = the output of timer 2 goes to the speaker.
        /// </summary>
        [Description("1 = the output of timer 2 goes to the speaker")]
        SpeakerData = 1 << 1,

        /// <summary>
        /// 1 = memory parity check off and its latch cleared, 0 = on.
        /// </summary>
        [Description("1 = memory parity check off and its latch cleared, 0 = on")]
        ParityCheckOff = 1 << 2,

        /// <summary>
        /// 1 = channel check from the cards off and its latch cleared, 0 = on.
        /// </summary>
        [Description("1 = channel check from the cards off and its latch cleared, 0 = on")]
        ChannelCheckOff = 1 << 3,

        /// <summary>
        /// Changes at every memory refresh, about every 15 microseconds.
        /// </summary>
        [Description("Changes at every memory refresh, about every 15 microseconds")]
        RefreshDetect = 1 << 4,

        /// <summary>
        /// The output of timer 2.
        /// </summary>
        [Description("The output of timer 2")]
        Timer2Output = 1 << 5,

        /// <summary>
        /// A card has reported an error.
        /// </summary>
        [Description("A card has reported an error; never set here")]
        ChannelCheck = 1 << 6,

        /// <summary>
        /// A memory parity error.
        /// </summary>
        [Description("A memory parity error; never set here")]
        ParityError = 1 << 7,
    }

    /// <summary>
    /// Port 92h of an AT, one register.
    /// </summary>
    public enum PcAtFastResetRegister
    {
        /// <summary>
        /// Fast CPU reset and A20 gate.
        /// </summary>
        [Description("Fast CPU reset and A20 gate")]
        [ChipRegisterBits(typeof(PcAtFastResetBits), Access = RegisterAccess.ReadWrite)]
        FastResetA20 = 0,
    }

    /// <summary>
    /// Port 92h.
    /// </summary>
    [Flags]
    public enum PcAtFastResetBits : byte
    {
        /// <summary>
        /// A change from 0 to 1 resets the CPU.
        /// </summary>
        [Description("A change from 0 to 1 resets the CPU")]
        FastReset = 1 << 0,

        /// <summary>
        /// 1 = address line A20 passes, together with the keyboard controller's gate.
        /// </summary>
        [Description("1 = address line A20 passes, together with the keyboard controller's gate")]
        FastGateA20 = 1 << 1,
    }
}
