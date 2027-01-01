//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Chips.Commodore.Bus
{
    /// <summary>
    /// DMA switches and blitter flags: DMACONR, and DMACON without the flags.
    /// </summary>
    [Flags]
    public enum AmigaDmaBits : ushort
    {
        /// <summary>
        /// DMA for sound channel 0 is on.
        /// </summary>
        [Description("DMA for sound channel 0 is on")]
        AUD0EN = 1 << 0,

        /// <summary>
        /// DMA for sound channel 1 is on.
        /// </summary>
        [Description("DMA for sound channel 1 is on")]
        AUD1EN = 1 << 1,

        /// <summary>
        /// DMA for sound channel 2 is on.
        /// </summary>
        [Description("DMA for sound channel 2 is on")]
        AUD2EN = 1 << 2,

        /// <summary>
        /// DMA for sound channel 3 is on.
        /// </summary>
        [Description("DMA for sound channel 3 is on")]
        AUD3EN = 1 << 3,

        /// <summary>
        /// Disk DMA is on.
        /// </summary>
        [Description("Disk DMA is on")]
        DSKEN = 1 << 4,

        /// <summary>
        /// Sprite DMA is on.
        /// </summary>
        [Description("Sprite DMA is on")]
        SPREN = 1 << 5,

        /// <summary>
        /// Blitter DMA is on.
        /// </summary>
        [Description("Blitter DMA is on")]
        BLTEN = 1 << 6,

        /// <summary>
        /// Copper DMA is on.
        /// </summary>
        [Description("Copper DMA is on")]
        COPEN = 1 << 7,

        /// <summary>
        /// Bitplane DMA is on.
        /// </summary>
        [Description("Bitplane DMA is on")]
        BPLEN = 1 << 8,

        /// <summary>
        /// Main switch: the DMA of bits 8 to 0 runs only while this bit is 1.
        /// </summary>
        [Description("Main switch: the DMA of bits 8 to 0 runs only while this bit is 1")]
        DMAEN = 1 << 9,

        /// <summary>
        /// The blitter does not let the processor in.
        /// </summary>
        [Description("The blitter does not let the processor in")]
        BLTPRI = 1 << 10,

        /// <summary>
        /// Blitter: every word written so far was zero.
        /// </summary>
        [Description("Blitter: every word written so far was zero")]
        BZERO = 1 << 13,

        /// <summary>
        /// Blitter busy.
        /// </summary>
        [Description("Blitter busy")]
        BBUSY = 1 << 14,
    }

    /// <summary>
    /// BPLCON0 of the original chip set.
    /// </summary>
    [Flags]
    public enum AmigaPlaneControl0Bits : ushort
    {
        /// <summary>
        /// Sync comes from outside; the beam waits for it at the end of the line.
        /// </summary>
        [Description("Sync comes from outside; the beam waits for it at the end of the line")]
        ERSY = 1 << 1,

        /// <summary>
        /// Interlace.
        /// </summary>
        [Description("Interlace")]
        LACE = 1 << 2,

        /// <summary>
        /// Light pen on.
        /// </summary>
        [Description("Light pen on")]
        LPEN = 1 << 3,

        /// <summary>
        /// Genlock sound switch.
        /// </summary>
        [Description("Genlock sound switch")]
        GAUD = 1 << 8,

        /// <summary>
        /// Colour on the composite output.
        /// </summary>
        [Description("Colour on the composite output")]
        COLOR = 1 << 9,

        /// <summary>
        /// Two playfields.
        /// </summary>
        [Description("Two playfields")]
        DBLPF = 1 << 10,

        /// <summary>
        /// Hold and modify.
        /// </summary>
        [Description("Hold and modify")]
        HOMOD = 1 << 11,

        /// <summary>
        /// Number of bitplanes.
        /// </summary>
        [Description("Number of bitplanes")]
        BPU = 0x7000,

        /// <summary>
        /// High resolution.
        /// </summary>
        [Description("High resolution")]
        HIRES = 1 << 15,
    }

    /// <summary>
    /// BPLCON0 of the advanced chip set.
    /// </summary>
    [Flags]
    public enum AmigaPlaneControl0AgaBits : ushort
    {
        /// <summary>
        /// The extra bits of BPLCON3 work.
        /// </summary>
        [Description("The extra bits of BPLCON3 work")]
        ENBPLCN3 = 1 << 0,

        /// <summary>
        /// Sync comes from outside; the beam waits for it at the end of the line.
        /// </summary>
        [Description("Sync comes from outside; the beam waits for it at the end of the line")]
        ERSY = 1 << 1,

        /// <summary>
        /// Interlace.
        /// </summary>
        [Description("Interlace")]
        LACE = 1 << 2,

        /// <summary>
        /// Light pen on.
        /// </summary>
        [Description("Light pen on")]
        LPEN = 1 << 3,

        /// <summary>
        /// Eight bitplanes.
        /// </summary>
        [Description("Eight bitplanes")]
        BPU3 = 1 << 4,

        /// <summary>
        /// Super high resolution.
        /// </summary>
        [Description("Super high resolution")]
        SHRES = 1 << 6,

        /// <summary>
        /// Genlock sound switch.
        /// </summary>
        [Description("Genlock sound switch")]
        GAUD = 1 << 8,

        /// <summary>
        /// Colour on the composite output.
        /// </summary>
        [Description("Colour on the composite output")]
        COLOR = 1 << 9,

        /// <summary>
        /// Two playfields.
        /// </summary>
        [Description("Two playfields")]
        DBLPF = 1 << 10,

        /// <summary>
        /// Hold and modify.
        /// </summary>
        [Description("Hold and modify")]
        HOMOD = 1 << 11,

        /// <summary>
        /// Number of bitplanes.
        /// </summary>
        [Description("Number of bitplanes")]
        BPU = 0x7000,

        /// <summary>
        /// High resolution.
        /// </summary>
        [Description("High resolution")]
        HIRES = 1 << 15,
    }

    /// <summary>
    /// DIWSTRT and DIWSTOP: a corner of the display window.
    /// </summary>
    [Flags]
    public enum AmigaWindowBits : ushort
    {
        /// <summary>
        /// Column, bits 7 to 0.
        /// </summary>
        [Description("Column, bits 7 to 0")]
        Horizontal = 0x00FF,

        /// <summary>
        /// Line, bits 7 to 0.
        /// </summary>
        [Description("Line, bits 7 to 0")]
        Vertical = 0xFF00,
    }

    /// <summary>
    /// DIWHIGH: the high bits of the display window.
    /// </summary>
    [Flags]
    public enum AmigaWindowHighBits : ushort
    {
        /// <summary>
        /// First line, bits 10 to 8.
        /// </summary>
        [Description("First line, bits 10 to 8")]
        StartVertical = 0x0007,

        /// <summary>
        /// First column, half a low resolution dot.
        /// </summary>
        [Description("First column, half a low resolution dot")]
        StartFine = 1 << 4,

        /// <summary>
        /// First column, bit 8.
        /// </summary>
        [Description("First column, bit 8")]
        StartHorizontal = 1 << 5,

        /// <summary>
        /// Last line, bits 10 to 8.
        /// </summary>
        [Description("Last line, bits 10 to 8")]
        StopVertical = 0x0700,

        /// <summary>
        /// Last column, half a low resolution dot.
        /// </summary>
        [Description("Last column, half a low resolution dot")]
        StopFine = 1 << 12,

        /// <summary>
        /// Last column, bit 8.
        /// </summary>
        [Description("Last column, bit 8")]
        StopHorizontal = 1 << 13,
    }

    /// <summary>
    /// SPRxPOS: where a sprite begins.
    /// </summary>
    [Flags]
    public enum AmigaSpritePositionBits : ushort
    {
        /// <summary>
        /// Column, bits 8 to 1.
        /// </summary>
        [Description("Column, bits 8 to 1")]
        Horizontal = 0x00FF,

        /// <summary>
        /// First line, bits 7 to 0.
        /// </summary>
        [Description("First line, bits 7 to 0")]
        FirstLine = 0xFF00,
    }

    /// <summary>
    /// SPRxCTL: where a sprite ends, and the low bits of the position.
    /// </summary>
    [Flags]
    public enum AmigaSpriteControlBits : ushort
    {
        /// <summary>
        /// Column, bit 0.
        /// </summary>
        [Description("Column, bit 0")]
        Horizontal0 = 1 << 0,

        /// <summary>
        /// Last line, bit 8.
        /// </summary>
        [Description("Last line, bit 8")]
        LastLine8 = 1 << 1,

        /// <summary>
        /// First line, bit 8.
        /// </summary>
        [Description("First line, bit 8")]
        FirstLine8 = 1 << 2,

        /// <summary>
        /// Makes one sprite of 15 colours with the sprite before it.
        /// </summary>
        [Description("Makes one sprite of 15 colours with the sprite before it")]
        Attached = 1 << 7,

        /// <summary>
        /// Last line, bits 7 to 0.
        /// </summary>
        [Description("Last line, bits 7 to 0")]
        LastLine = 0xFF00,
    }

    /// <summary>
    /// FMODE: how wide the fetches are.
    /// </summary>
    [Flags]
    public enum AmigaFetchModeBits : ushort
    {
        /// <summary>
        /// Bitplane fetch: 0 = 16 bits, 1 and 2 = 32, 3 = 64.
        /// </summary>
        [Description("Bitplane fetch: 0 = 16 bits, 1 and 2 = 32, 3 = 64")]
        Planes = 0x0003,

        /// <summary>
        /// Sprite fetch and width: 0 = 16 bits, 1 and 2 = 32, 3 = 64.
        /// </summary>
        [Description("Sprite fetch and width: 0 = 16 bits, 1 and 2 = 32, 3 = 64")]
        Sprites = 0x000C,

        /// <summary>
        /// Bitplanes: each line of the picture is shown on two lines.
        /// </summary>
        [Description("Bitplanes: each line of the picture is shown on two lines")]
        BSCAN2 = 1 << 14,

        /// <summary>
        /// Sprites: each line is shown on two lines.
        /// </summary>
        [Description("Sprites: each line is shown on two lines")]
        SSCAN2 = 1 << 15,
    }
}
