//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional: a device whose rules depend on where a channel program ends. A disk's file
    /// mask goes back to zero "at end of CCW chain" (IBM 3830/3330 reference GA26-1592-5 page
    /// 28), and its one-Set-File-Mask-per-chain and write-order checks start again there.
    /// </summary>
    /// <remarks>
    /// The channel calls <see cref="ChainEnded"/> once per channel program that reached the
    /// device: when the subchannel becomes available after the program (its ending status
    /// accepted, HALT or CLEAR completed), or when START I/O ends the program at the first
    /// command (the command refused at initial selection, or an immediate operation with no
    /// chaining). A START I/O refused before the device is selected (busy, status pending,
    /// a bad CAW or first CCW) started no chain and gives no call.
    /// </remarks>
    public interface IS370ChainAwareDevice
    {
        /// <summary>The channel program that was running on this device has ended.</summary>
        void ChainEnded();
    }
}
