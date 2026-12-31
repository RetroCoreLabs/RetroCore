//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// The CPU-visible I/O ports of an IBM VGA, as absolute port numbers.
    /// </summary>
    /// <remarks>
    /// The VGA decodes two CRTC port pairs — the colour pair (<c>0x3D4</c>/<c>0x3D5</c>)
    /// and the monochrome pair (<c>0x3B4</c>/<c>0x3B5</c>) — selected at runtime by the
    /// Miscellaneous Output register's I/O-address-select bit. The Input-Status-1 and
    /// Feature-Control ports follow the same colour/mono split (<c>0x3DA</c> vs
    /// <c>0x3BA</c>). Everything in the <c>0x3C0</c>-<c>0x3CF</c> block is fixed
    /// regardless of the colour/mono choice.
    /// </remarks>
    public enum VgaPort : uint
    {
        /// <summary>CRTC index register, monochrome decode (<c>0x3B4</c>).</summary>
        CrtcIndexMono = 0x3B4,

        /// <summary>CRTC data register, monochrome decode (<c>0x3B5</c>).</summary>
        CrtcDataMono = 0x3B5,

        /// <summary>Input Status 1 read / Feature Control write, monochrome decode (<c>0x3BA</c>).</summary>
        InputStatus1Mono = 0x3BA,

        /// <summary>Attribute Controller index/data write port — the shared index/data flip-flop (<c>0x3C0</c>).</summary>
        AttributeIndexData = 0x3C0,

        /// <summary>Attribute Controller data read port (<c>0x3C1</c>).</summary>
        AttributeDataRead = 0x3C1,

        /// <summary>Miscellaneous Output write / Input Status 0 read (<c>0x3C2</c>).</summary>
        MiscOutputWrite = 0x3C2,

        /// <summary>Sequencer index register (<c>0x3C4</c>).</summary>
        SequencerIndex = 0x3C4,

        /// <summary>Sequencer data register (<c>0x3C5</c>).</summary>
        SequencerData = 0x3C5,

        /// <summary>DAC pixel (PEL) mask register (<c>0x3C6</c>).</summary>
        DacPelMask = 0x3C6,

        /// <summary>DAC read index write / DAC state read (<c>0x3C7</c>).</summary>
        DacReadIndex = 0x3C7,

        /// <summary>DAC write index (<c>0x3C8</c>).</summary>
        DacWriteIndex = 0x3C8,

        /// <summary>DAC palette data — three sequential reads/writes (R, G, B), each 6-bit (<c>0x3C9</c>).</summary>
        DacData = 0x3C9,

        /// <summary>Feature Control read (<c>0x3CA</c>).</summary>
        FeatureControlRead = 0x3CA,

        /// <summary>Miscellaneous Output read (<c>0x3CC</c>).</summary>
        MiscOutputRead = 0x3CC,

        /// <summary>Graphics Controller index register (<c>0x3CE</c>).</summary>
        GraphicsIndex = 0x3CE,

        /// <summary>Graphics Controller data register (<c>0x3CF</c>).</summary>
        GraphicsData = 0x3CF,

        /// <summary>CRTC index register, colour decode (<c>0x3D4</c>).</summary>
        CrtcIndexColor = 0x3D4,

        /// <summary>CRTC data register, colour decode (<c>0x3D5</c>).</summary>
        CrtcDataColor = 0x3D5,

        /// <summary>Input Status 1 read / Feature Control write, colour decode (<c>0x3DA</c>).</summary>
        InputStatus1Color = 0x3DA,
    }

    /// <summary>
    /// CRTC register indices (selected through the CRTC index port, read/written
    /// through the CRTC data port). Only the registers the renderer and BIOS rely on
    /// are documented in detail; the rest store timing values verbatim.
    /// </summary>
    public enum VgaCrtcRegister
    {
        /// <summary>R00 — horizontal total (character clocks minus 5).</summary>
        [Description("Horizontal total")]
        HorizontalTotal = 0x00,

        /// <summary>R01 — horizontal display-enable end (last active character column minus 1).</summary>
        [Description("Horizontal display end")]
        HorizontalDisplayEnd = 0x01,

        /// <summary>R02 — start of horizontal blanking.</summary>
        [Description("Start horizontal blanking")]
        StartHorizontalBlanking = 0x02,

        /// <summary>R03 — end of horizontal blanking (plus display-enable skew).</summary>
        [Description("End horizontal blanking")]
        EndHorizontalBlanking = 0x03,

        /// <summary>R04 — start of horizontal retrace pulse.</summary>
        [Description("Start horizontal retrace")]
        StartHorizontalRetrace = 0x04,

        /// <summary>R05 — end of horizontal retrace pulse.</summary>
        [Description("End horizontal retrace")]
        EndHorizontalRetrace = 0x05,

        /// <summary>R06 — vertical total (low 8 bits; high bits in the overflow register).</summary>
        [Description("Vertical total")]
        VerticalTotal = 0x06,

        /// <summary>R07 — overflow register (high bits of several vertical timing fields).</summary>
        [Description("Overflow (high vertical timing bits)")]
        Overflow = 0x07,

        /// <summary>R08 — preset row scan (smooth vertical scroll).</summary>
        [Description("Preset row scan")]
        PresetRowScan = 0x08,

        /// <summary>R09 — maximum scan line (character cell height minus 1); bit 7 = scan doubling.</summary>
        [Description("Maximum scan line / character cell height")]
        MaximumScanLine = 0x09,

        /// <summary>R0A — cursor scan-line start; bit 5 disables the cursor.</summary>
        [Description("Cursor start scan line")]
        CursorStart = 0x0A,

        /// <summary>R0B — cursor scan-line end.</summary>
        [Description("Cursor end scan line")]
        CursorEnd = 0x0B,

        /// <summary>R0C — display start address, high byte.</summary>
        [Description("Start address high")]
        StartAddressHigh = 0x0C,

        /// <summary>R0D — display start address, low byte.</summary>
        [Description("Start address low")]
        StartAddressLow = 0x0D,

        /// <summary>R0E — text cursor location, high byte.</summary>
        [Description("Cursor location high")]
        CursorLocationHigh = 0x0E,

        /// <summary>R0F — text cursor location, low byte.</summary>
        [Description("Cursor location low")]
        CursorLocationLow = 0x0F,

        /// <summary>R10 — vertical retrace start (low 8 bits).</summary>
        [Description("Vertical retrace start")]
        VerticalRetraceStart = 0x10,

        /// <summary>R11 — vertical retrace end; bit 7 protects R00-R07, bit 5 enables the vertical-retrace interrupt.</summary>
        [Description("Vertical retrace end / protect + IRQ enable")]
        VerticalRetraceEnd = 0x11,

        /// <summary>R12 — vertical display-enable end (low 8 bits) — the active pixel height minus 1.</summary>
        [Description("Vertical display end")]
        VerticalDisplayEnd = 0x12,

        /// <summary>R13 — offset / logical line width (added per scan line, in words or doublewords).</summary>
        [Description("Offset (logical line width)")]
        Offset = 0x13,

        /// <summary>R14 — underline location; bit 5 = count-by-4, bit 6 = doubleword addressing.</summary>
        [Description("Underline location")]
        UnderlineLocation = 0x14,

        /// <summary>R15 — start of vertical blanking (low 8 bits).</summary>
        [Description("Start vertical blanking")]
        StartVerticalBlanking = 0x15,

        /// <summary>R16 — end of vertical blanking.</summary>
        [Description("End vertical blanking")]
        EndVerticalBlanking = 0x16,

        /// <summary>R17 — CRTC mode control; bit 6 = byte/word, bit 5 = address-wrap, bit 0/1 = MA-row mapping, bit 7 = sync enable.</summary>
        [Description("CRTC mode control")]
        ModeControl = 0x17,

        /// <summary>R18 — line compare (low 8 bits) — split-screen scan line.</summary>
        [Description("Line compare")]
        LineCompare = 0x18,
    }

    /// <summary>
    /// Sequencer register indices (selected through <c>0x3C4</c>, data through <c>0x3C5</c>).
    /// </summary>
    public enum VgaSequencerRegister
    {
        /// <summary>SR00 — reset control (synchronous + asynchronous reset bits).</summary>
        [Description("Reset control")]
        Reset = 0x00,

        /// <summary>SR01 — clocking mode; bit 0 = 8/9-dot character width, bit 5 = screen-off.</summary>
        [Description("Clocking mode (dot width, screen off)")]
        [ChipRegisterBits(typeof(VgaSequencerClockingBits), Access = RegisterAccess.ReadWrite)]
        ClockingMode = 0x01,

        /// <summary>SR02 — map (plane) write-enable mask; bits 0-3 enable planes 0-3 for CPU writes.</summary>
        [Description("Map mask — per-plane CPU write enable")]
        MapMask = 0x02,

        /// <summary>SR03 — character map select; picks which font bank in plane 2 supplies text glyphs.</summary>
        [Description("Character map select (font bank in plane 2)")]
        CharacterMapSelect = 0x03,

        /// <summary>SR04 — memory mode; bit 1 = extended (256 KB), bit 2 = odd/even disable, bit 3 = chain-4.</summary>
        [Description("Memory mode (extended, odd/even, chain-4)")]
        [ChipRegisterBits(typeof(VgaSequencerMemoryModeBits), Access = RegisterAccess.ReadWrite)]
        MemoryMode = 0x04,
    }

    /// <summary>
    /// Graphics Controller register indices (selected through <c>0x3CE</c>, data through <c>0x3CF</c>).
    /// </summary>
    public enum VgaGraphicsRegister
    {
        /// <summary>GR00 — set/reset value (per-plane constant for write modes 0 and 3).</summary>
        [Description("Set/reset value")]
        SetReset = 0x00,

        /// <summary>GR01 — enable set/reset (per-plane enable of the set/reset value in write mode 0).</summary>
        [Description("Enable set/reset")]
        EnableSetReset = 0x01,

        /// <summary>GR02 — colour compare value (read mode 1).</summary>
        [Description("Colour compare")]
        ColorCompare = 0x02,

        /// <summary>GR03 — data rotate count (bits 0-2) and raster-op function (bits 3-4: none/AND/OR/XOR).</summary>
        [Description("Data rotate / function select")]
        DataRotate = 0x03,

        /// <summary>GR04 — read map select (which plane a read-mode-0 CPU read returns).</summary>
        [Description("Read map select")]
        ReadMapSelect = 0x04,

        /// <summary>GR05 — mode register; bits 0-1 = write mode, bit 3 = read mode, bit 4 = odd/even, bit 5 = shift256.</summary>
        [Description("Graphics mode (write mode, read mode, shift)")]
        [ChipRegisterBits(typeof(VgaGraphicsModeBits), Access = RegisterAccess.ReadWrite)]
        Mode = 0x05,

        /// <summary>GR06 — miscellaneous; bit 0 = graphics/alpha, bit 1 = chain odd/even, bits 2-3 = memory map select.</summary>
        [Description("Miscellaneous (graphics, odd/even, memory map)")]
        [ChipRegisterBits(typeof(VgaGraphicsMiscBits), Access = RegisterAccess.ReadWrite)]
        Miscellaneous = 0x06,

        /// <summary>GR07 — colour don't-care (which planes participate in the read-mode-1 compare).</summary>
        [Description("Colour don't care")]
        ColorDontCare = 0x07,

        /// <summary>GR08 — bit mask (per-bit select of new data vs latch in write modes 0, 2, 3).</summary>
        [Description("Bit mask")]
        BitMask = 0x08,
    }

    /// <summary>
    /// Attribute Controller register indices (selected through the <c>0x3C0</c> index/data flip-flop).
    /// </summary>
    public enum VgaAttributeRegister
    {
        /// <summary>AR00-AR0F — the 16 internal palette registers (4-bit pixel value to 6-bit DAC index).</summary>
        [Description("Internal palette register 0")]
        Palette0 = 0x00,

        /// <summary>AR10 — attribute mode control; bit 0 = graphics, bit 3 = blink, bit 6 = 8-bit (256-colour) mode.</summary>
        [Description("Attribute mode control")]
        [ChipRegisterBits(typeof(VgaAttributeModeBits), Access = RegisterAccess.ReadWrite)]
        ModeControl = 0x10,

        /// <summary>AR11 — overscan (border) colour, a direct DAC index.</summary>
        [Description("Overscan (border) colour")]
        OverscanColor = 0x11,

        /// <summary>AR12 — colour plane enable; masks which of the four planes drive the pixel value.</summary>
        [Description("Colour plane enable")]
        ColorPlaneEnable = 0x12,

        /// <summary>AR13 — horizontal pixel panning (0-8 pixel fine scroll).</summary>
        [Description("Horizontal pixel panning")]
        HorizontalPixelPanning = 0x13,

        /// <summary>AR14 — colour select; supplies the high DAC-index bits (P4-P7 / P6-P7) outside 256-colour mode.</summary>
        [Description("Colour select (high DAC index bits)")]
        ColorSelect = 0x14,
    }

    /// <summary>
    /// Bit layout of the Sequencer Clocking-Mode register (SR01).
    /// </summary>
    [Flags]
    public enum VgaSequencerClockingBits : byte
    {
        /// <summary>Bit 0 — 8-dot (set) vs 9-dot (clear) character width.</summary>
        [Description("Character width: 1 = 8 dots, 0 = 9 dots")]
        DotMode8 = 1 << 0,

        /// <summary>Bit 2 — shift-load: load the video shift register every 2nd (set) or every (clear) character clock.</summary>
        [Description("Shift registers loaded every second character clock")]
        ShiftLoad = 1 << 2,

        /// <summary>Bit 3 — dot clock divided by two (40-column / low-resolution timing).</summary>
        [Description("Dot clock divided by 2")]
        DotClockDiv2 = 1 << 3,

        /// <summary>Bit 5 — screen off (blank the display and free memory bandwidth for the CPU).</summary>
        [Description("Screen off; the sync pulses go on")]
        ScreenOff = 1 << 5,

        /// <summary>
        /// Shift registers loaded every fourth character clock.
        /// </summary>
        [Description("Shift registers loaded every fourth character clock")]
        ShiftFour = 1 << 4,
    }

    /// <summary>
    /// Bit layout of the Sequencer Memory-Mode register (SR04).
    /// </summary>
    [Flags]
    public enum VgaSequencerMemoryModeBits : byte
    {
        /// <summary>Bit 1 — extended memory: the card has more than 64 KB per plane (always set on a 256 KB VGA).</summary>
        [Description("More than 64 KB of display memory is used, up to 256 KB")]
        ExtendedMemory = 1 << 1,

        /// <summary>Bit 2 — odd/even host-addressing disable (set for planar graphics, clear for text odd/even).</summary>
        [Description("Odd/even addressing off: every address goes to the maps in the map mask")]
        OddEvenDisable = 1 << 2,

        /// <summary>Bit 3 — chain-4: address bits 0-1 select the plane (256-colour mode 13h).</summary>
        [Description("Chain 4: the two low address bits choose the map")]
        Chain4 = 1 << 3,
    }

    /// <summary>
    /// Bit layout of the Graphics Controller Mode register (GR05).
    /// </summary>
    [Flags]
    public enum VgaGraphicsModeBits : byte
    {
        /// <summary>Bits 0-1 — write mode (0-3).</summary>
        [Description("Write mode (bits 0-1)")]
        WriteModeMask = 0x03,

        /// <summary>Bit 3 — read mode: 0 = read map select plane, 1 = colour compare.</summary>
        [Description("Read mode (0 = plane, 1 = colour compare)")]
        ReadMode1 = 1 << 3,

        /// <summary>Bit 4 — host odd/even addressing (CGA-compatible).</summary>
        [Description("Host odd/even addressing")]
        OddEven = 1 << 4,

        /// <summary>Bit 5 — shift-register interleave for CGA 4-colour graphics.</summary>
        [Description("CGA 4-colour shift mode")]
        ShiftRegister = 1 << 5,

        /// <summary>Bit 6 — 256-colour shift mode (packed pixels for mode 13h).</summary>
        [Description("256-colour shift mode")]
        Shift256 = 1 << 6,
    }

    /// <summary>
    /// Bit layout of the Graphics Controller Miscellaneous register (GR06).
    /// </summary>
    [Flags]
    public enum VgaGraphicsMiscBits : byte
    {
        /// <summary>Bit 0 — graphics mode (set) vs alphanumeric/text mode (clear).</summary>
        [Description("Graphics mode (1 = graphics, 0 = text)")]
        GraphicsMode = 1 << 0,

        /// <summary>Bit 1 — chain odd/even: address bit 0 becomes the low plane-select bit.</summary>
        [Description("Chain odd/even")]
        ChainOddEven = 1 << 1,

        /// <summary>Bits 2-3 — memory map select: 0 = A0000-BFFFF, 1 = A0000-AFFFF, 2 = B0000-B7FFF, 3 = B8000-BFFFF.</summary>
        [Description("Memory map select (aperture)")]
        MemoryMapMask = 0x0C,
    }

    /// <summary>
    /// Bit layout of the Attribute Controller Mode-Control register (AR10).
    /// </summary>
    [Flags]
    public enum VgaAttributeModeBits : byte
    {
        /// <summary>Bit 0 — graphics mode (set) vs alphanumeric/text mode (clear).</summary>
        [Description("Graphics / alphanumeric select")]
        GraphicsMode = 1 << 0,

        /// <summary>Bit 1 — monochrome emulation (MDA-style attribute decode).</summary>
        [Description("Monochrome emulation")]
        MonochromeEmulation = 1 << 1,

        /// <summary>Bit 2 — line-graphics enable (9th-dot replication for box-drawing glyphs 0xC0-0xDF).</summary>
        [Description("Line-graphics 9th-dot enable")]
        LineGraphicsEnable = 1 << 2,

        /// <summary>Bit 3 — blink enable: attribute bit 7 selects blink (set) or intense background (clear).</summary>
        [Description("Blink enable")]
        BlinkEnable = 1 << 3,

        /// <summary>Bit 5 — pixel-panning compatibility (freeze panning in the lower split-screen region).</summary>
        [Description("Pixel-panning compatibility")]
        PixelPanningCompatibility = 1 << 5,

        /// <summary>Bit 6 — 8-bit / 256-colour mode: the pixel byte indexes the DAC directly.</summary>
        [Description("8-bit (256-colour) mode")]
        EightBitColor = 1 << 6,

        /// <summary>Bit 7 — palette-select source for DAC index bits 4-5 (P5/P4 from AR14 vs the palette register).</summary>
        [Description("Palette bits 4-5 select")]
        PaletteSelect54 = 1 << 7,
    }

    /// <summary>
    /// Bit layout of the Miscellaneous Output register (write <c>0x3C2</c>, read <c>0x3CC</c>).
    /// </summary>
    [Flags]
    public enum VgaMiscOutputBits : byte
    {
        /// <summary>Bit 0 — I/O address select: 1 = colour CRTC at 0x3D4/0x3DA, 0 = mono CRTC at 0x3B4/0x3BA.</summary>
        [Description("I/O address select (1 = colour 0x3Dx, 0 = mono 0x3Bx)")]
        IoAddressSelect = 1 << 0,

        /// <summary>Bit 1 — RAM enable: allow CPU access to the display memory aperture.</summary>
        [Description("RAM enable")]
        RamEnable = 1 << 1,

        /// <summary>Bits 2-3 — clock select (dot-clock source for the pixel pipeline).</summary>
        [Description("Clock select")]
        ClockSelectMask = 0x0C,

        /// <summary>Bit 5 — odd/even page select for the 64 KB text aperture.</summary>
        [Description("Odd/even page select")]
        PageSelect = 1 << 5,

        /// <summary>Bit 6 — horizontal sync polarity.</summary>
        [Description("Horizontal sync polarity")]
        HSyncPolarity = 1 << 6,

        /// <summary>Bit 7 — vertical sync polarity.</summary>
        [Description("Vertical sync polarity")]
        VSyncPolarity = 1 << 7,
    }

    /// <summary>
    /// Bit layout of the Input Status 1 register (read <c>0x3DA</c> colour / <c>0x3BA</c> mono),
    /// the register the BIOS polls to synchronise to retrace.
    /// </summary>
    [Flags]
    public enum VgaInputStatus1Bits : byte
    {
        /// <summary>Bit 0 — display disabled (set during horizontal or vertical blanking).</summary>
        [Description("Display disabled (in blanking)")]
        DisplayDisabled = 1 << 0,

        /// <summary>Bit 3 — vertical retrace active.</summary>
        [Description("Vertical retrace active")]
        VerticalRetrace = 1 << 3,
    }

    /// <summary>
    /// Bit layout of the Input Status 0 register (read <c>0x3C2</c>).
    /// </summary>
    [Flags]
    public enum VgaInputStatus0Bits : byte
    {
        /// <summary>
        /// Bit 4 — switch sense: the output of the monitor-sense comparator on the red, green and blue lines.
        /// </summary>
        [Description("Switch sense: tells the start-up program which kind of display is attached")]
        SwitchSense = 1 << 4,

        /// <summary>
        /// CRT interrupt.
        /// </summary>
        [Description("CRT interrupt: a vertical retrace interrupt is waiting")]
        VerticalInterruptPending = 1 << 7,
    }

    /// <summary>
    /// The monitor plugged into the VGA connector, as the card's sense comparator sees it.
    /// </summary>
    /// <remarks>
    /// A monitor input ends each colour line it uses in 75 ohms. A line the monitor uses is
    /// therefore loaded at both ends and carries half the voltage of a line left open. The
    /// VGA BIOS tells the three cases apart through the sense bit in Input Status 0.
    /// </remarks>
    public enum VgaMonitorType
    {
        /// <summary>
        /// A colour monitor: red, green and blue are all ended in 75 ohms.
        /// </summary>
        Colour,

        /// <summary>
        /// A monochrome monitor: only green is ended in 75 ohms; red and blue are open.
        /// </summary>
        Monochrome,

        /// <summary>
        /// No monitor: all three lines are open.
        /// </summary>
        None,
    }
}
