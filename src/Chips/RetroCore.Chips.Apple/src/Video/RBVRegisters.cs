//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Guide to the Macintosh Family Hardware, 2nd edition, chapter 4, tables 4-9 (data register A: the slot interrupts), 4-15 (data register B) and 4-27 (interrupt flags), and chapter 12 (built-in video of the IIci)
//   Brooktree Bt478 data sheet, tables 1 and 2: control inputs and the address register
//   sys/arch/mac68k/include/viareg.h of NetBSD: addresses of the RBV registers (rBufB 0x00, rBufA 0x02, rIFR 0x03, rMonitor 0x10, rSlotInt 0x12, rIER 0x13) and the bits of the monitor register
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.Video
{
    /// <summary>
    /// Data register B (0x00), as the Macintosh IIci uses it.
    /// </summary>
    [Flags]
    public enum RbvPortBBits : byte
    {
        /// <summary>
        /// Cache card off, bit 0.
        /// </summary>
        [Description("Cache card off, bit 0")]
        CacheCardDisable = 1 << 0,

        /// <summary>
        /// NuBus lock, bit 1.
        /// </summary>
        [Description("NuBus lock, bit 1: 0 keeps NuBus transactions out")]
        BusLock = 1 << 1,

        /// <summary>
        /// Power, bit 2.
        /// </summary>
        [Description("Power, bit 2: 0 shuts the power off")]
        PowerOff = 1 << 2,

        /// <summary>
        /// Cache card flush, bit 3.
        /// </summary>
        [Description("Cache card flush, bit 3: 0 flushes the cache card")]
        CacheFlush = 1 << 3,

        /// <summary>
        /// Transfer mode bit 1 from NuBus, bit 4.
        /// </summary>
        [Description("Transfer mode bit 1 from NuBus, bit 4")]
        TransferMode1 = 1 << 4,

        /// <summary>
        /// Transfer mode bit 0 from NuBus, bit 5.
        /// </summary>
        [Description("Transfer mode bit 0 from NuBus, bit 5")]
        TransferMode0 = 1 << 5,

        /// <summary>
        /// Sound jack, bit 6.
        /// </summary>
        [Description("Sound jack, bit 6: 0 when a plug is in it")]
        SoundJack = 1 << 6,

        /// <summary>
        /// Parity test, bit 7.
        /// </summary>
        [Description("Parity test, bit 7: 0 is parity test mode")]
        ParityTest = 1 << 7,
    }

    /// <summary>
    /// Slot interrupt status (0x02, where 0 is active) and slot interrupt enable (0x12).
    /// </summary>
    [Flags]
    public enum RbvSlotInterruptBits : byte
    {
        /// <summary>
        /// NuBus slot 9, bit 0.
        /// </summary>
        [Description("NuBus slot 9, bit 0")]
        Slot9 = 1 << 0,

        /// <summary>
        /// NuBus slot A, bit 1.
        /// </summary>
        [Description("NuBus slot A, bit 1")]
        SlotA = 1 << 1,

        /// <summary>
        /// NuBus slot B, bit 2.
        /// </summary>
        [Description("NuBus slot B, bit 2")]
        SlotB = 1 << 2,

        /// <summary>
        /// NuBus slot C, bit 3.
        /// </summary>
        [Description("NuBus slot C, bit 3")]
        SlotC = 1 << 3,

        /// <summary>
        /// NuBus slot D, bit 4.
        /// </summary>
        [Description("NuBus slot D, bit 4")]
        SlotD = 1 << 4,

        /// <summary>
        /// NuBus slot E, bit 5.
        /// </summary>
        [Description("NuBus slot E, bit 5")]
        SlotE = 1 << 5,

        /// <summary>
        /// Vertical blanking of the built-in video, bit 6.
        /// </summary>
        [Description("Vertical blanking of the built-in video, bit 6")]
        Video = 1 << 6,
    }

    /// <summary>
    /// Interrupt flags and interrupt enable.
    /// </summary>
    [Flags]
    public enum RbvInterruptFlagBits : byte
    {
        /// <summary>
        /// SCSI data request, bit 0.
        /// </summary>
        [Description("SCSI data request, bit 0")]
        ScsiDataRequest = 1 << 0,

        /// <summary>
        /// Any slot interrupt, bit 1.
        /// </summary>
        [Description("Any slot interrupt, bit 1")]
        AnySlot = 1 << 1,

        /// <summary>
        /// Expansion interrupt, bit 2.
        /// </summary>
        [Description("Expansion interrupt, bit 2: only the Macintosh IIci has it")]
        Expansion = 1 << 2,

        /// <summary>
        /// SCSI interrupt, bit 3.
        /// </summary>
        [Description("SCSI interrupt, bit 3")]
        Scsi = 1 << 3,

        /// <summary>
        /// Sound chip interrupt, bit 4.
        /// </summary>
        [Description("Sound chip interrupt, bit 4")]
        Sound = 1 << 4,

        /// <summary>
        /// Any enabled interrupt is waiting, bit 7.
        /// </summary>
        [Description("Any enabled interrupt is waiting, bit 7; in a write, set or clear")]
        AnyEnabled = 1 << 7,
    }

    /// <summary>
    /// Video register (0x10).
    /// </summary>
    [Flags]
    public enum RbvVideoConfigBits : byte
    {
        /// <summary>
        /// Pixel depth, bits 0-2.
        /// </summary>
        [Description("Pixel depth, bits 0-2: 0 is 1 bit, 1 is 2 bits, 2 is 4 bits, 3 is 8 bits")]
        Depth = 7 << 0,

        /// <summary>
        /// Monitor type, bits 3-5.
        /// </summary>
        [Description("Monitor type, bits 3-5: the three sense lines of the monitor")]
        MonitorType = 7 << 3,

        /// <summary>
        /// Built-in video off, bit 6.
        /// </summary>
        [Description("Built-in video off, bit 6")]
        VideoOff = 1 << 6,
    }
}
