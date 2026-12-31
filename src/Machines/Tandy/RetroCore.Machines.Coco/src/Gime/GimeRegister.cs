//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Coco.Chips
{
    /// <summary>
    /// GIME (TCC1014) control-register offsets, relative to the register block
    /// base <c>$FF90</c>. Verified against MAME <c>src/mame/trs/gime.cpp</c> and
    /// the CoCo3FPGA Verilog (`FFF0.v`).
    /// </summary>
    /// <remarks>
    /// The GIME decodes three $FFxx blocks:
    ///  - <c>$FF90-$FF9F</c> — control registers (these names).
    ///  - <c>$FFA0-$FFAF</c> — MMU bank registers (two 8-entry task sets).
    ///  - <c>$FFB0-$FFBF</c> — 16-entry 6-bit RGB/composite palette.
    /// </remarks>
    public enum GimeRegister
    {
        /// <summary>$FF90 INIT0 — COCO compat (b7), MMU enable (b6), IRQ enable/IEN (b5), FIRQ enable/FEN (b4), MC3 (b3), SCS/MC2 (b2), ROM-map MC1:MC0 (b1:0).</summary>
        [System.ComponentModel.Description("Old or new video, memory mapping, main interrupt switches, ROM map")]
        [ChipRegisterBits(typeof(GimeInit0Fields), Access = RegisterAccess.ReadWrite)]
        Init0 = 0x00,

        /// <summary>$FF91 INIT1 — timer input select/TINS (b5), task-register select/TR (b0).</summary>
        [System.ComponentModel.Description("Timer speed, and which set of memory blocks is used")]
        [ChipRegisterBits(typeof(GimeInit1Fields), Access = RegisterAccess.ReadWrite)]
        Init1 = 0x01,

        /// <summary>$FF92 IRQ enable register — per-source IRQ mask (read = acknowledge latched sources).</summary>
        [System.ComponentModel.Description("Read: IRQ sources that have fired, and they are cleared. Write: which sources may")]
        [ChipRegisterBits(typeof(GimeInterruptSource), Access = RegisterAccess.ReadHasSideEffects)]
        IrqEnable = 0x02,

        /// <summary>$FF93 FIRQ enable register — per-source FIRQ mask (read = acknowledge latched sources).</summary>
        [System.ComponentModel.Description("Read: FIRQ sources that have fired, and they are cleared. Write: which sources may")]
        [ChipRegisterBits(typeof(GimeInterruptSource), Access = RegisterAccess.ReadHasSideEffects)]
        FirqEnable = 0x03,

        /// <summary>$FF94 timer most-significant nibble (bits 11:8 of the 12-bit timer).</summary>
        [System.ComponentModel.Description("Timer start value, high 4 bits; writing it starts the timer")]
        [ChipRegisterBits(typeof(GimeTimerHighBits), Access = RegisterAccess.ReadWrite)]
        TimerMsb = 0x04,

        /// <summary>$FF95 timer least-significant byte (bits 7:0).</summary>
        [System.ComponentModel.Description("Timer start value, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TimerLsb = 0x05,

        /// <summary>$FF98 video mode — graphics/BP (b7), burst-invert (b5), monochrome (b4), 50 Hz (b3), lines-per-row (b2:0).</summary>
        [System.ComponentModel.Description("Text or graphics, colour, lines in a row")]
        [ChipRegisterBits(typeof(GimeVideoModeBits), Access = RegisterAccess.ReadWrite)]
        VideoMode = 0x08,

        /// <summary>$FF99 video resolution — lines-per-field (b6:5), horizontal res (b4:2), colour res (b1:0).</summary>
        [System.ComponentModel.Description("Lines, columns and colours")]
        [ChipRegisterBits(typeof(GimeResolutionBits), Access = RegisterAccess.ReadWrite)]
        VideoResolution = 0x09,

        /// <summary>$FF9A border colour — 6-bit palette index.</summary>
        [System.ComponentModel.Description("Border colour")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Border = 0x0A,

        /// <summary>$FF9C vertical scroll — fine row offset (b3:0).</summary>
        [System.ComponentModel.Description("Vertical scroll, in lines")]
        [ChipRegisterBits(typeof(GimeVerticalScrollBits), Access = RegisterAccess.ReadWrite)]
        VerticalScroll = 0x0C,

        /// <summary>$FF9D vertical offset most-significant byte (video base address high).</summary>
        [System.ComponentModel.Description("Start of the screen in memory, bits 18 to 11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalOffsetMsb = 0x0D,

        /// <summary>$FF9E vertical offset middle byte (video base address low).</summary>
        [System.ComponentModel.Description("Start of the screen in memory, bits 10 to 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalOffsetLsb = 0x0E,

        /// <summary>$FF9F horizontal offset — virtual-enable (b7) + 7-bit offset (b6:0).</summary>
        [System.ComponentModel.Description("Horizontal scroll, and the wide screen")]
        [ChipRegisterBits(typeof(GimeHorizontalBits), Access = RegisterAccess.ReadWrite)]
        HorizontalOffset = 0x0F,

        // ── Palette $FFB0-$FFBF (offsets 0x20-0x2F from $FF90) ────────────────
        // Sixteen 6-bit RGB colour registers. In native text these are split:
        // entries 0-7 are background colours, 8-15 are foreground colours, both
        // selected by the per-cell attribute byte. Exposed so `chip.read` can dump
        // the live palette (e.g. to diagnose a "wrong colour" screen).

        /// <summary>$FFB0 palette entry 0 — 6-bit RGB (b5:0).</summary>
        [System.ComponentModel.Description("Palette colour 0")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette0 = 0x20,

        /// <summary>$FFB1 palette entry 1 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 1")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette1 = 0x21,

        /// <summary>$FFB2 palette entry 2 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 2")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette2 = 0x22,

        /// <summary>$FFB3 palette entry 3 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 3")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette3 = 0x23,

        /// <summary>$FFB4 palette entry 4 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 4")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette4 = 0x24,

        /// <summary>$FFB5 palette entry 5 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 5")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette5 = 0x25,

        /// <summary>$FFB6 palette entry 6 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 6")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette6 = 0x26,

        /// <summary>$FFB7 palette entry 7 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 7")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette7 = 0x27,

        /// <summary>$FFB8 palette entry 8 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 8")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette8 = 0x28,

        /// <summary>$FFB9 palette entry 9 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 9")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette9 = 0x29,

        /// <summary>$FFBA palette entry 10 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 10")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette10 = 0x2A,

        /// <summary>$FFBB palette entry 11 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 11")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette11 = 0x2B,

        /// <summary>$FFBC palette entry 12 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 12")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette12 = 0x2C,

        /// <summary>$FFBD palette entry 13 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 13")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette13 = 0x2D,

        /// <summary>$FFBE palette entry 14 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 14")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette14 = 0x2E,

        /// <summary>$FFBF palette entry 15 — 6-bit RGB.</summary>
        [System.ComponentModel.Description("Palette colour 15")]
        [ChipRegisterBits(typeof(GimeColorBits), Access = RegisterAccess.ReadWrite)]
        Palette15 = 0x2F,

        /// <summary>
        /// Memory block (8 KB) at $0000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $0000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block0 = 0x10,

        /// <summary>
        /// Memory block (8 KB) at $2000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $2000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block1 = 0x11,

        /// <summary>
        /// Memory block (8 KB) at $4000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $4000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block2 = 0x12,

        /// <summary>
        /// Memory block (8 KB) at $6000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $6000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block3 = 0x13,

        /// <summary>
        /// Memory block (8 KB) at $8000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $8000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block4 = 0x14,

        /// <summary>
        /// Memory block (8 KB) at $A000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $A000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block5 = 0x15,

        /// <summary>
        /// Memory block (8 KB) at $C000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $C000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block6 = 0x16,

        /// <summary>
        /// Memory block (8 KB) at $E000 for task 0.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $E000 for task 0")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Block7 = 0x17,

        /// <summary>
        /// Memory block (8 KB) at $0000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $0000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block0 = 0x18,

        /// <summary>
        /// Memory block (8 KB) at $2000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $2000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block1 = 0x19,

        /// <summary>
        /// Memory block (8 KB) at $4000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $4000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block2 = 0x1A,

        /// <summary>
        /// Memory block (8 KB) at $6000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $6000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block3 = 0x1B,

        /// <summary>
        /// Memory block (8 KB) at $8000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $8000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block4 = 0x1C,

        /// <summary>
        /// Memory block (8 KB) at $A000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $A000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block5 = 0x1D,

        /// <summary>
        /// Memory block (8 KB) at $C000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $C000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block6 = 0x1E,

        /// <summary>
        /// Memory block (8 KB) at $E000 for task 1.
        /// </summary>
        [System.ComponentModel.Description("Memory block (8 KB) at $E000 for task 1")]
        [ChipRegisterBits(typeof(GimeBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Block7 = 0x1F,
    }

    /// <summary>
    /// INIT0 (<c>$FF90</c>) control bits. MC1:MC0 (the two low bits) form the ROM
    /// map field; they are decoded individually here.
    /// </summary>
    [System.Flags]
    public enum GimeInit0Bits : byte
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>MC0 — ROM map bit 0 (with MC1: 00/01 = 16K internal + cart, 10 = 32K internal, 11 = 32K cartridge).</summary>
        [System.ComponentModel.Description("MC0 — ROM map bit 0 (with MC1: 00/01=16K int+cart, 10=32K int, 11=32K cart)")]
        RomMapMc0 = 1 << 0,

        /// <summary>MC1 — ROM map bit 1.</summary>
        [System.ComponentModel.Description("MC1 — ROM map bit 1")]
        RomMapMc1 = 1 << 1,

        /// <summary>MC2 — external SCS / I/O chip select.</summary>
        [System.ComponentModel.Description("MC2 — external SCS / I/O chip-select enable")]
        ExternalScs = 1 << 2,

        /// <summary>MC3 — $FE00-$FEFF constant-RAM enable.</summary>
        [System.ComponentModel.Description("MC3 — $FE00-$FEFF constant-RAM enable")]
        ConstantRam = 1 << 3,

        /// <summary>FEN — master FIRQ output enable.</summary>
        [System.ComponentModel.Description("FEN — master FIRQ output enable")]
        FirqEnable = 1 << 4,

        /// <summary>IEN — master IRQ output enable.</summary>
        [System.ComponentModel.Description("IEN — master IRQ output enable")]
        IrqEnable = 1 << 5,

        /// <summary>MMUEN — banking MMU enable.</summary>
        [System.ComponentModel.Description("MMUEN — banking MMU enable")]
        MmuEnable = 1 << 6,

        /// <summary>COCO — CoCo 1/2 compatibility (legacy video) when set.</summary>
        [System.ComponentModel.Description("COCO — CoCo 1/2 compatibility (legacy video) when set")]
        CocoCompat = 1 << 7,
    }

    /// <summary>
    /// INIT1 (<c>$FF91</c>) control bits.
    /// </summary>
    [System.Flags]
    public enum GimeInit1Bits : byte
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>TR — MMU task-register select (0 or 1).</summary>
        [System.ComponentModel.Description("TR — MMU task-register select (0 or 1)")]
        TaskRegister = 1 << 0,

        /// <summary>TINS — timer clock select: 1 = ~279 ns (fast), 0 = ~63.5 µs (slow).</summary>
        [System.ComponentModel.Description("TINS — timer clock: 1 = ~279 ns (fast), 0 = ~63.5 µs (slow)")]
        TimerInput = 1 << 5,
    }

    /// <summary>
    /// GIME interrupt sources, in the bit layout used by both the IRQ enable
    /// register (<c>$FF92</c>) and the FIRQ enable register (<c>$FF93</c>).
    /// </summary>
    [System.Flags]
    public enum GimeInterruptSource : byte
    {
        /// <summary>No source.</summary>
        None = 0x00,

        /// <summary>EI0 — cartridge interrupt (<c>/CART</c>).</summary>
        [System.ComponentModel.Description("EI0 — cartridge interrupt (/CART)")]
        Cartridge = 0x01,

        /// <summary>EI1 — keyboard interrupt (any key down while enabled).</summary>
        [System.ComponentModel.Description("EI1 — keyboard interrupt (any key down while enabled)")]
        Keyboard = 0x02,

        /// <summary>EI2 — serial / external interrupt.</summary>
        [System.ComponentModel.Description("EI2 — serial / external interrupt")]
        Serial = 0x04,

        /// <summary>Vertical-border (vsync / vblank) interrupt.</summary>
        [System.ComponentModel.Description("VBORD — vertical-border (vsync / vblank) interrupt")]
        VBorder = 0x08,

        /// <summary>Horizontal-border (hsync) interrupt.</summary>
        [System.ComponentModel.Description("HBORD — horizontal-border (hsync) interrupt")]
        HBorder = 0x10,

        /// <summary>Programmable-timer underflow interrupt.</summary>
        [System.ComponentModel.Description("TMR — programmable-timer underflow interrupt")]
        Timer = 0x20,
    }
}
