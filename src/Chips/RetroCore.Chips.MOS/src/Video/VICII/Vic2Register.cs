//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// VIC-II register offsets (<c>$D000</c> base on the C64). The 47 hardware
    /// registers occupy <c>$00-$2E</c>; <c>$2F-$30</c> are C128-only extensions;
    /// <c>$31-$3F</c> are unused and read back as <c>$FF</c>.
    /// </summary>
    /// <remarks>
    /// Because the VIC-II only decodes the low 6 address bits, the register block
    /// repeats every 64 bytes through the <c>$D000-$D3FF</c> page. Members carry
    /// both the datasheet mnemonic and, where there is one,
    /// the alternate name, e.g. <c>SCROLY_ctrl_1</c>.
    /// </remarks>
    public enum Vic2Register
    {
        /// <summary>
        /// Sprite 0 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 0: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP0X = 0x00,

        /// <summary>
        /// Sprite 0 Y position.
        /// </summary>
        [Description("Sprite 0: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP0Y = 0x01,

        /// <summary>
        /// Sprite 1 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 1: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP1X = 0x02,

        /// <summary>
        /// Sprite 1 Y position.
        /// </summary>
        [Description("Sprite 1: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP1Y = 0x03,

        /// <summary>
        /// Sprite 2 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 2: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP2X = 0x04,

        /// <summary>
        /// Sprite 2 Y position.
        /// </summary>
        [Description("Sprite 2: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP2Y = 0x05,

        /// <summary>
        /// Sprite 3 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 3: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP3X = 0x06,

        /// <summary>
        /// Sprite 3 Y position.
        /// </summary>
        [Description("Sprite 3: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP3Y = 0x07,

        /// <summary>
        /// Sprite 4 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 4: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP4X = 0x08,

        /// <summary>
        /// Sprite 4 Y position.
        /// </summary>
        [Description("Sprite 4: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP4Y = 0x09,

        /// <summary>
        /// Sprite 5 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 5: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP5X = 0x0A,

        /// <summary>
        /// Sprite 5 Y position.
        /// </summary>
        [Description("Sprite 5: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP5Y = 0x0B,

        /// <summary>
        /// Sprite 6 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 6: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP6X = 0x0C,

        /// <summary>
        /// Sprite 6 Y position.
        /// </summary>
        [Description("Sprite 6: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP6Y = 0x0D,

        /// <summary>
        /// Sprite 7 X position (low 8 bits).
        /// </summary>
        [Description("Sprite 7: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP7X = 0x0E,

        /// <summary>
        /// Sprite 7 Y position.
        /// </summary>
        [Description("Sprite 7: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP7Y = 0x0F,

        /// <summary>
        /// Most-significant X bit for all 8 sprites.
        /// </summary>
        [Description("Ninth bit of the X position of each sprite")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        MSIGX_mx8 = 0x10,

        /// <summary>
        /// Control register 1: RST8/ECM/BMM/DEN/RSEL + YSCROLL.
        /// </summary>
        [Description("Control register 1: vertical scroll, screen height, screen on, bitmap and extended colour mode. Bit 7 is bit 8 of the raster line")]
        [ChipRegisterBits(typeof(Vic2Control1Bits), Access = RegisterAccess.ReadWrite)]
        SCROLY_ctrl_1 = 0x11,

        /// <summary>
        /// Raster counter (read) / raster-compare value low 8 bits (write).
        /// </summary>
        [Description("Read: the raster line being drawn, low 8 bits. Write: the line that asks for an interrupt")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RASTER = 0x12,

        /// <summary>
        /// Light-pen latched X position.
        /// </summary>
        [Description("Light pen X position, in steps of two dots")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LPENX = 0x13,

        /// <summary>
        /// Light-pen latched Y position.
        /// </summary>
        [Description("Light pen Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LPENY = 0x14,

        /// <summary>
        /// Sprite enable bits (one per sprite).
        /// </summary>
        [Description("Sprites switched on")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        SPENA_me = 0x15,

        /// <summary>
        /// Control register 2: RES/MCM/CSEL + XSCROLL.
        /// </summary>
        [Description("Control register 2: horizontal scroll, 38 or 40 columns, multicolour mode")]
        [ChipRegisterBits(typeof(Vic2Control2Bits), Access = RegisterAccess.ReadWrite)]
        SCROLX_ctrl_2 = 0x16,

        /// <summary>
        /// Sprite vertical (Y) expansion bits.
        /// </summary>
        [Description("Sprites drawn at double height")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        XPAND_mye = 0x17,

        /// <summary>
        /// Video-matrix + character base address pointers.
        /// </summary>
        [Description("Where the screen and the character set lie in the 16 KB the chip sees")]
        [ChipRegisterBits(typeof(Vic2MemoryPointerBits), Access = RegisterAccess.ReadWrite)]
        VMCSB_mem_ptrs = 0x18,

        /// <summary>
        /// Interrupt latch (status). Write a 1-bit to acknowledge a flag.
        /// </summary>
        [Description("What has asked for an interrupt. Reading changes nothing; write a 1 to a bit to clear it")]
        [ChipRegisterBits(typeof(Vic2InterruptBits), Access = RegisterAccess.ReadWrite)]
        VICIRQ_int_latch = 0x19,

        /// <summary>
        /// Interrupt enable mask.
        /// </summary>
        [Description("Which sources may interrupt the processor")]
        [ChipRegisterBits(typeof(Vic2InterruptEnableBits), Access = RegisterAccess.ReadWrite)]
        IRQMSK_int_mask = 0x1A,

        /// <summary>
        /// Sprite-to-background display priority bits.
        /// </summary>
        [Description("Sprites drawn behind the foreground of the screen (0 = in front)")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        SPBGPR_mdp = 0x1B,

        /// <summary>
        /// Sprite multicolour-mode enable bits.
        /// </summary>
        [Description("Sprites in multicolour mode")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        SPMC_mmc = 0x1C,

        /// <summary>
        /// Sprite horizontal (X) expansion bits.
        /// </summary>
        [Description("Sprites drawn at double width")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadWrite)]
        XXPAND_mxe = 0x1D,

        /// <summary>
        /// Sprite-to-sprite collision latch (cleared on read).
        /// </summary>
        [Description("Sprites that touched another sprite. Reading clears it")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadHasSideEffects)]
        SPSPCL_mcm = 0x1E,

        /// <summary>
        /// Sprite-to-foreground collision latch (cleared on read).
        /// </summary>
        [Description("Sprites that touched the foreground of the screen. Reading clears it")]
        [ChipRegisterBits(typeof(Vic2SpriteBits), Access = RegisterAccess.ReadHasSideEffects)]
        SPFGCL_mcd = 0x1F,

        /// <summary>
        /// Border colour (4-bit palette index).
        /// </summary>
        [Description("Border colour")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        EXTCOL_ec = 0x20,

        /// <summary>
        /// Background colour 0.
        /// </summary>
        [Description("Background colour 0")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL0 = 0x21,

        /// <summary>
        /// Background colour 1.
        /// </summary>
        [Description("Background colour 1")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL1 = 0x22,

        /// <summary>
        /// Background colour 2.
        /// </summary>
        [Description("Background colour 2")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL2 = 0x23,

        /// <summary>
        /// Background colour 3.
        /// </summary>
        [Description("Background colour 3")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL3 = 0x24,

        /// <summary>
        /// Sprite multicolour 0 (shared).
        /// </summary>
        [Description("Sprite multicolour 0, shared by all sprites")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SPMC0 = 0x25,

        /// <summary>
        /// Sprite multicolour 1 (shared).
        /// </summary>
        [Description("Sprite multicolour 1, shared by all sprites")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SPMC1 = 0x26,

        /// <summary>
        /// Sprite 0 main colour.
        /// </summary>
        [Description("Colour of sprite 0")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP0COL = 0x27,

        /// <summary>
        /// Sprite 1 main colour.
        /// </summary>
        [Description("Colour of sprite 1")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP1COL = 0x28,

        /// <summary>
        /// Sprite 2 main colour.
        /// </summary>
        [Description("Colour of sprite 2")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP2COL = 0x29,

        /// <summary>
        /// Sprite 3 main colour.
        /// </summary>
        [Description("Colour of sprite 3")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP3COL = 0x2A,

        /// <summary>
        /// Sprite 4 main colour.
        /// </summary>
        [Description("Colour of sprite 4")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP4COL = 0x2B,

        /// <summary>
        /// Sprite 5 main colour.
        /// </summary>
        [Description("Colour of sprite 5")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP5COL = 0x2C,

        /// <summary>
        /// Sprite 6 main colour.
        /// </summary>
        [Description("Colour of sprite 6")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP6COL = 0x2D,

        /// <summary>
        /// Sprite 7 main colour.
        /// </summary>
        [Description("Colour of sprite 7")]
        [ChipRegisterBits(typeof(Vic2ColorBits), Access = RegisterAccess.ReadWrite)]
        SP7COL = 0x2E,

        /// <summary>
        /// Extended keyboard scan-line control (C128 only).
        /// </summary>
        [Description("Extra keyboard lines K0 to K2 of the C128; on a C64 nothing is here and it reads $FF")]
        XSCAN = 0x2F,

        /// <summary>
        /// Processor clock-rate / 2 MHz fast-mode control (C128 only).
        /// </summary>
        [Description("Processor speed of the C128; on a C64 nothing is here and it reads $FF")]
        CLKRATE = 0x30,

        /// <summary>
        /// Unused register $31 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused31 = 0x31,

        /// <summary>
        /// Unused register $32 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused32 = 0x32,

        /// <summary>
        /// Unused register $33 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused33 = 0x33,

        /// <summary>
        /// Unused register $34 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused34 = 0x34,

        /// <summary>
        /// Unused register $35 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused35 = 0x35,

        /// <summary>
        /// Unused register $36 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused36 = 0x36,

        /// <summary>
        /// Unused register $37 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused37 = 0x37,

        /// <summary>
        /// Unused register $38 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused38 = 0x38,

        /// <summary>
        /// Unused register $39 (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused39 = 0x39,

        /// <summary>
        /// Unused register $3A (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3A = 0x3A,

        /// <summary>
        /// Unused register $3B (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3B = 0x3B,

        /// <summary>
        /// Unused register $3C (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3C = 0x3C,

        /// <summary>
        /// Unused register $3D (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3D = 0x3D,

        /// <summary>
        /// Unused register $3E (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3E = 0x3E,

        /// <summary>
        /// Unused register $3F (reads as $FF).
        /// </summary>
        [Description("Nothing here; reads $FF")]
        Unused3F = 0x3F,
    }
}
