//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.DMA
{
    /// <summary>Read a byte from system memory at a 16-bit DMA offset. The machine adds the channel's page to form the physical address.</summary>
    /// <param name="offset">16-bit current-address value the DMA presents.</param>
    /// <returns>The byte read from memory.</returns>
    public delegate byte DmaMemoryReadHandler(ushort offset);

    /// <summary>Write a byte to system memory at a 16-bit DMA offset. The machine adds the channel's page to form the physical address.</summary>
    /// <param name="offset">16-bit current-address value the DMA presents.</param>
    /// <param name="value">The byte to write.</param>
    public delegate void DmaMemoryWriteHandler(ushort offset, byte value);

    /// <summary>Read a byte from the peripheral on a channel (I/O→memory transfer, e.g. a floppy read).</summary>
    /// <param name="channel">DMA channel (0-3).</param>
    /// <returns>The byte the peripheral places on the bus.</returns>
    public delegate byte DmaIoReadHandler(int channel);

    /// <summary>Write a byte to the peripheral on a channel (memory→I/O transfer, e.g. a floppy write).</summary>
    /// <param name="channel">DMA channel (0-3).</param>
    /// <param name="value">The byte sent to the peripheral.</param>
    public delegate void DmaIoWriteHandler(int channel, byte value);

    /// <summary>Hold-request line to the CPU — the DMA is asking for (or releasing) the bus.</summary>
    /// <param name="requesting">True when requesting the bus, false when releasing it.</param>
    public delegate void DmaHoldRequestHandler(bool requesting);

    /// <summary>DMA-acknowledge strobe for a channel (active-low on real hardware).</summary>
    /// <param name="channel">DMA channel (0-3).</param>
    /// <param name="inactive">True = DACK inactive (high), false = DACK active (low).</param>
    public delegate void DmaAcknowledgeHandler(int channel, bool inactive);

    /// <summary>End-of-process / terminal-count strobe for a channel.</summary>
    /// <param name="channel">DMA channel (0-3) that reached terminal count.</param>
    public delegate void DmaEndProcessHandler(int channel);

    /// <summary>
    /// The 16 main I/O registers of the Intel 8237A DMA controller (ports 0x00-0x0F).
    /// </summary>
    /// <remarks>
    /// The four channel address / count registers are 16-bit, accessed low-byte then
    /// high-byte through an internal byte-pointer flip-flop. The DMA page registers
    /// (74LS670 latches at 0x80-0x8F on the PC) are NOT part of this chip — they are
    /// motherboard latches the machine owns and combines with the 16-bit offset for
    /// 20-bit addressing.
    /// <para>
    /// An address or count read returns one byte and moves the byte-pointer flip-flop on, so
    /// it has a side effect. Those registers are numbers, not bit fields, so they carry no
    /// bit decode; the mode, command and status registers do (8237A data sheet, "Register
    /// Description").
    /// </para>
    /// </remarks>
    public enum I8237Register
    {
        /// <summary>Channel 0 current address (DRAM refresh on the PC/XT).</summary>
        [Description("Channel 0 address, 16 bits: low byte then high byte, chosen by the byte pointer flip-flop")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch0Address = 0x00,

        /// <summary>Channel 0 current word count.</summary>
        [Description("Channel 0 word count: transfers less 1, low byte then high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch0Count = 0x01,

        /// <summary>Channel 1 current address.</summary>
        [Description("Channel 1 address, 16 bits: low byte then high byte, chosen by the byte pointer flip-flop")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch1Address = 0x02,

        /// <summary>Channel 1 current word count.</summary>
        [Description("Channel 1 word count: transfers less 1, low byte then high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch1Count = 0x03,

        /// <summary>Channel 2 current address (floppy disk on the PC/XT).</summary>
        [Description("Channel 2 address, 16 bits: low byte then high byte, chosen by the byte pointer flip-flop")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch2Address = 0x04,

        /// <summary>Channel 2 current word count.</summary>
        [Description("Channel 2 word count: transfers less 1, low byte then high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch2Count = 0x05,

        /// <summary>Channel 3 current address (hard disk on the PC/XT).</summary>
        [Description("Channel 3 address, 16 bits: low byte then high byte, chosen by the byte pointer flip-flop")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch3Address = 0x06,

        /// <summary>Channel 3 current word count.</summary>
        [Description("Channel 3 word count: transfers less 1, low byte then high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ch3Count = 0x07,

        /// <summary>Status register (read) / command register (write).</summary>
        [Description("Status when read, which clears the terminal count bits; command register when written")]
        [ChipRegisterBits(typeof(DmaStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        StatusCommand = 0x08,

        /// <summary>Request register (write) — software DMA requests.</summary>
        [Description("Request register: asks for a transfer from the program; write only")]
        [ChipRegisterBits(typeof(DmaRequestBits), Access = RegisterAccess.WriteOnly)]
        Request = 0x09,

        /// <summary>Single mask register (write) — mask/unmask one channel.</summary>
        [Description("Mask one channel; write only")]
        [ChipRegisterBits(typeof(DmaSingleMaskBits), Access = RegisterAccess.WriteOnly)]
        SingleMask = 0x0A,

        /// <summary>Mode register (write) — per-channel transfer mode/type/direction.</summary>
        [Description("Mode register of the channel in bits 1 and 0; write only")]
        [ChipRegisterBits(typeof(DmaModeBits), Access = RegisterAccess.WriteOnly)]
        Mode = 0x0B,

        /// <summary>Clear byte-pointer flip-flop (write).</summary>
        [Description("Clear the byte pointer flip-flop: the next byte is the low one; any value written does it")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClearFlipFlop = 0x0C,

        /// <summary>Master clear / reset (write) — temporary register (read).</summary>
        [Description("Temporary register when read, the last byte of a memory-to-memory transfer; master clear when written")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MasterClearTemp = 0x0D,

        /// <summary>Clear mask register (write) — unmask all channels.</summary>
        [Description("Clear the mask of all four channels; any value written does it")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClearMask = 0x0E,

        /// <summary>All-mask register (read/write) — the four channel mask bits.</summary>
        [Description("Mask of all four channels, 1 = masked; the data sheet allows only the write")]
        [ChipRegisterBits(typeof(DmaChannelBits), Access = RegisterAccess.ReadWrite)]
        AllMask = 0x0F,
    }

    /// <summary>Bit layout of the 8237A command register (port 0x08 write).</summary>
    [Flags]
    public enum DmaCommandBits : byte
    {
        /// <summary>Bit 0 — memory-to-memory transfer enable.</summary>
        [Description("Memory-to-memory transfers on channels 0 and 1")]
        MemoryToMemory = 1 << 0,

        /// <summary>Bit 1 — channel 0 address hold.</summary>
        [Description("Channel 0 address is held, to fill memory with one value")]
        Channel0Hold = 1 << 1,

        /// <summary>Bit 2 — controller disable.</summary>
        [Description("Controller off")]
        ControllerDisable = 1 << 2,

        /// <summary>Bit 3 — compressed timing.</summary>
        [Description("Compressed timing (0 = normal)")]
        CompressedTiming = 1 << 3,

        /// <summary>Bit 4 — rotating priority (vs fixed).</summary>
        [Description("Rotating priority (0 = fixed)")]
        RotatingPriority = 1 << 4,

        /// <summary>Bit 5 — extended write selection.</summary>
        [Description("Extended write (0 = late write)")]
        ExtendedWrite = 1 << 5,

        /// <summary>Bit 6 — DREQ sense active high.</summary>
        [Description("DREQ sense active high")]
        [System.ComponentModel.Browsable(false)] // shown under the name of what a 1 means, DreqActiveLow
        DreqActiveHigh = 1 << 6,

        /// <summary>Bit 7 — DACK sense active high.</summary>
        [Description("DACK outputs are active high (0 = active low)")]
        DackActiveHigh = 1 << 7,

        /// <summary>
        /// DREQ inputs are active low.
        /// </summary>
        [Description("DREQ inputs are active low (0 = active high)")]
        DreqActiveLow = 1 << 6,
    }

    /// <summary>Bit layout of the 8237A mode register (port 0x0B write).</summary>
    [Flags]
    public enum DmaModeBits : byte
    {
        /// <summary>Bits 0-1 — channel select (0-3).</summary>
        [Description("Channel select (bits 0-1)")]
        ChannelSelect = 0x03,

        /// <summary>Bits 2-3 — transfer type: 00 verify, 01 write, 10 read, 11 invalid.</summary>
        [Description("Transfer type (bits 2-3): 0 verify, 1 write, 2 read")]
        TransferType = 0x0C,

        /// <summary>Bit 4 — autoinitialise enable.</summary>
        [Description("Autoinitialise enable")]
        AutoInit = 1 << 4,

        /// <summary>Bit 5 — address decrement (vs increment).</summary>
        [Description("Address decrement (0=increment)")]
        AddressDecrement = 1 << 5,

        /// <summary>Bits 6-7 — transfer mode: 00 demand, 01 single, 10 block, 11 cascade.</summary>
        [Description("Transfer mode (bits 6-7): 0 demand, 1 single, 2 block, 3 cascade")]
        TransferMode = 0xC0,
    }

    /// <summary>Bit layout of the 8237A status register (port 0x08 read).</summary>
    [Flags]
    public enum DmaStatusBits : byte
    {
        /// <summary>Bit 0 — channel 0 reached terminal count.</summary>
        [Description("Channel 0 terminal count")]
        Tc0 = 1 << 0,

        /// <summary>Bit 1 — channel 1 reached terminal count.</summary>
        [Description("Channel 1 terminal count")]
        Tc1 = 1 << 1,

        /// <summary>Bit 2 — channel 2 reached terminal count.</summary>
        [Description("Channel 2 terminal count")]
        Tc2 = 1 << 2,

        /// <summary>Bit 3 — channel 3 reached terminal count.</summary>
        [Description("Channel 3 terminal count")]
        Tc3 = 1 << 3,

        /// <summary>Bit 4 — channel 0 request pending.</summary>
        [Description("Channel 0 request pending")]
        Req0 = 1 << 4,

        /// <summary>Bit 5 — channel 1 request pending.</summary>
        [Description("Channel 1 request pending")]
        Req1 = 1 << 5,

        /// <summary>Bit 6 — channel 2 request pending.</summary>
        [Description("Channel 2 request pending")]
        Req2 = 1 << 6,

        /// <summary>Bit 7 — channel 3 request pending.</summary>
        [Description("Channel 3 request pending")]
        Req3 = 1 << 7,
    }
}
