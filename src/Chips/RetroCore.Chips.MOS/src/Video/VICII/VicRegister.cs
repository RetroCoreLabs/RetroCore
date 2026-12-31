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
    /// both the datasheet mnemonic and (where the floooh/chips lineage used one)
    /// the alternate name, e.g. <c>SCROLY_ctrl_1</c>.
    /// </remarks>
    public enum VReg
    {
        /// <summary>Sprite 0 X position (low 8 bits).</summary>
        [Description("Sprite 0: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP0X = 0x00,

        /// <summary>Sprite 0 Y position.</summary>
        [Description("Sprite 0: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP0Y = 0x01,

        /// <summary>Sprite 1 X position (low 8 bits).</summary>
        [Description("Sprite 1: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP1X = 0x02,

        /// <summary>Sprite 1 Y position.</summary>
        [Description("Sprite 1: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP1Y = 0x03,

        /// <summary>Sprite 2 X position (low 8 bits).</summary>
        [Description("Sprite 2: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP2X = 0x04,

        /// <summary>Sprite 2 Y position.</summary>
        [Description("Sprite 2: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP2Y = 0x05,

        /// <summary>Sprite 3 X position (low 8 bits).</summary>
        [Description("Sprite 3: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP3X = 0x06,

        /// <summary>Sprite 3 Y position.</summary>
        [Description("Sprite 3: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP3Y = 0x07,

        /// <summary>Sprite 4 X position (low 8 bits).</summary>
        [Description("Sprite 4: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP4X = 0x08,

        /// <summary>Sprite 4 Y position.</summary>
        [Description("Sprite 4: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP4Y = 0x09,

        /// <summary>Sprite 5 X position (low 8 bits).</summary>
        [Description("Sprite 5: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP5X = 0x0A,

        /// <summary>Sprite 5 Y position.</summary>
        [Description("Sprite 5: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP5Y = 0x0B,

        /// <summary>Sprite 6 X position (low 8 bits).</summary>
        [Description("Sprite 6: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP6X = 0x0C,

        /// <summary>Sprite 6 Y position.</summary>
        [Description("Sprite 6: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP6Y = 0x0D,

        /// <summary>Sprite 7 X position (low 8 bits).</summary>
        [Description("Sprite 7: X position, low 8 bits (the ninth bit is in $D010)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP7X = 0x0E,

        /// <summary>Sprite 7 Y position.</summary>
        [Description("Sprite 7: Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SP7Y = 0x0F,

        /// <summary>Most-significant X bit for all 8 sprites.</summary>
        [Description("Ninth bit of the X position of each sprite")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        MSIGX_mx8 = 0x10,

        /// <summary>Control register 1: RST8/ECM/BMM/DEN/RSEL + YSCROLL.</summary>
        [Description("Control register 1: vertical scroll, screen height, screen on, bitmap and extended colour mode. Bit 7 is bit 8 of the raster line")]
        [ChipRegisterBits(typeof(Ctrl1Bits), Access = RegisterAccess.ReadWrite)]
        SCROLY_ctrl_1 = 0x11,

        /// <summary>Raster counter (read) / raster-compare value low 8 bits (write).</summary>
        [Description("Read: the raster line being drawn, low 8 bits. Write: the line that asks for an interrupt")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RASTER = 0x12,

        /// <summary>Light-pen latched X position.</summary>
        [Description("Light pen X position, in steps of two dots")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LPENX = 0x13,

        /// <summary>Light-pen latched Y position.</summary>
        [Description("Light pen Y position")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LPENY = 0x14,

        /// <summary>Sprite enable bits (one per sprite).</summary>
        [Description("Sprites switched on")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        SPENA_me = 0x15,

        /// <summary>Control register 2: RES/MCM/CSEL + XSCROLL.</summary>
        [Description("Control register 2: horizontal scroll, 38 or 40 columns, multicolour mode")]
        [ChipRegisterBits(typeof(Ctrl2Bits), Access = RegisterAccess.ReadWrite)]
        SCROLX_ctrl_2 = 0x16,

        /// <summary>Sprite vertical (Y) expansion bits.</summary>
        [Description("Sprites drawn at double height")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        XPAND_mye = 0x17,

        /// <summary>Video-matrix + character base address pointers.</summary>
        [Description("Where the screen and the character set lie in the 16 KB the chip sees")]
        [ChipRegisterBits(typeof(VicMemoryPointerBits), Access = RegisterAccess.ReadWrite)]
        VMCSB_mem_ptrs = 0x18,

        /// <summary>Interrupt latch (status). Write a 1-bit to acknowledge a flag.</summary>
        [Description("What has asked for an interrupt. Reading changes nothing; write a 1 to a bit to clear it")]
        [ChipRegisterBits(typeof(InterruptBits), Access = RegisterAccess.ReadWrite)]
        VICIRQ_int_latch = 0x19,

        /// <summary>Interrupt enable mask.</summary>
        [Description("Which sources may interrupt the processor")]
        [ChipRegisterBits(typeof(InterruptEnableBits), Access = RegisterAccess.ReadWrite)]
        IRQMSK_int_mask = 0x1A,

        /// <summary>Sprite-to-background display priority bits.</summary>
        [Description("Sprites drawn behind the foreground of the screen (0 = in front)")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        SPBGPR_mdp = 0x1B,

        /// <summary>Sprite multicolour-mode enable bits.</summary>
        [Description("Sprites in multicolour mode")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        SPMC_mmc = 0x1C,

        /// <summary>Sprite horizontal (X) expansion bits.</summary>
        [Description("Sprites drawn at double width")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadWrite)]
        XXPAND_mxe = 0x1D,

        /// <summary>Sprite-to-sprite collision latch (cleared on read).</summary>
        [Description("Sprites that touched another sprite. Reading clears it")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadHasSideEffects)]
        SPSPCL_mcm = 0x1E,

        /// <summary>Sprite-to-foreground collision latch (cleared on read).</summary>
        [Description("Sprites that touched the foreground of the screen. Reading clears it")]
        [ChipRegisterBits(typeof(SpriteNumberBits), Access = RegisterAccess.ReadHasSideEffects)]
        SPFGCL_mcd = 0x1F,

        /// <summary>Border colour (4-bit palette index).</summary>
        [Description("Border colour")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        EXTCOL_ec = 0x20,

        /// <summary>Background colour 0.</summary>
        [Description("Background colour 0")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL0 = 0x21,

        /// <summary>Background colour 1.</summary>
        [Description("Background colour 1")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL1 = 0x22,

        /// <summary>Background colour 2.</summary>
        [Description("Background colour 2")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL2 = 0x23,

        /// <summary>Background colour 3.</summary>
        [Description("Background colour 3")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        BGCOL3 = 0x24,

        /// <summary>Sprite multicolour 0 (shared).</summary>
        [Description("Sprite multicolour 0, shared by all sprites")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SPMCO = 0x25,

        /// <summary>Sprite multicolour 1 (shared).</summary>
        [Description("Sprite multicolour 1, shared by all sprites")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SPMC1 = 0x26,

        /// <summary>Sprite 0 main colour.</summary>
        [Description("Colour of sprite 0")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP0COL = 0x27,

        /// <summary>Sprite 1 main colour.</summary>
        [Description("Colour of sprite 1")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP1COL = 0x28,

        /// <summary>Sprite 2 main colour.</summary>
        [Description("Colour of sprite 2")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP2COL = 0x29,

        /// <summary>Sprite 3 main colour.</summary>
        [Description("Colour of sprite 3")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP3COL = 0x2A,

        /// <summary>Sprite 4 main colour.</summary>
        [Description("Colour of sprite 4")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP4COL = 0x2B,

        /// <summary>Sprite 5 main colour.</summary>
        [Description("Colour of sprite 5")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP5COL = 0x2C,

        /// <summary>Sprite 6 main colour.</summary>
        [Description("Colour of sprite 6")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP6COL = 0x2D,

        /// <summary>Sprite 7 main colour.</summary>
        [Description("Colour of sprite 7")]
        [ChipRegisterBits(typeof(VicColorBits), Access = RegisterAccess.ReadWrite)]
        SP7COL = 0x2E,

        /// <summary>Extended keyboard scan-line control (C128 only).</summary>
        [Description("Extra keyboard lines K0 to K2 of the C128; on a C64 nothing is here and it reads $FF")]
        XSCAN = 0x2F,

        /// <summary>Processor clock-rate / 2 MHz fast-mode control (C128 only).</summary>
        [Description("Processor speed of the C128; on a C64 nothing is here and it reads $FF")]
        CLKRATE = 0x30,

        /// <summary>Unused register $31 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused31 = 0x31,

        /// <summary>Unused register $32 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused32 = 0x32,

        /// <summary>Unused register $33 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused33 = 0x33,

        /// <summary>Unused register $34 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused34 = 0x34,

        /// <summary>Unused register $35 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused35 = 0x35,

        /// <summary>Unused register $36 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused36 = 0x36,

        /// <summary>Unused register $37 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused37 = 0x37,

        /// <summary>Unused register $38 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused38 = 0x38,

        /// <summary>Unused register $39 (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused39 = 0x39,

        /// <summary>Unused register $3A (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3A = 0x3A,

        /// <summary>Unused register $3B (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3B = 0x3B,

        /// <summary>Unused register $3C (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3C = 0x3C,

        /// <summary>Unused register $3D (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3D = 0x3D,

        /// <summary>Unused register $3E (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3E = 0x3E,

        /// <summary>Unused register $3F (reads as $FF).</summary>
        [Description("Nothing here; reads $FF")]
        Unused3F = 0x3F,

        /// <summary>Number of register slots in one decoded image (64).</summary>
        [System.ComponentModel.Browsable(false)] // a count, not a register
        NUM_REGS = 0x40
    }

    /// <summary>Bit layout of control register 1 (<c>$D011</c>, <see cref="VReg.SCROLY_ctrl_1"/>).</summary>
    [System.Flags]
    public enum Ctrl1Bits : byte
    {
        /// <summary>Vertical scroll bit 0.</summary>
        [System.ComponentModel.Browsable(false)] // part of YSCROLL
        YSCROLL0 = 1 << 0,

        /// <summary>Vertical scroll bit 1.</summary>
        [System.ComponentModel.Browsable(false)] // part of YSCROLL
        YSCROLL1 = 1 << 1,

        /// <summary>Vertical scroll bit 2.</summary>
        [System.ComponentModel.Browsable(false)] // part of YSCROLL
        YSCROLL2 = 1 << 2,

        /// <summary>Row select — 25 rows when set, 24 when clear.</summary>
        [Description("Screen height: 1 = 25 rows, 0 = 24 rows")]
        RSEL = 1 << 3,

        /// <summary>Display enable.</summary>
        [Description("Screen on (0 = only the border colour)")]
        DEN = 1 << 4,

        /// <summary>Bitmap mode.</summary>
        [Description("Bitmap mode")]
        BMM = 1 << 5,

        /// <summary>Extended colour mode.</summary>
        [Description("Extended colour mode")]
        ECM = 1 << 6,

        /// <summary>Raster-compare MSB (bit 8 of the compare value).</summary>
        [Description("Bit 8 of the raster line; written, bit 8 of the line that asks for an interrupt")]
        RST8 = 1 << 7,

        /// <summary>
        /// Vertical scroll, 0 to 7 lines.
        /// </summary>
        [Description("Vertical scroll, 0 to 7 lines")]
        YSCROLL = 0x07,
    }

    /// <summary>Bit layout of control register 2 (<c>$D016</c>, <see cref="VReg.SCROLX_ctrl_2"/>).</summary>
    [System.Flags]
    public enum Ctrl2Bits : byte
    {
        /// <summary>Horizontal scroll bit 0.</summary>
        [System.ComponentModel.Browsable(false)] // part of XSCROLL
        XSCROLL0 = 1 << 0,

        /// <summary>Horizontal scroll bit 1.</summary>
        [System.ComponentModel.Browsable(false)] // part of XSCROLL
        XSCROLL1 = 1 << 1,

        /// <summary>Horizontal scroll bit 2.</summary>
        [System.ComponentModel.Browsable(false)] // part of XSCROLL
        XSCROLL2 = 1 << 2,

        /// <summary>Column select — 40 columns when set, 38 when clear.</summary>
        [Description("Screen width: 1 = 40 columns, 0 = 38 columns")]
        CSEL = 1 << 3,

        /// <summary>Multicolour mode.</summary>
        [Description("Multicolour mode")]
        MCM = 1 << 4,

        /// <summary>Reset (unused on production silicon).</summary>
        [Description("No effect on these chips (it stopped the first VIC-II)")]
        RES = 1 << 5,

        /// <summary>
        /// Horizontal scroll, 0 to 7 dots.
        /// </summary>
        [Description("Horizontal scroll, 0 to 7 dots")]
        XSCROLL = 0x07,
    }

    /// <summary>Bit layout of the interrupt latch / mask (<c>$D019/$D01A</c>).</summary>
    [System.Flags]
    public enum InterruptBits : byte
    {
        /// <summary>Raster-compare interrupt.</summary>
        [Description("The raster line has reached the line set in $D012 and $D011")]
        RST = 1 << 0,

        /// <summary>Sprite-to-background (mob/data) collision interrupt.</summary>
        [Description("A sprite touched the foreground of the screen")]
        MBC = 1 << 1,

        /// <summary>Sprite-to-sprite (mob/mob) collision interrupt.</summary>
        [Description("Two sprites touched")]
        MMC = 1 << 2,

        /// <summary>Light-pen interrupt.</summary>
        [Description("The light pen saw the beam")]
        LP = 1 << 3,

        /// <summary>Main IRQ flag (set when any enabled source is pending). Latch only.</summary>
        [Description("The interrupt line to the processor is pulled")]
        IRQ = 1 << 7
    }

    /// <summary>
    /// Backing store for the 64 decoded register slots, with an indexer keyed by
    /// <see cref="VReg"/>. Mirrors the legacy <c>Registers</c> helper.
    /// </summary>
    public sealed class VicRegisters
    {
        private readonly byte[] _reg = new byte[(int)VReg.NUM_REGS];

        /// <summary>Read a register by enum offset.</summary>
        /// <param name="register">Register to read.</param>
        /// <returns>The stored register value.</returns>
        public byte Read(VReg register) => _reg[(int)register];

        /// <summary>Write a register by enum offset.</summary>
        /// <param name="register">Register to write.</param>
        /// <param name="value">Value to store.</param>
        public void Write(VReg register, byte value) => _reg[(int)register] = value;

        /// <summary>Indexer access to a register slot by enum offset.</summary>
        /// <param name="register">Register to access.</param>
        public byte this[VReg register]
        {
            get => _reg[(int)register];
            set => _reg[(int)register] = value;
        }

        /// <summary>
        /// Apply the power-on default register values. The C64 KERNAL relies on
        /// the VIC powering up in standard text mode with the display enabled.
        /// </summary>
        public void InitRegisterConfig()
        {
            this[VReg.SCROLY_ctrl_1] = 0b10011011;
            this[VReg.SCROLX_ctrl_2] = 0b00001000;
            this[VReg.BGCOL0] = 0;
            this[VReg.BGCOL1] = 0;
            this[VReg.BGCOL2] = 0;
            this[VReg.BGCOL3] = 0;
        }

        /// <summary>Clear every register slot to zero.</summary>
        public void Reset()
        {
            for (VReg i = 0; i < VReg.NUM_REGS; i++)
            {
                this[i] = 0;
            }
        }
    }
}
