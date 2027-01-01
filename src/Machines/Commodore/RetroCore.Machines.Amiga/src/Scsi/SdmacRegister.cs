//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Scsi
{
    /// <summary>
    /// The registers of the SDMAC of the Amiga 3000, as offsets from $DD0000.
    /// </summary>
    /// <remarks>
    /// The sources are those of the chip's class. The addresses that start, flush, clear and stop the DMA ($12, $16, $1A,
    /// $3E) act on any use and hold nothing.
    /// </remarks>
    public enum SdmacRegister
    {
        /// <summary>
        /// Words to move. It is kept and stops nothing.
        /// </summary>
        [Description("Words to move. It is kept and stops nothing")]
        [ChipRegisterWidth(4)]
        TransferCount = 0x04,

        /// <summary>
        /// DMA direction, interrupts, reset.
        /// </summary>
        [Description("DMA direction, interrupts, reset")]
        [ChipRegisterBits(typeof(SdmacControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x0A,

        /// <summary>
        /// Where in memory the DMA goes now.
        /// </summary>
        [Description("Where in memory the DMA goes now")]
        [ChipRegisterWidth(4)]
        Address = 0x0C,

        /// <summary>
        /// What asks for an interrupt.
        /// </summary>
        [Description("What asks for an interrupt")]
        [ChipRegisterBits(typeof(A590InterruptBits), Access = RegisterAccess.ReadOnly)]
        InterruptStatus = 0x1E,

        /// <summary>
        /// SCSI chip: read its status, write the number of its register.
        /// </summary>
        [Description("SCSI chip: read its status, write the number of its register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ScsiStatus = 0x40,

        /// <summary>
        /// SCSI chip: the register that was picked. Reading may change it.
        /// </summary>
        [Description("SCSI chip: the register that was picked. Reading may change it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ScsiData = 0x42,
    }

    /// <summary>
    /// Offset $0A.
    /// </summary>
    [Flags]
    public enum SdmacControlBits : ushort
    {
        /// <summary>
        /// DMA from memory to the disk.
        /// </summary>
        [Description("DMA from memory to the disk")]
        ToDevice = 1 << 1,

        /// <summary>
        /// The chip may interrupt.
        /// </summary>
        [Description("The chip may interrupt")]
        InterruptEnable = 1 << 2,

        /// <summary>
        /// Holds the ports in reset.
        /// </summary>
        [Description("Holds the ports in reset")]
        ResetPorts = 1 << 4,
    }
}
