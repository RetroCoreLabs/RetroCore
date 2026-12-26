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
        [Description("Sprite 0 X-position (low byte)")]
        SP0X = 0x00,

        /// <summary>Sprite 0 Y position.</summary>
        [Description("Sprite 0 Y-position")]
        SP0Y = 0x01,

        /// <summary>Sprite 1 X position (low 8 bits).</summary>
        [Description("Sprite 1 X-position (low byte)")]
        SP1X = 0x02,

        /// <summary>Sprite 1 Y position.</summary>
        [Description("Sprite 1 Y-position")]
        SP1Y = 0x03,

        /// <summary>Sprite 2 X position (low 8 bits).</summary>
        [Description("Sprite 2 X-position (low byte)")]
        SP2X = 0x04,

        /// <summary>Sprite 2 Y position.</summary>
        [Description("Sprite 2 Y-position")]
        SP2Y = 0x05,

        /// <summary>Sprite 3 X position (low 8 bits).</summary>
        [Description("Sprite 3 X-position (low byte)")]
        SP3X = 0x06,

        /// <summary>Sprite 3 Y position.</summary>
        [Description("Sprite 3 Y-position")]
        SP3Y = 0x07,

        /// <summary>Sprite 4 X position (low 8 bits).</summary>
        [Description("Sprite 4 X-position (low byte)")]
        SP4X = 0x08,

        /// <summary>Sprite 4 Y position.</summary>
        [Description("Sprite 4 Y-position")]
        SP4Y = 0x09,

        /// <summary>Sprite 5 X position (low 8 bits).</summary>
        [Description("Sprite 5 X-position (low byte)")]
        SP5X = 0x0A,

        /// <summary>Sprite 5 Y position.</summary>
        [Description("Sprite 5 Y-position")]
        SP5Y = 0x0B,

        /// <summary>Sprite 6 X position (low 8 bits).</summary>
        [Description("Sprite 6 X-position (low byte)")]
        SP6X = 0x0C,

        /// <summary>Sprite 6 Y position.</summary>
        [Description("Sprite 6 Y-position")]
        SP6Y = 0x0D,

        /// <summary>Sprite 7 X position (low 8 bits).</summary>
        [Description("Sprite 7 X-position (low byte)")]
        SP7X = 0x0E,

        /// <summary>Sprite 7 Y position.</summary>
        [Description("Sprite 7 Y-position")]
        SP7Y = 0x0F,

        /// <summary>Most-significant X bit for all 8 sprites.</summary>
        [Description("Sprites 0-7 X-position MSBs")]
        MSIGX_mx8 = 0x10,

        /// <summary>Control register 1: RST8/ECM/BMM/DEN/RSEL + YSCROLL.</summary>
        [Description("Control register 1 — RST8, ECM, BMM, DEN, RSEL, YSCROLL")]
        [ChipRegisterBits(typeof(Ctrl1Bits), Access = RegisterAccess.ReadWrite)]
        SCROLY_ctrl_1 = 0x11,

        /// <summary>Raster counter (read) / raster-compare value low 8 bits (write).</summary>
        [Description("Raster counter / raster-compare value (low 8 bits)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        RASTER = 0x12,

        /// <summary>Light-pen latched X position.</summary>
        [Description("Light-pen X position")]
        LPENX = 0x13,

        /// <summary>Light-pen latched Y position.</summary>
        [Description("Light-pen Y position")]
        LPENY = 0x14,

        /// <summary>Sprite enable bits (one per sprite).</summary>
        [Description("Sprite enable register")]
        SPENA_me = 0x15,

        /// <summary>Control register 2: RES/MCM/CSEL + XSCROLL.</summary>
        [Description("Control register 2 — RES, MCM, CSEL, XSCROLL")]
        [ChipRegisterBits(typeof(Ctrl2Bits), Access = RegisterAccess.ReadWrite)]
        SCROLX_ctrl_2 = 0x16,

        /// <summary>Sprite vertical (Y) expansion bits.</summary>
        [Description("Sprite Y-expansion register")]
        XPAND_mye = 0x17,

        /// <summary>Video-matrix + character base address pointers.</summary>
        [Description("Video matrix / character base address pointers")]
        VMCSB_mem_ptrs = 0x18,

        /// <summary>Interrupt latch (status). Write a 1-bit to acknowledge a flag.</summary>
        [Description("Interrupt status latch — write 1 to acknowledge")]
        [ChipRegisterBits(typeof(InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        VICIRQ_int_latch = 0x19,

        /// <summary>Interrupt enable mask.</summary>
        [Description("Interrupt enable mask")]
        [ChipRegisterBits(typeof(InterruptBits), Access = RegisterAccess.ReadWrite)]
        IRQMSK_int_mask = 0x1A,

        /// <summary>Sprite-to-background display priority bits.</summary>
        [Description("Sprite-to-background priority register")]
        SPBGPR_mdp = 0x1B,

        /// <summary>Sprite multicolour-mode enable bits.</summary>
        [Description("Sprite multicolour mode register")]
        SPMC_mmc = 0x1C,

        /// <summary>Sprite horizontal (X) expansion bits.</summary>
        [Description("Sprite X-expansion register")]
        XXPAND_mxe = 0x1D,

        /// <summary>Sprite-to-sprite collision latch (cleared on read).</summary>
        [Description("Sprite-to-sprite collision register (cleared on read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SPSPCL_mcm = 0x1E,

        /// <summary>Sprite-to-foreground collision latch (cleared on read).</summary>
        [Description("Sprite-to-foreground collision register (cleared on read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SPFGCL_mcd = 0x1F,

        /// <summary>Border colour (4-bit palette index).</summary>
        [Description("Border colour register")]
        EXTCOL_ec = 0x20,

        /// <summary>Background colour 0.</summary>
        [Description("Background colour register 0")]
        BGCOL0 = 0x21,

        /// <summary>Background colour 1.</summary>
        [Description("Background colour register 1")]
        BGCOL1 = 0x22,

        /// <summary>Background colour 2.</summary>
        [Description("Background colour register 2")]
        BGCOL2 = 0x23,

        /// <summary>Background colour 3.</summary>
        [Description("Background colour register 3")]
        BGCOL3 = 0x24,

        /// <summary>Sprite multicolour 0 (shared).</summary>
        [Description("Sprite multicolour register 0")]
        SPMCO = 0x25,

        /// <summary>Sprite multicolour 1 (shared).</summary>
        [Description("Sprite multicolour register 1")]
        SPMC1 = 0x26,

        /// <summary>Sprite 0 main colour.</summary>
        [Description("Sprite 0 colour register")]
        SP0COL = 0x27,

        /// <summary>Sprite 1 main colour.</summary>
        [Description("Sprite 1 colour register")]
        SP1COL = 0x28,

        /// <summary>Sprite 2 main colour.</summary>
        [Description("Sprite 2 colour register")]
        SP2COL = 0x29,

        /// <summary>Sprite 3 main colour.</summary>
        [Description("Sprite 3 colour register")]
        SP3COL = 0x2A,

        /// <summary>Sprite 4 main colour.</summary>
        [Description("Sprite 4 colour register")]
        SP4COL = 0x2B,

        /// <summary>Sprite 5 main colour.</summary>
        [Description("Sprite 5 colour register")]
        SP5COL = 0x2C,

        /// <summary>Sprite 6 main colour.</summary>
        [Description("Sprite 6 colour register")]
        SP6COL = 0x2D,

        /// <summary>Sprite 7 main colour.</summary>
        [Description("Sprite 7 colour register")]
        SP7COL = 0x2E,

        /// <summary>Extended keyboard scan-line control (C128 only).</summary>
        [Description("Extended keyboard scan-line control (C128 only)")]
        XSCAN = 0x2F,

        /// <summary>Processor clock-rate / 2 MHz fast-mode control (C128 only).</summary>
        [Description("Processor clock-rate control (C128 only)")]
        CLKRATE = 0x30,

        /// <summary>Unused register $31 (reads as $FF).</summary>
        Unused31 = 0x31,

        /// <summary>Unused register $32 (reads as $FF).</summary>
        Unused32 = 0x32,

        /// <summary>Unused register $33 (reads as $FF).</summary>
        Unused33 = 0x33,

        /// <summary>Unused register $34 (reads as $FF).</summary>
        Unused34 = 0x34,

        /// <summary>Unused register $35 (reads as $FF).</summary>
        Unused35 = 0x35,

        /// <summary>Unused register $36 (reads as $FF).</summary>
        Unused36 = 0x36,

        /// <summary>Unused register $37 (reads as $FF).</summary>
        Unused37 = 0x37,

        /// <summary>Unused register $38 (reads as $FF).</summary>
        Unused38 = 0x38,

        /// <summary>Unused register $39 (reads as $FF).</summary>
        Unused39 = 0x39,

        /// <summary>Unused register $3A (reads as $FF).</summary>
        Unused3A = 0x3A,

        /// <summary>Unused register $3B (reads as $FF).</summary>
        Unused3B = 0x3B,

        /// <summary>Unused register $3C (reads as $FF).</summary>
        Unused3C = 0x3C,

        /// <summary>Unused register $3D (reads as $FF).</summary>
        Unused3D = 0x3D,

        /// <summary>Unused register $3E (reads as $FF).</summary>
        Unused3E = 0x3E,

        /// <summary>Unused register $3F (reads as $FF).</summary>
        Unused3F = 0x3F,

        /// <summary>Number of register slots in one decoded image (64).</summary>
        NUM_REGS = 0x40
    }

    /// <summary>Bit layout of control register 1 (<c>$D011</c>, <see cref="VReg.SCROLY_ctrl_1"/>).</summary>
    [System.Flags]
    public enum Ctrl1Bits : byte
    {
        /// <summary>Vertical scroll bit 0.</summary>
        YSCROLL0 = 1 << 0,

        /// <summary>Vertical scroll bit 1.</summary>
        YSCROLL1 = 1 << 1,

        /// <summary>Vertical scroll bit 2.</summary>
        YSCROLL2 = 1 << 2,

        /// <summary>Row select — 25 rows when set, 24 when clear.</summary>
        RSEL = 1 << 3,

        /// <summary>Display enable.</summary>
        DEN = 1 << 4,

        /// <summary>Bitmap mode.</summary>
        BMM = 1 << 5,

        /// <summary>Extended colour mode.</summary>
        ECM = 1 << 6,

        /// <summary>Raster-compare MSB (bit 8 of the compare value).</summary>
        RST8 = 1 << 7
    }

    /// <summary>Bit layout of control register 2 (<c>$D016</c>, <see cref="VReg.SCROLX_ctrl_2"/>).</summary>
    [System.Flags]
    public enum Ctrl2Bits : byte
    {
        /// <summary>Horizontal scroll bit 0.</summary>
        XSCROLL0 = 1 << 0,

        /// <summary>Horizontal scroll bit 1.</summary>
        XSCROLL1 = 1 << 1,

        /// <summary>Horizontal scroll bit 2.</summary>
        XSCROLL2 = 1 << 2,

        /// <summary>Column select — 40 columns when set, 38 when clear.</summary>
        CSEL = 1 << 3,

        /// <summary>Multicolour mode.</summary>
        MCM = 1 << 4,

        /// <summary>Reset (unused on production silicon).</summary>
        RES = 1 << 5
    }

    /// <summary>Bit layout of the interrupt latch / mask (<c>$D019/$D01A</c>).</summary>
    [System.Flags]
    public enum InterruptBits : byte
    {
        /// <summary>Raster-compare interrupt.</summary>
        RST = 1 << 0,

        /// <summary>Sprite-to-background (mob/data) collision interrupt.</summary>
        MBC = 1 << 1,

        /// <summary>Sprite-to-sprite (mob/mob) collision interrupt.</summary>
        MMC = 1 << 2,

        /// <summary>Light-pen interrupt.</summary>
        LP = 1 << 3,

        /// <summary>Main IRQ flag (set when any enabled source is pending). Latch only.</summary>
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
