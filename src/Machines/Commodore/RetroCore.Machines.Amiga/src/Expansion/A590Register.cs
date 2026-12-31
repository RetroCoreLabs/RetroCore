//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Expansion
{
    /// <summary>
    /// The registers of the A590 and A2091 hard disk card, as offsets from the place the card is given.
    /// </summary>
    /// <remarks>
    /// The page A2091 and A590 SCSI controllers named in A590Board. The addresses that start, stop, clear and flush the
    /// DMA ($E0, $E2, $E4, $E8) act on any use and hold nothing.
    /// </remarks>
    public enum A590Register
    {
        /// <summary>
        /// What asks for an interrupt.
        /// </summary>
        [Description("What asks for an interrupt")]
        [ChipRegisterBits(typeof(A590InterruptBits), Access = RegisterAccess.ReadOnly)]
        InterruptStatus = 0x40,

        /// <summary>
        /// DMA direction, interrupts, reset.
        /// </summary>
        [Description("DMA direction, interrupts, reset")]
        [ChipRegisterBits(typeof(A590ControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x42,

        /// <summary>
        /// Where in memory the DMA goes now; write only, two words.
        /// </summary>
        [Description("Where in memory the DMA goes now; write only, two words")]
        [ChipRegisterWidth(4)]
        Address = 0x84,

        /// <summary>
        /// SCSI chip: read its status, write the number of its register.
        /// </summary>
        [Description("SCSI chip: read its status, write the number of its register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ScsiStatus = 0x90,

        /// <summary>
        /// SCSI chip: the register that was picked. Reading may change it.
        /// </summary>
        [Description("SCSI chip: the register that was picked. Reading may change it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ScsiData = 0x92,

        /// <summary>
        /// The switches on the card.
        /// </summary>
        [Description("The switches on the card")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Switches = 0xC0,
    }

    /// <summary>
    /// Offset $40.
    /// </summary>
    [Flags]
    public enum A590InterruptBits : ushort
    {
        /// <summary>
        /// The DMA buffer is empty.
        /// </summary>
        [Description("The DMA buffer is empty")]
        FifoEmpty = 1 << 0,

        /// <summary>
        /// The card asks for an interrupt.
        /// </summary>
        [Description("The card asks for an interrupt")]
        Pending = 1 << 4,

        /// <summary>
        /// The transfer is done.
        /// </summary>
        [Description("The transfer is done")]
        EndOfTransfer = 1 << 5,

        /// <summary>
        /// The SCSI chip asks.
        /// </summary>
        [Description("The SCSI chip asks")]
        ScsiInterrupt = 1 << 6,

        /// <summary>
        /// Level of the interrupt pin of the SCSI chip.
        /// </summary>
        [Description("Level of the interrupt pin of the SCSI chip")]
        ScsiLine = 1 << 7,
    }

    /// <summary>
    /// Offset $42.
    /// </summary>
    [Flags]
    public enum A590ControlBits : ushort
    {
        /// <summary>
        /// DMA from memory to the disk.
        /// </summary>
        [Description("DMA from memory to the disk")]
        ToDevice = 1 << 3,

        /// <summary>
        /// The card may interrupt.
        /// </summary>
        [Description("The card may interrupt")]
        InterruptEnable = 1 << 4,

        /// <summary>
        /// Holds the ports in reset.
        /// </summary>
        [Description("Holds the ports in reset")]
        ResetPorts = 1 << 6,
    }
}
