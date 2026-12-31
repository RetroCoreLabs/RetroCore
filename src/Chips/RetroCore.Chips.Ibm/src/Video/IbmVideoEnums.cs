//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ibm.Video
{
    /// <summary>
    /// Raised when the video card fetches a display byte from system video RAM.
    /// The machine routes this to its bus — the card has no address bus of its own.
    /// </summary>
    /// <param name="address">20-bit physical address the card wants to read (e.g. 0xB0000 + offset).</param>
    /// <param name="value">Byte the subscriber places on the bus; 0 when nothing is mapped.</param>
    public delegate void VideoMemoryReadHandler(uint address, out byte value);

    /// <summary>
    /// Which IBM PC display adapter an <see cref="IbmPcVideoCard"/> emulates.
    /// </summary>
    public enum PcVideoAdapter
    {
        /// <summary>Monochrome Display Adapter — I/O 0x3B0-0x3BF, video RAM at 0xB0000, 80×25 green text.</summary>
        Mda,

        /// <summary>Colour Graphics Adapter — I/O 0x3D0-0x3DF, video RAM at 0xB8000, text + 320×200 / 640×200 graphics.</summary>
        Cga,
    }

    /// <summary>
    /// I/O registers of the MDA / CGA card, as offsets from the card's base port
    /// (0x3B0 for MDA, 0x3D0 for CGA).
    /// </summary>
    /// <remarks>
    /// Offsets 0x4 / 0x5 are the MC6845 address / data window — the card forwards
    /// them to its owned <see cref="IbmPcVideoCard.Crtc"/>. They are exposed as flat
    /// port offsets (which is exactly how the CPU reaches them via IN/OUT), not as
    /// the CRTC's 18 internal R-registers; browse the CRTC chip itself for those.
    /// </remarks>
    public enum IbmVideoRegister
    {
        /// <summary>CRTC address register (0x3B4 / 0x3D4) — selects which internal 6845 register the data port accesses.</summary>
        [Description("CRTC address register: the 6845 register selected, 0 to 17 (write only on the real card)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcIndex = 0x04,

        /// <summary>CRTC data register (0x3B5 / 0x3D5) — reads/writes the selected 6845 register. Reading R16/R17 clears the light-pen latch.</summary>
        [Description("CRTC data register: the selected 6845 register; reading the light pen registers clears the light pen flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CrtcData = 0x05,

        /// <summary>Mode control register (0x3B8 / 0x3D8) — text/graphics select, video enable, blink.</summary>
        [Description("Mode control: text or graphics, resolution, video on, blink; the monochrome adapter uses only bits 0, 3 and 5")]
        [ChipRegisterBits(typeof(VideoModeBits), Access = RegisterAccess.ReadWrite)]
        ModeControl = 0x08,

        /// <summary>Colour-select register (0x3D9, CGA only) — border/background colour, palette and intensity.</summary>
        [Description("Colour select: border and background colour, palette; not present on the monochrome adapter")]
        [ChipRegisterBits(typeof(VideoColorSelectBits), Access = RegisterAccess.ReadWrite)]
        ColorSelect = 0x09,

        /// <summary>Status register (0x3BA / 0x3DA) — display-enable / retrace bits the BIOS polls.</summary>
        [Description("Status: display enable and vertical sync; on the monochrome adapter bit 0 is the horizontal drive and bit 3 the video signal")]
        [ChipRegisterBits(typeof(VideoStatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 0x0A,
    }

    /// <summary>
    /// Bit layout of the mode control register (0x3B8 MDA / 0x3D8 CGA). The CGA
    /// definitions are a superset; on MDA only bits 0, 3 and 5 are meaningful.
    /// </summary>
    [Flags]
    public enum VideoModeBits : byte
    {
        /// <summary>Bit 0 — CGA: 80-column text (vs 40-column); MDA: high-resolution.</summary>
        [Description("CGA 80-column text / MDA high-resolution")]
        HighResText = 1 << 0,

        /// <summary>Bit 1 — graphics mode (vs text mode).</summary>
        [Description("Graphics mode select (1 = graphics, 0 = text)")]
        GraphicsMode = 1 << 1,

        /// <summary>Bit 2 — monochrome / black-and-white output.</summary>
        [Description("Monochrome (black-and-white) output")]
        Monochrome = 1 << 2,

        /// <summary>Bit 3 — video signal enable (0 blanks the screen).</summary>
        [Description("Video enable (0 = screen blanked)")]
        VideoEnable = 1 << 3,

        /// <summary>Bit 4 — CGA 640×200 high-resolution graphics.</summary>
        [Description("CGA 640x200 high-resolution graphics")]
        HighResGraphics = 1 << 4,

        /// <summary>Bit 5 — blink enable for the attribute high bit (vs intense background).</summary>
        [Description("Blink enable (attribute bit 7 = blink rather than intense background)")]
        BlinkEnable = 1 << 5,
    }

    /// <summary>
    /// Bit layout of the CGA colour-select register (0x3D9).
    /// </summary>
    [Flags]
    public enum VideoColorSelectBits : byte
    {
        /// <summary>Bits 0-3 — border (text) / background (graphics) colour, 0-15.</summary>
        [Description("Border / background colour (bits 0-3)")]
        BackgroundColor = 0x0F,

        /// <summary>Bit 4 — intensify the background / select the bright palette.</summary>
        [Description("Intensified background / bright palette")]
        IntenseBackground = 1 << 4,

        /// <summary>Bit 5 — 320×200 palette select (0 = green/red/brown, 1 = cyan/magenta/white).</summary>
        [Description("320x200 palette select (0 = green/red/brown, 1 = cyan/magenta/white)")]
        PaletteSelect = 1 << 5,
    }

    /// <summary>
    /// Bit layout of the status register (0x3BA MDA / 0x3DA CGA) the BIOS polls
    /// during retrace-synchronised screen updates.
    /// </summary>
    [Flags]
    public enum VideoStatusBits : byte
    {
        /// <summary>Bit 0 — set while the display is in retrace / blanking (safe to access video RAM without snow).</summary>
        [Description("No picture is being drawn: the display memory can be used without disturbing the screen")]
        RetraceOrBlanking = 1 << 0,

        /// <summary>Bit 3 — set while the vertical retrace (VSYNC) is active.</summary>
        [Description("Vertical sync is active")]
        VerticalRetrace = 1 << 3,

        /// <summary>Bit 5 — set while outside the vertical display window (VBLANK).</summary>
        [Description("Outside the lines that show a picture; not documented by IBM, which lists bits 4 to 7 as unused")]
        VerticalBlank = 1 << 5,

        /// <summary>
        /// Light pen trigger.
        /// </summary>
        [Description("Light pen trigger: a light pen pulse has been latched")]
        LightPenTrigger = 1 << 1,

        /// <summary>
        /// Light pen switch.
        /// </summary>
        [Description("Light pen switch: 0 = pressed")]
        LightPenSwitchOff = 1 << 2,
    }
}
