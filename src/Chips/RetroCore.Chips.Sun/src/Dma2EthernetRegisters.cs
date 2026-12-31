//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR89C100 SBus Master I/O Controller (Sun part 801-3137-10, part two), pages 3-17 to 3-22
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Bits of the Ethernet control and status register.
    /// </summary>
    [Flags]
    public enum Dma2EthernetControlBits : uint
    {
        /// <summary>
        /// The LANCE asks for an interrupt (read only).
        /// </summary>
        [Description("The LANCE asks for an interrupt (read only)")]
        IntPend = 1u << 0,

        /// <summary>
        /// A transfer met a memory error (read only).
        /// </summary>
        [Description("A transfer met a memory error (read only)")]
        ErrPend = 1u << 1,

        /// <summary>
        /// The buffer is being written to memory (read only).
        /// </summary>
        [Description("The buffer is being written to memory (read only)")]
        Draining = 0x0000000Cu,

        /// <summary>
        /// The two causes above give an interrupt.
        /// </summary>
        [Description("The two causes above give an interrupt")]
        IntEn = 1u << 4,

        /// <summary>
        /// Writing 1 empties the buffer; reads 0.
        /// </summary>
        [Description("Writing 1 empties the buffer; reads 0")]
        Invalidate = 1u << 5,

        /// <summary>
        /// A register was reached with the wrong size; write 1 to clear.
        /// </summary>
        [Description("A register was reached with the wrong size; write 1 to clear")]
        SlaveErr = 1u << 6,

        /// <summary>
        /// The Ethernet part and the LANCE are held in reset.
        /// </summary>
        [Description("The Ethernet part and the LANCE are held in reset")]
        Reset = 1u << 7,

        /// <summary>
        /// Writing 1 writes the buffer to memory; clears itself.
        /// </summary>
        [Description("Writing 1 writes the buffer to memory; clears itself")]
        Drain = 1u << 10,

        /// <summary>
        /// Descriptor writes do not empty the buffer to memory.
        /// </summary>
        [Description("Descriptor writes do not empty the buffer to memory")]
        DisableWriteDrain = 1u << 11,

        /// <summary>
        /// Processor reads of the LANCE do not empty the buffer to memory.
        /// </summary>
        [Description("Processor reads of the LANCE do not empty the buffer to memory")]
        DisableReadDrain = 1u << 12,

        /// <summary>
        /// Transfer cycles suit the newer ILACC chip.
        /// </summary>
        [Description("Transfer cycles suit the newer ILACC chip")]
        Ilacc = 1u << 15,

        /// <summary>
        /// Processor writes to the LANCE are not buffered.
        /// </summary>
        [Description("Processor writes to the LANCE are not buffered")]
        DisableWriteBuffer = 1u << 16,

        /// <summary>
        /// Processor writes to the LANCE leave the buffer alone.
        /// </summary>
        [Description("Processor writes to the LANCE leave the buffer alone")]
        DisableWriteInvalidate = 1u << 17,

        /// <summary>
        /// Burst length: 0 = 4 words, 1 = 8 words.
        /// </summary>
        [Description("Burst length: 0 = 4 words, 1 = 8 words")]
        BurstSize = 0x000C0000u,

        /// <summary>
        /// Ethernet loopback test.
        /// </summary>
        [Description("Ethernet loopback test")]
        LoopTest = 1u << 21,

        /// <summary>
        /// Network plug: 1 = twisted pair, 0 = AUI.
        /// </summary>
        [Description("Network plug: 1 = twisted pair, 0 = AUI")]
        TwistedPair = 1u << 22,

        /// <summary>
        /// Number of this chip, 10 (read only).
        /// </summary>
        [Description("Number of this chip, 10 (read only)")]
        DeviceId = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the buffer test register.
    /// </summary>
    [Flags]
    public enum Dma2EthernetTestBits : uint
    {
        /// <summary>
        /// Address the test uses.
        /// </summary>
        [Description("Address the test uses")]
        Address = 0x00FFFFFFu,

        /// <summary>
        /// Line 0 holds data not yet in memory.
        /// </summary>
        [Description("Line 0 holds data not yet in memory")]
        Dirty0 = 1u << 24,

        /// <summary>
        /// Line 1 holds data not yet in memory.
        /// </summary>
        [Description("Line 1 holds data not yet in memory")]
        Dirty1 = 1u << 25,

        /// <summary>
        /// Line 0 is being written to memory.
        /// </summary>
        [Description("Line 0 is being written to memory")]
        Drain0 = 1u << 26,

        /// <summary>
        /// Line 1 is being written to memory.
        /// </summary>
        [Description("Line 1 is being written to memory")]
        Drain1 = 1u << 27,

        /// <summary>
        /// Line that is replaced next.
        /// </summary>
        [Description("Line that is replaced next")]
        Oldest = 1u << 28,

        /// <summary>
        /// The address was found in the buffer.
        /// </summary>
        [Description("The address was found in the buffer")]
        Hit = 1u << 29,

        /// <summary>
        /// Read: a bus request is out. Write: line to read.
        /// </summary>
        [Description("Read: a bus request is out. Write: line to read")]
        RequestOrReadLine = 1u << 30,

        /// <summary>
        /// Writing 1 stores the address as a line's tag.
        /// </summary>
        [Description("Writing 1 stores the address as a line's tag")]
        LoadTag = 1u << 31,
    }
}
