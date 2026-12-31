//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8237A High Performance Programmable DMA Controller, data sheet 231466: Register Description, figure 5 (definition of register codes) and figure 6 (word count and address register command codes)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.DMA
{
    /// <summary>
    /// Bits of a write to the 8237A request register.
    /// </summary>
    [Flags]
    public enum DmaRequestBits : byte
    {
        /// <summary>
        /// Channel number.
        /// </summary>
        [Description("Channel number")]
        ChannelSelect = 0x03,

        /// <summary>
        /// Set the request.
        /// </summary>
        [Description("Set the request (0 = clear it)")]
        SetRequest = 1 << 2,
    }

    /// <summary>
    /// Bits of a write to the 8237A single mask register.
    /// </summary>
    [Flags]
    public enum DmaSingleMaskBits : byte
    {
        /// <summary>
        /// Channel number.
        /// </summary>
        [Description("Channel number")]
        ChannelSelect = 0x03,

        /// <summary>
        /// Mask the channel.
        /// </summary>
        [Description("Mask the channel (0 = open it)")]
        SetMask = 1 << 2,
    }

    /// <summary>
    /// One bit for each channel of the 8237A.
    /// </summary>
    [Flags]
    public enum DmaChannelBits : byte
    {
        /// <summary>
        /// Channel 0.
        /// </summary>
        [Description("Channel 0")]
        Channel0 = 1 << 0,

        /// <summary>
        /// Channel 1.
        /// </summary>
        [Description("Channel 1")]
        Channel1 = 1 << 1,

        /// <summary>
        /// Channel 2.
        /// </summary>
        [Description("Channel 2")]
        Channel2 = 1 << 2,

        /// <summary>
        /// Channel 3.
        /// </summary>
        [Description("Channel 3")]
        Channel3 = 1 << 3,
    }

    /// <summary>
    /// Registers inside the 8237A, for the register list of the tools.
    /// </summary>
    public enum I8237InternalRegister
    {
        /// <summary>
        /// Channel 0 current address.
        /// </summary>
        [Description("Channel 0 current address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch0CurrentAddress = 0x00,

        /// <summary>
        /// Channel 0 current word count.
        /// </summary>
        [Description("Channel 0 current word count: transfers left, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch0CurrentCount = 0x01,

        /// <summary>
        /// Channel 0 base address.
        /// </summary>
        [Description("Channel 0 base address: loaded again at the end when autoinitialize is on; the processor cannot read it")]
        Ch0BaseAddress = 0x02,

        /// <summary>
        /// Channel 0 base word count.
        /// </summary>
        [Description("Channel 0 base word count; the processor cannot read it")]
        Ch0BaseCount = 0x03,

        /// <summary>
        /// Channel 0 mode.
        /// </summary>
        [Description("Channel 0 mode; the processor cannot read it")]
        [ChipRegisterBits(typeof(DmaModeBits))]
        [ChipRegisterWidth(1)]
        Ch0Mode = 0x04,

        /// <summary>
        /// Channel 1 current address.
        /// </summary>
        [Description("Channel 1 current address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch1CurrentAddress = 0x08,

        /// <summary>
        /// Channel 1 current word count.
        /// </summary>
        [Description("Channel 1 current word count: transfers left, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch1CurrentCount = 0x09,

        /// <summary>
        /// Channel 1 base address.
        /// </summary>
        [Description("Channel 1 base address: loaded again at the end when autoinitialize is on; the processor cannot read it")]
        Ch1BaseAddress = 0x0A,

        /// <summary>
        /// Channel 1 base word count.
        /// </summary>
        [Description("Channel 1 base word count; the processor cannot read it")]
        Ch1BaseCount = 0x0B,

        /// <summary>
        /// Channel 1 mode.
        /// </summary>
        [Description("Channel 1 mode; the processor cannot read it")]
        [ChipRegisterBits(typeof(DmaModeBits))]
        [ChipRegisterWidth(1)]
        Ch1Mode = 0x0C,

        /// <summary>
        /// Channel 2 current address.
        /// </summary>
        [Description("Channel 2 current address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch2CurrentAddress = 0x10,

        /// <summary>
        /// Channel 2 current word count.
        /// </summary>
        [Description("Channel 2 current word count: transfers left, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch2CurrentCount = 0x11,

        /// <summary>
        /// Channel 2 base address.
        /// </summary>
        [Description("Channel 2 base address: loaded again at the end when autoinitialize is on; the processor cannot read it")]
        Ch2BaseAddress = 0x12,

        /// <summary>
        /// Channel 2 base word count.
        /// </summary>
        [Description("Channel 2 base word count; the processor cannot read it")]
        Ch2BaseCount = 0x13,

        /// <summary>
        /// Channel 2 mode.
        /// </summary>
        [Description("Channel 2 mode; the processor cannot read it")]
        [ChipRegisterBits(typeof(DmaModeBits))]
        [ChipRegisterWidth(1)]
        Ch2Mode = 0x14,

        /// <summary>
        /// Channel 3 current address.
        /// </summary>
        [Description("Channel 3 current address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch3CurrentAddress = 0x18,

        /// <summary>
        /// Channel 3 current word count.
        /// </summary>
        [Description("Channel 3 current word count: transfers left, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Ch3CurrentCount = 0x19,

        /// <summary>
        /// Channel 3 base address.
        /// </summary>
        [Description("Channel 3 base address: loaded again at the end when autoinitialize is on; the processor cannot read it")]
        Ch3BaseAddress = 0x1A,

        /// <summary>
        /// Channel 3 base word count.
        /// </summary>
        [Description("Channel 3 base word count; the processor cannot read it")]
        Ch3BaseCount = 0x1B,

        /// <summary>
        /// Channel 3 mode.
        /// </summary>
        [Description("Channel 3 mode; the processor cannot read it")]
        [ChipRegisterBits(typeof(DmaModeBits))]
        [ChipRegisterWidth(1)]
        Ch3Mode = 0x1C,

        /// <summary>
        /// Command register.
        /// </summary>
        [Description("Command register; the processor cannot read it")]
        [ChipRegisterBits(typeof(DmaCommandBits))]
        [ChipRegisterWidth(1)]
        Command = 0x20,

        /// <summary>
        /// Status register, looked at without clearing it.
        /// </summary>
        [Description("Status register, looked at without clearing it")]
        [ChipRegisterBits(typeof(DmaStatusBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Status = 0x21,

        /// <summary>
        /// Request register.
        /// </summary>
        [Description("Request register: transfers asked for by the program")]
        [ChipRegisterBits(typeof(DmaChannelBits))]
        [ChipRegisterWidth(1)]
        SoftwareRequest = 0x22,

        /// <summary>
        /// Mask register, 1 = masked.
        /// </summary>
        [Description("Mask register, 1 = masked")]
        [ChipRegisterBits(typeof(DmaChannelBits))]
        [ChipRegisterWidth(1)]
        Mask = 0x23,

        /// <summary>
        /// Temporary register.
        /// </summary>
        [Description("Temporary register: the last byte of a memory-to-memory transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Temporary = 0x24,

        /// <summary>
        /// Byte pointer flip-flop.
        /// </summary>
        [Description("Byte pointer flip-flop: 0 = low byte next, 1 = high byte next")]
        [ChipRegisterWidth(1)]
        BytePointer = 0x25,

        /// <summary>
        /// DREQ inputs, 1 = request active.
        /// </summary>
        [Description("DREQ inputs, 1 = request active")]
        [ChipRegisterBits(typeof(DmaChannelBits))]
        [ChipRegisterWidth(1)]
        RequestLines = 0x26,

        /// <summary>
        /// Channel that has the highest priority now.
        /// </summary>
        [Description("Channel that has the highest priority now")]
        [ChipRegisterWidth(1)]
        HighestPriority = 0x27,
    }
}
