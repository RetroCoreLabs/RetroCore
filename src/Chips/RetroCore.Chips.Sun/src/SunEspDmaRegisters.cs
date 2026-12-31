//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR89C100 SBus Master I/O Controller (Sun part 801-3137-10, part two), pages 3-25 to 3-31 (DMA2)
//   S4 Chip Set (960-1043-03), S4-DMA chapter, sections 5.2 to 5.5 (older chip)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// SCSI transfer registers of the S4-DMA chip.
    /// </summary>
    public enum SunEspS4DmaRegister
    {
        /// <summary>
        /// State and control of the transfer; a read drops the end-of-count interrupt.
        /// </summary>
        [Description("State and control of the transfer; a read drops the end-of-count interrupt")]
        [ChipRegisterBits(typeof(SunEspS4DmaCsrBits), Access = RegisterAccess.ReadHasSideEffects)]
        ControlStatus = 0x0,

        /// <summary>
        /// Memory address of the transfer.
        /// </summary>
        [Description("Memory address of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Address = 0x4,

        /// <summary>
        /// Bytes left to transfer.
        /// </summary>
        [Description("Bytes left to transfer")]
        [ChipRegisterBits(typeof(SunEspDmaByteCountBits), Access = RegisterAccess.ReadWrite)]
        ByteCount = 0x8,
    }

    /// <summary>
    /// Bits of the byte count register.
    /// </summary>
    [Flags]
    public enum SunEspDmaByteCountBits : uint
    {
        /// <summary>
        /// Bytes left.
        /// </summary>
        [Description("Bytes left")]
        Count = 0x00FFFFFFu,
    }

    /// <summary>
    /// Bits of the control and status register of the DMA2 chip.
    /// </summary>
    [Flags]
    public enum SunEspDma2CsrBits : uint
    {
        /// <summary>
        /// The SCSI chip or the end of the count asks for an interrupt (read only).
        /// </summary>
        [Description("The SCSI chip or the end of the count asks for an interrupt (read only)")]
        InterruptPending = 1u << 0,

        /// <summary>
        /// A transfer met a memory error (read only).
        /// </summary>
        [Description("A transfer met a memory error (read only)")]
        ErrorPending = 1u << 1,

        /// <summary>
        /// The buffer is being written to memory (read only).
        /// </summary>
        [Description("The buffer is being written to memory (read only)")]
        Draining = 0x0000000Cu,

        /// <summary>
        /// The two causes above give an interrupt.
        /// </summary>
        [Description("The two causes above give an interrupt")]
        InterruptEnable = 1u << 4,

        /// <summary>
        /// Writing 1 empties the buffer; reads 0.
        /// </summary>
        [Description("Writing 1 empties the buffer; reads 0")]
        Invalidate = 1u << 5,

        /// <summary>
        /// A register was reached with the wrong size; write 1 to clear.
        /// </summary>
        [Description("A register was reached with the wrong size; write 1 to clear")]
        SlaveError = 1u << 6,

        /// <summary>
        /// The SCSI chip and this part are held in reset.
        /// </summary>
        [Description("The SCSI chip and this part are held in reset")]
        Reset = 1u << 7,

        /// <summary>
        /// Direction: 1 = into memory.
        /// </summary>
        [Description("Direction: 1 = into memory")]
        Write = 1u << 8,

        /// <summary>
        /// The SCSI chip may transfer to and from memory.
        /// </summary>
        [Description("The SCSI chip may transfer to and from memory")]
        EnableDma = 1u << 9,

        /// <summary>
        /// The byte counter counts.
        /// </summary>
        [Description("The byte counter counts")]
        EnableCount = 1u << 13,

        /// <summary>
        /// The byte counter reached zero.
        /// </summary>
        [Description("The byte counter reached zero")]
        TerminalCount = 1u << 14,

        /// <summary>
        /// Reads of this register do not empty the buffer to memory.
        /// </summary>
        [Description("Reads of this register do not empty the buffer to memory")]
        DisableCsrDrain = 1u << 16,

        /// <summary>
        /// Reads of the SCSI chip do not empty the buffer to memory.
        /// </summary>
        [Description("Reads of the SCSI chip do not empty the buffer to memory")]
        DisableScsiDrain = 1u << 17,

        /// <summary>
        /// Burst length on the SBus.
        /// </summary>
        [Description("Burst length on the SBus")]
        BurstSize = 0x000C0000u,

        /// <summary>
        /// Loading the address leaves the buffer alone.
        /// </summary>
        [Description("Loading the address leaves the buffer alone")]
        Diagnostic = 1u << 20,

        /// <summary>
        /// SCSI chip transfers take two clocks.
        /// </summary>
        [Description("SCSI chip transfers take two clocks")]
        TwoCycle = 1u << 21,

        /// <summary>
        /// Faster cycles for the SCSI chip.
        /// </summary>
        [Description("Faster cycles for the SCSI chip")]
        Faster = 1u << 22,

        /// <summary>
        /// The end of the count gives no interrupt.
        /// </summary>
        [Description("The end of the count gives no interrupt")]
        CountInterruptDisable = 1u << 23,

        /// <summary>
        /// A second address and count may wait their turn.
        /// </summary>
        [Description("A second address and count may wait their turn")]
        EnableNext = 1u << 24,

        /// <summary>
        /// The part can answer transfer requests (read only).
        /// </summary>
        [Description("The part can answer transfer requests (read only)")]
        DmaOn = 1u << 25,

        /// <summary>
        /// Address and count are valid (read only).
        /// </summary>
        [Description("Address and count are valid (read only)")]
        AddressLoaded = 1u << 26,

        /// <summary>
        /// The second address and count are waiting (read only).
        /// </summary>
        [Description("The second address and count are waiting (read only)")]
        NextAddressLoaded = 1u << 27,

        /// <summary>
        /// Number of this chip, 10 (read only).
        /// </summary>
        [Description("Number of this chip, 10 (read only)")]
        DeviceId = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the control and status register of the S4-DMA chip.
    /// </summary>
    [Flags]
    public enum SunEspS4DmaCsrBits : uint
    {
        /// <summary>
        /// The SCSI chip or the end of the count asks for an interrupt (read only).
        /// </summary>
        [Description("The SCSI chip or the end of the count asks for an interrupt (read only)")]
        InterruptPending = 1u << 0,

        /// <summary>
        /// A transfer met a memory error (read only).
        /// </summary>
        [Description("A transfer met a memory error (read only)")]
        ErrorPending = 1u << 1,

        /// <summary>
        /// Bytes waiting in the pack register (read only).
        /// </summary>
        [Description("Bytes waiting in the pack register (read only)")]
        PackCount = 0x0000000Cu,

        /// <summary>
        /// The cause above gives an interrupt.
        /// </summary>
        [Description("The cause above gives an interrupt")]
        InterruptEnable = 1u << 4,

        /// <summary>
        /// Writing 1 throws away the pack register; reads 0.
        /// </summary>
        [Description("Writing 1 throws away the pack register; reads 0")]
        Flush = 1u << 5,

        /// <summary>
        /// Writing 1 sends the pack register to memory; clears itself.
        /// </summary>
        [Description("Writing 1 sends the pack register to memory; clears itself")]
        Drain = 1u << 6,

        /// <summary>
        /// The SCSI chip and this chip are held in reset.
        /// </summary>
        [Description("The SCSI chip and this chip are held in reset")]
        Reset = 1u << 7,

        /// <summary>
        /// Direction: 1 = into memory.
        /// </summary>
        [Description("Direction: 1 = into memory")]
        Write = 1u << 8,

        /// <summary>
        /// The SCSI chip may transfer to and from memory.
        /// </summary>
        [Description("The SCSI chip may transfer to and from memory")]
        EnableDma = 1u << 9,

        /// <summary>
        /// A transfer is going on: do not reset or flush (read only).
        /// </summary>
        [Description("A transfer is going on: do not reset or flush (read only)")]
        RequestPending = 1u << 10,

        /// <summary>
        /// Number of the next byte in the word (read only).
        /// </summary>
        [Description("Number of the next byte in the word (read only)")]
        NextByte = 0x00001800u,

        /// <summary>
        /// The byte counter counts.
        /// </summary>
        [Description("The byte counter counts")]
        EnableCount = 1u << 13,

        /// <summary>
        /// The byte counter reached zero (read only).
        /// </summary>
        [Description("The byte counter reached zero (read only)")]
        TerminalCount = 1u << 14,

        /// <summary>
        /// Only for Ethernet: cycles suit the ILACC chip.
        /// </summary>
        [Description("Only for Ethernet: cycles suit the ILACC chip")]
        Ilacc = 1u << 15,

        /// <summary>
        /// Number of this chip, 8 (read only).
        /// </summary>
        [Description("Number of this chip, 8 (read only)")]
        DeviceId = 0xF0000000u,
    }
}
