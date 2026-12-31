//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, PC XT Technical Reference, 6361459, April 1984, I/O address map p.1-22: DMA page registers at 080-083. It does not say which address is which channel.
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.PCXT
{
    /// <summary>
    /// The DMA page registers of the XT, by their offset from port 81h.
    /// </summary>
    public enum PcXtDmaPageRegister
    {
        /// <summary>
        /// Port 81h.
        /// </summary>
        [Description("Port 81h: page of DMA channel 2 (diskette), address bits 19-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2 = 0x0,

        /// <summary>
        /// Port 82h.
        /// </summary>
        [Description("Port 82h: page of DMA channel 3 (fixed disk), address bits 19-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel3 = 0x1,

        /// <summary>
        /// Port 83h.
        /// </summary>
        [Description("Port 83h: page of DMA channel 1, address bits 19-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1 = 0x2,

        /// <summary>
        /// Port 87h.
        /// </summary>
        [Description("Port 87h: page of DMA channel 0, address bits 19-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel0 = 0x6,
    }
}
