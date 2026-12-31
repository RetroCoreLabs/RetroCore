//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Coco.Chips
{
    /// <summary>
    /// What the GIME holds but does not give back on a read.
    /// </summary>
    public enum GimeWrittenRegister
    {
        /// <summary>
        /// Sources that may raise IRQ. Write only; shows the value last written.
        /// </summary>
        [Description("Sources that may raise IRQ. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(GimeInterruptSource))]
        IrqEnable = 0x00,

        /// <summary>
        /// Sources that may raise FIRQ. Write only; shows the value last written.
        /// </summary>
        [Description("Sources that may raise FIRQ. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(GimeInterruptSource))]
        FirqEnable = 0x01,
    }

    /// <summary>
    /// $FF90.
    /// </summary>
    [Flags]
    public enum GimeInit0Fields : byte
    {
        /// <summary>
        /// 0 and 1 = 16 KB inside and 16 KB cartridge, 2 = 32 KB inside, 3 = 32 KB cartridge.
        /// </summary>
        [Description("0 and 1 = 16 KB inside and 16 KB cartridge, 2 = 32 KB inside, 3 = 32 KB cartridge")]
        RomMap = 0x03,

        /// <summary>
        /// The standard cartridge select works.
        /// </summary>
        [Description("The standard cartridge select works")]
        ExternalScs = 1 << 2,

        /// <summary>
        /// RAM at $FE00 is the same in every block set.
        /// </summary>
        [Description("RAM at $FE00 is the same in every block set")]
        ConstantRam = 1 << 3,

        /// <summary>
        /// FIRQ from the GIME.
        /// </summary>
        [Description("FIRQ from the GIME")]
        FirqEnable = 1 << 4,

        /// <summary>
        /// IRQ from the GIME.
        /// </summary>
        [Description("IRQ from the GIME")]
        IrqEnable = 1 << 5,

        /// <summary>
        /// The memory blocks are used.
        /// </summary>
        [Description("The memory blocks are used")]
        MmuEnable = 1 << 6,

        /// <summary>
        /// Video as on the CoCo 1 and 2.
        /// </summary>
        [Description("Video as on the CoCo 1 and 2")]
        CocoCompat = 1 << 7,
    }

    /// <summary>
    /// $FF91.
    /// </summary>
    [Flags]
    public enum GimeInit1Fields : byte
    {
        /// <summary>
        /// Memory block set: 1 = task 1, 0 = task 0.
        /// </summary>
        [Description("Memory block set: 1 = task 1, 0 = task 0")]
        TaskRegister = 1 << 0,

        /// <summary>
        /// Timer clock: 1 = 279 ns, 0 = 63.7 microseconds.
        /// </summary>
        [Description("Timer clock: 1 = 279 ns, 0 = 63.7 microseconds")]
        TimerInput = 1 << 5,

        /// <summary>
        /// Memory chips: 1 = 256K, 0 = 64K.
        /// </summary>
        [Description("Memory chips: 1 = 256K, 0 = 64K")]
        MemoryType = 1 << 6,
    }

    /// <summary>
    /// $FF94.
    /// </summary>
    [Flags]
    public enum GimeTimerHighBits : byte
    {
        /// <summary>
        /// Timer, bits 11 to 8.
        /// </summary>
        [Description("Timer, bits 11 to 8")]
        Timer = 0x0F,
    }

    /// <summary>
    /// $FF98.
    /// </summary>
    [Flags]
    public enum GimeVideoModeBits : byte
    {
        /// <summary>
        /// Lines in a row: 0 and 1 = 1, 2 = 2, 3 = 8, 4 = 9, 5 = 10, 6 = 11, 7 = no end.
        /// </summary>
        [Description("Lines in a row: 0 and 1 = 1, 2 = 2, 3 = 8, 4 = 9, 5 = 10, 6 = 11, 7 = no end")]
        LinesPerRow = 0x07,

        /// <summary>
        /// 50 pictures a second (0 = 60).
        /// </summary>
        [Description("50 pictures a second (0 = 60)")]
        Hz50 = 1 << 3,

        /// <summary>
        /// No colour on the composite output.
        /// </summary>
        [Description("No colour on the composite output")]
        Monochrome = 1 << 4,

        /// <summary>
        /// Colour burst turned round.
        /// </summary>
        [Description("Colour burst turned round")]
        BurstInvert = 1 << 5,

        /// <summary>
        /// Graphics (0 = text).
        /// </summary>
        [Description("Graphics (0 = text)")]
        Graphics = 1 << 7,
    }

    /// <summary>
    /// $FF99.
    /// </summary>
    [Flags]
    public enum GimeResolutionBits : byte
    {
        /// <summary>
        /// Graphics: 0 = 2 colours, 1 = 4, 2 = 16. Text: bit 0 = attributes are used.
        /// </summary>
        [Description("Graphics: 0 = 2 colours, 1 = 4, 2 = 16. Text: bit 0 = attributes are used")]
        Colors = 0x03,

        /// <summary>
        /// Graphics: bytes in a line, 0 to 7 = 16, 20, 32, 40, 64, 80, 128, 160.
        /// </summary>
        [Description("Graphics: bytes in a line, 0 to 7 = 16, 20, 32, 40, 64, 80, 128, 160")]
        Horizontal = 0x1C,

        /// <summary>
        /// 0 = 192 lines, 1 = 200, 3 = 225.
        /// </summary>
        [Description("0 = 192 lines, 1 = 200, 3 = 225")]
        Lines = 0x60,
    }

    /// <summary>
    /// A colour on an RGB screen.
    /// </summary>
    [Flags]
    public enum GimeColorBits : byte
    {
        /// <summary>
        /// Blue, low bit.
        /// </summary>
        [Description("Blue, low bit")]
        BlueLow = 1 << 0,

        /// <summary>
        /// Green, low bit.
        /// </summary>
        [Description("Green, low bit")]
        GreenLow = 1 << 1,

        /// <summary>
        /// Red, low bit.
        /// </summary>
        [Description("Red, low bit")]
        RedLow = 1 << 2,

        /// <summary>
        /// Blue, high bit.
        /// </summary>
        [Description("Blue, high bit")]
        BlueHigh = 1 << 3,

        /// <summary>
        /// Green, high bit.
        /// </summary>
        [Description("Green, high bit")]
        GreenHigh = 1 << 4,

        /// <summary>
        /// Red, high bit.
        /// </summary>
        [Description("Red, high bit")]
        RedHigh = 1 << 5,
    }

    /// <summary>
    /// $FF9C.
    /// </summary>
    [Flags]
    public enum GimeVerticalScrollBits : byte
    {
        /// <summary>
        /// Vertical scroll, in lines.
        /// </summary>
        [Description("Vertical scroll, in lines")]
        Scroll = 0x0F,
    }

    /// <summary>
    /// $FF9F.
    /// </summary>
    [Flags]
    public enum GimeHorizontalBits : byte
    {
        /// <summary>
        /// Horizontal scroll, in steps of two bytes.
        /// </summary>
        [Description("Horizontal scroll, in steps of two bytes")]
        Offset = 0x7F,

        /// <summary>
        /// Each line is 256 bytes in memory.
        /// </summary>
        [Description("Each line is 256 bytes in memory")]
        Wide = 1 << 7,
    }

    /// <summary>
    /// A memory block register.
    /// </summary>
    [Flags]
    public enum GimeBlockBits : byte
    {
        /// <summary>
        /// Number of the 8 KB block. Bits 7 and 6 count only with 2 MB of memory.
        /// </summary>
        [Description("Number of the 8 KB block; bits 7 and 6 only with 2 MB of memory")]
        Block = 0xFF,
    }
}
