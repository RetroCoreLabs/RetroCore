//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, PC AT Technical Reference, 1502494, March 1984, Page Register Addresses p.1-13 and Programming the 16-Bit DMA Channels p.1-14 and 1-15
//   Chips and Technologies, CS4031 CHIPSet data sheet, revision 1.0, May 1993, DMA Page Registers p.40
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The DMA page registers of the AT, by their offset from port 81h.
    /// </summary>
    public enum PcAtDmaPageRegister
    {
        /// <summary>
        /// Port 81h.
        /// </summary>
        [Description("Port 81h: page of DMA channel 2, address bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2 = 0x0,

        /// <summary>
        /// Port 82h.
        /// </summary>
        [Description("Port 82h: page of DMA channel 3, address bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel3 = 0x1,

        /// <summary>
        /// Port 83h.
        /// </summary>
        [Description("Port 83h: page of DMA channel 1, address bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1 = 0x2,

        /// <summary>
        /// Port 84h.
        /// </summary>
        [Description("Port 84h: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare84 = 0x3,

        /// <summary>
        /// Port 85h.
        /// </summary>
        [Description("Port 85h: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare85 = 0x4,

        /// <summary>
        /// Port 86h.
        /// </summary>
        [Description("Port 86h: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare86 = 0x5,

        /// <summary>
        /// Port 87h.
        /// </summary>
        [Description("Port 87h: page of DMA channel 0, address bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel0 = 0x6,

        /// <summary>
        /// Port 88h.
        /// </summary>
        [Description("Port 88h: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare88 = 0x7,

        /// <summary>
        /// Port 89h.
        /// </summary>
        [Description("Port 89h: page of DMA channel 6, address bits 23-17 in bits 7-1, bit 0 not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel6 = 0x8,

        /// <summary>
        /// Port 8Ah.
        /// </summary>
        [Description("Port 8Ah: page of DMA channel 7, address bits 23-17 in bits 7-1, bit 0 not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel7 = 0x9,

        /// <summary>
        /// Port 8Bh.
        /// </summary>
        [Description("Port 8Bh: page of DMA channel 5, address bits 23-17 in bits 7-1, bit 0 not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel5 = 0xA,

        /// <summary>
        /// Port 8Ch.
        /// </summary>
        [Description("Port 8Ch: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare8C = 0xB,

        /// <summary>
        /// Port 8Dh.
        /// </summary>
        [Description("Port 8Dh: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare8D = 0xC,

        /// <summary>
        /// Port 8Eh.
        /// </summary>
        [Description("Port 8Eh: a register no DMA channel uses")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Spare8E = 0xD,

        /// <summary>
        /// Port 8Fh.
        /// </summary>
        [Description("Port 8Fh: page of the memory refresh")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Refresh = 0xE,
    }
}
