//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Ibm.Video;

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// VGA frame renderer — turns the planar display memory plus the CRTC / Attribute
    /// / DAC register state into an ARGB framebuffer for the host.
    /// </summary>
    /// <remarks>
    /// Three families of mode are handled:
    ///  - Alphanumeric (text): character codes from plane 0, attributes from plane 1,
    ///    glyphs from plane 2 (the font the BIOS uploads), through the attribute
    ///    palette and the DAC. Hardware cursor and blink are honoured.
    ///  - Packed 256-colour (mode 13h): chain-4 bytes index the DAC directly, each pixel
    ///    two dots wide.
    ///  - Planar 16-colour (modes 0Dh/10h/12h): four plane bits form a 4-bit pixel that
    ///    passes through the attribute palette, the colour-select high bits, and the DAC.
    ///
    /// <para>Geometry is taken from the CRTC registers (horizontal/vertical display
    /// end, maximum scan line, offset, start address), so the renderer follows
    /// whatever standard mode the BIOS programmed, with light clamping only to avoid
    /// degenerate buffer sizes.</para>
    /// </remarks>
    public partial class IbmVgaCard
    {
        private const int MaxRenderWidth = 2048;
        private const int MaxRenderHeight = 1536;

        // ── Public — debug read of the text screen ───────────────────────────────────

        /// <summary>
        /// The character code the text screen shows at a row and column: the cell at the CRTC
        /// display start address (R0C/R0D) plus row times the row stride (R13 Offset, in
        /// words) plus the column, read from plane 0 — the same cell the text renderer draws.
        /// A program that scrolls by moving the start address (rather than copying the text
        /// up) leaves the visible rows away from the start of display memory, so reading
        /// 0xB8000 + (row * 80 + col) * 2 would show stale text. Changes nothing.
        /// </summary>
        /// <param name="row">Text row from the top of the screen, 0-based.</param>
        /// <param name="column">Text column, 0-based.</param>
        /// <returns>The character code in that cell.</returns>
        public byte PeekTextCharacter(int row, int column)
        {
            // An offset register of 0 gives no stride; the text renderer then steps one row
            // by the active column count, so the peek does the same to read the drawn cell.
            int stride = GetRowStride();
            if (stride < 1)
            {
                stride = GetActiveColumns();
            }
            uint cell = GetStartAddress() + (uint)(row * stride) + (uint)column;
            return ReadPlaneByte(0, ToMemoryAddress(cell));
        }

        // ── Private — default attribute palette ──────────────────────────────────────

        /// <summary>
        /// Seed the 16 internal attribute palette registers with an identity map and
        /// the plane-enable / colour-select defaults, so 16-colour and text output is
        /// sensible before the BIOS programs the Attribute Controller.
        /// </summary>
        private void InitDefaultAttributePalette()
        {
            for (int i = 0; i < 16; i++)
            {
                _attr[i] = (byte)i;
            }
            _attr[(int)VgaAttributeRegister.ModeControl] = 0;
            _attr[(int)VgaAttributeRegister.OverscanColor] = 0;
            _attr[(int)VgaAttributeRegister.ColorPlaneEnable] = 0x0F;
            _attr[(int)VgaAttributeRegister.HorizontalPixelPanning] = 0;
            _attr[(int)VgaAttributeRegister.ColorSelect] = 0;
        }

        /// <summary>
        /// Program the Sequencer, Graphics Controller, Attribute Controller and a
        /// default CRTC geometry for a CGA-compatible 80x25 colour-text mode.
        /// </summary>
        /// <remarks>
        /// Used by the <c>cgaCompatiblePowerUp</c> option. The decisive part is the
        /// memory configuration: map mask = planes 0/1, odd/even host addressing, and
        /// the B8000 aperture — so a BIOS that writes character/attribute pairs to
        /// B8000 (without ever touching the VGA-specific registers) lands them in
        /// plane 0 / plane 1 where the text renderer reads them. A real VGA BIOS, when
        /// present, simply reprograms these registers for whatever mode it sets.
        /// </remarks>
        private void ApplyCgaCompatibleTextState()
        {
            // Sequencer: planes 0+1 writable (plane 2 = font is protected from B8000
            // clears), extended memory, odd/even enabled, 8-dot characters (CGA width).
            _seq[(int)VgaSequencerRegister.ClockingMode] = (byte)VgaSequencerClockingBits.DotMode8;
            _seq[(int)VgaSequencerRegister.MapMask] = 0x03;
            _seq[(int)VgaSequencerRegister.MemoryMode] = (byte)VgaSequencerMemoryModeBits.ExtendedMemory;
            _seq[(int)VgaSequencerRegister.CharacterMapSelect] = 0x00;

            // Graphics Controller: alphanumeric, odd/even host addressing, B8000 aperture.
            _gfx[(int)VgaGraphicsRegister.Mode] = (byte)VgaGraphicsModeBits.OddEven;
            _gfx[(int)VgaGraphicsRegister.Miscellaneous] =
                (byte)(VgaGraphicsMiscBits.ChainOddEven | VgaGraphicsMiscBits.MemoryMapMask); // 0x0E = B8000
            _gfx[(int)VgaGraphicsRegister.BitMask] = 0xFF;

            // Attribute Controller: blink + line-graphics enabled, all planes, identity palette.
            _attr[(int)VgaAttributeRegister.ModeControl] =
                (byte)(VgaAttributeModeBits.BlinkEnable | VgaAttributeModeBits.LineGraphicsEnable);
            _attr[(int)VgaAttributeRegister.ColorPlaneEnable] = 0x0F;

            // CRTC: 80-column, 8-line CGA cell, 200-line display, 40-word pitch, underline
            // cursor. A BIOS that programs the 6845-compatible CRTC will overwrite these;
            // they are the fallback for a manual display before the BIOS runs.
            _crtc[(int)VgaCrtcRegister.HorizontalDisplayEnd] = 79;
            _crtc[(int)VgaCrtcRegister.MaximumScanLine] = 7;
            _crtc[(int)VgaCrtcRegister.VerticalDisplayEnd] = 199;
            _crtc[(int)VgaCrtcRegister.Overflow] = 0x00;
            _crtc[(int)VgaCrtcRegister.Offset] = 40;
            _crtc[(int)VgaCrtcRegister.CursorStart] = 6;
            _crtc[(int)VgaCrtcRegister.CursorEnd] = 7;

            // Real VGA has NO glyph ROM in the scan path — the font is ordinary data the
            // BIOS uploads into plane 2 (32-byte stride per glyph). A non-VGA system BIOS
            // (the 286 path) assumes a hardware CGA/MDA font ROM and uploads nothing, so we
            // pre-load plane 2 with the CP437 8x8 CGA font here, mimicking that ROM. A real
            // VGA BIOS (the 386 path) simply overwrites plane 2 with its own font.
            PreloadPlane2Font();
        }

        /// <summary>
        /// Load the CP437 8x8 CGA font into display-memory plane 2 (font bank 0), one
        /// scanline byte per row at the VGA's 32-byte-per-glyph stride.
        /// </summary>
        private void PreloadPlane2Font()
        {
            const int glyphStride = 32; // VGA font-bank stride (bytes per character)
            const int glyphRows = 8;    // CGA 8x8 cell height
            for (int ch = 0; ch < 256; ch++)
            {
                int dst = ch * glyphStride;
                int src = ch * glyphRows;
                for (int row = 0; row < glyphRows; row++)
                {
                    WritePlaneByte(2, (uint)(dst + row), IbmFonts.Cga8x8Font[src + row]);
                }
            }
        }

        // ── Private — capabilities + buffer ──────────────────────────────────────────

        /// <summary>
        /// The size of the active picture in dots and scan lines, from the CRT controller and the mode.
        /// </summary>
        /// <param name="width">
        /// The active dots per line.
        /// </param>
        /// <param name="height">
        /// The active scan lines.
        /// </param>
        private void GetPictureSize(out int width, out int height)
        {
            if (Is256ColorMode() || _graphicsMode)
            {
                width = GetActiveColumns() * 8;
                height = GetActivePixelHeight();
            }
            else
            {
                int charWidth = GetCharWidth();
                int charHeight = GetCharHeight();
                int rows = GetActivePixelHeight() / (charHeight > 0 ? charHeight : 1);
                if (rows < 1) rows = 1;
                width = GetActiveColumns() * charWidth;
                height = rows * charHeight;
            }
            if (width < 1) width = 1;
            if (height < 1) height = 1;
            if (width > MaxRenderWidth) width = MaxRenderWidth;
            if (height > MaxRenderHeight) height = MaxRenderHeight;
        }

        /// <summary>
        /// Recompute the advertised <see cref="DisplayCapabilities"/> (resolution,
        /// colour depth, mode string) from the current registers and resize the
        /// framebuffer to match.
        /// </summary>
        /// <returns>
        /// True when a chip built on this class draws the picture itself (an extended mode).
        /// </returns>
        private bool UpdateCapabilities()
        {
            if (TryGetExtendedPicture(out int extWidth, out int extHeight, out int extDepth, out string extMode))
            {
                if (extWidth < 1) extWidth = 1;
                if (extHeight < 1) extHeight = 1;
                if (extWidth > MaxRenderWidth) extWidth = MaxRenderWidth;
                if (extHeight > MaxRenderHeight) extHeight = MaxRenderHeight;
                _capabilities.Width = extWidth;
                _capabilities.Height = extHeight;
                _capabilities.ColorDepth = extDepth;
                _capabilities.VideoMode = extMode;
                _displayStats.VideoMode = extMode;
                _capabilities.XFactor = 1;
                _capabilities.YFactor = extHeight <= 300 ? 2 : 1;
                EnsureBuffer(extWidth, extHeight);
                return true;
            }

            GetPictureSize(out int width, out int height);
            int depth = Is256ColorMode() ? 8 : 4;
            string mode;
            if (Is256ColorMode())
            {
                mode = $"VGA {width}x{height}x256";
            }
            else if (_graphicsMode)
            {
                mode = $"VGA {width}x{height}x16 planar";
            }
            else
            {
                int charWidth = GetCharWidth();
                int charHeight = GetCharHeight();
                mode = $"VGA {width / charWidth}x{height / (charHeight > 0 ? charHeight : 1)} text";
            }

            _capabilities.Width = width;
            _capabilities.Height = height;
            _capabilities.ColorDepth = depth;
            _capabilities.VideoMode = mode;
            _displayStats.VideoMode = mode;

            // Aspect correction: a low-line mode (CGA-style 200-line text/graphics) is
            // displayed on a 4:3 monitor with each scan line doubled. Report YFactor = 2
            // so the host stretches it vertically; full-height VGA modes (350/400/480
            // lines) are already proportioned, so YFactor = 1.
            _capabilities.XFactor = 1;
            _capabilities.YFactor = height <= 300 ? 2 : 1;

            EnsureBuffer(width, height);
            return false;
        }

        private void EnsureBuffer(int width, int height)
        {
            int required = width * height;
            if (required <= 0)
            {
                required = 1;
            }
            if (_displayBuffer == null || _displayBuffer.Length != required)
            {
                _displayBuffer = new uint[required];
            }
        }

        // ── Private — geometry helpers (from CRTC registers) ─────────────────────────

        private int GetActiveColumns()
        {
            int columns = _crtc[(int)VgaCrtcRegister.HorizontalDisplayEnd] + 1;
            // Treat an unprogrammed CRTC as standard 80-column.
            if (columns < 2)
            {
                return 80;
            }

            // A row cannot display more characters than the CRTC advances per scan line
            // (the offset register). The VGA CRTC's Horizontal-Display-End is an END INDEX
            // (+1), but a 6845-era BIOS (the 286 path) programs it as a COUNT, leaving it
            // one too high; without this clamp the extra column reads the next row's first
            // character and the screen appears shifted/wrapped by one column.
            int stride = GetRowStride();
            if (stride >= 1 && columns > stride)
            {
                columns = stride;
            }
            return columns;
        }

        private int GetCharWidth()
        {
            // Sequencer clocking-mode bit 0: set = 8 dots, clear = 9 dots.
            return (_seq[(int)VgaSequencerRegister.ClockingMode] & (byte)VgaSequencerClockingBits.DotMode8) != 0 ? 8 : 9;
        }

        private int GetCharHeight()
        {
            int raw = _crtc[(int)VgaCrtcRegister.MaximumScanLine] & 0x1F;
            // An unprogrammed CRTC (raw 0) is treated as the standard 16-line text cell;
            // a real text mode always programs this register.
            return raw == 0 ? 16 : raw + 1;
        }

        /// <summary>
        /// The active picture height in scan lines: the CRT controller's Vertical Display End
        /// (R12 with its overflow bits 8 and 9 in R07) plus one; 400 while it is unprogrammed.
        /// </summary>
        /// <returns>
        /// The number of active scan lines.
        /// </returns>
        protected int GetActivePixelHeight()
        {
            byte overflow = _crtc[(int)VgaCrtcRegister.Overflow];
            int vde = _crtc[(int)VgaCrtcRegister.VerticalDisplayEnd];
            vde |= (overflow & 0x02) != 0 ? 0x100 : 0;
            vde |= (overflow & 0x40) != 0 ? 0x200 : 0;
            vde += 1;
            // Unprogrammed CRTC -> standard 400-line text height.
            return vde < 2 ? 400 : vde;
        }

        /// <summary>
        /// The display-memory address the CRT controller puts out for a value of its memory
        /// address counter (MA): the byte, word or doubleword addressing of CR17 bit 6 and
        /// CR14 bit 6.
        /// </summary>
        /// <remarks>
        /// <para>IBM, CRT Mode Control bit 6 (as quoted by FreeVGA): "When this bit is set to
        /// 0, the word mode is selected. The word mode shifts the memory-address counter bits
        /// to the left by one bit; the most-significant bit of the counter appears on the
        /// least-significant bit of the memory address outputs." Bit 5, Address Wrap Select,
        /// "selects the memory-address bit, bit MA 13 or MA 15, that appears on the output pin
        /// MA 0, in the word address mode ... When set to 1, this bit selects MA 15." The text
        /// modes use word mode, so text cell n is read at plane offset 2n, where odd/even host
        /// writes put it (see OddEvenPlaneAddress).</para>
        /// <para>Doubleword mode (CR14 bit 6): "the addressing is shifted by two bits". Which
        /// counter bits then appear on memory address bits 0 and 1 is not stated in that text;
        /// they are taken as 0 here, see Nuget/BUGS.md, "VGA chip: CR17 address substitution
        /// and rotation". The 256-colour path reads chain-4 memory in its own packed layout and
        /// does not come here.</para>
        /// </remarks>
        /// <param name="ma">
        /// The memory address counter value.
        /// </param>
        /// <returns>
        /// The plane cell offset.
        /// </returns>
        private uint ToMemoryAddress(uint ma)
        {
            byte cr17 = _crtc[(int)VgaCrtcRegister.ModeControl];
            if ((_crtc[(int)VgaCrtcRegister.UnderlineLocation] & 0x40) != 0)
            {
                return (ma << 2) & _cellMask;
            }
            if ((cr17 & 0x40) == 0)
            {
                int wrapBit = (cr17 & 0x20) != 0 ? 15 : 13;
                return ((ma << 1) | ((ma >> wrapBit) & 1)) & _cellMask;
            }
            return ma & _cellMask;
        }

        /// <summary>
        /// The CRT controller's display start address (R0C/R0D), in the units the display
        /// address counter counts.
        /// </summary>
        /// <remarks>
        /// A chip built on this class with more start-address bits adds them here.
        /// </remarks>
        /// <returns>
        /// The start address.
        /// </returns>
        protected virtual uint GetStartAddress()
        {
            return (uint)((_crtc[(int)VgaCrtcRegister.StartAddressHigh] << 8) | _crtc[(int)VgaCrtcRegister.StartAddressLow]);
        }

        /// <summary>
        /// How far the display address moves from one character row (or one graphics line) to
        /// the next: the CRT controller's Offset register (R13) times two, 0 when it is 0.
        /// </summary>
        /// <remarks>
        /// A chip built on this class with a wider Offset register adds its bits here.
        /// </remarks>
        /// <returns>
        /// The row stride in display-address units.
        /// </returns>
        protected virtual int GetRowStride()
        {
            int offset = _crtc[(int)VgaCrtcRegister.Offset];
            return offset < 1 ? 0 : offset * 2;
        }

        private bool Is256ColorMode()
        {
            return (_attr[(int)VgaAttributeRegister.ModeControl] & (byte)VgaAttributeModeBits.EightBitColor) != 0;
        }

        // ── Private — render dispatch ────────────────────────────────────────────────

        private void RenderFrame()
        {
            bool extended = UpdateCapabilities();
            uint[]? buffer = _displayBuffer;
            if (buffer == null)
            {
                return;
            }

            if (extended)
            {
                RenderExtendedPicture(buffer, _capabilities.Width, _capabilities.Height);
            }
            else if (Is256ColorMode())
            {
                RenderPacked256(buffer);
            }
            else if (_graphicsMode)
            {
                RenderPlanar16(buffer);
            }
            else
            {
                RenderText(buffer);
            }
            RenderOverlay(buffer, _capabilities.Width, _capabilities.Height);
        }

        // ── Private — text rendering ─────────────────────────────────────────────────

        private void RenderText(uint[] buffer)
        {
            int charWidth = GetCharWidth();
            int charHeight = GetCharHeight();
            int columns = GetActiveColumns();
            int screenWidth = _capabilities.Width;
            int screenHeight = _capabilities.Height;
            int rows = charHeight > 0 ? screenHeight / charHeight : 0;
            if (rows < 1) rows = 1;

            int stride = GetRowStride();
            if (stride < 1) stride = columns;
            uint startCell = GetStartAddress();

            // Two font banks: attribute bit 3 picks map A (set) or map B (clear). With the
            // common SR3 = 0 both resolve to bank 0, so this is a no-op until a program
            // configures dual fonts (512-character text).
            uint fontBankA = GetFontBankOffset(charMapA: true);
            uint fontBankB = GetFontBankOffset(charMapA: false);

            byte attrMode = _attr[(int)VgaAttributeRegister.ModeControl];
            bool blinkEnable = (attrMode & (byte)VgaAttributeModeBits.BlinkEnable) != 0;
            bool lineGraphics = (attrMode & (byte)VgaAttributeModeBits.LineGraphicsEnable) != 0;

            // Blink + cursor phase derived from the frame counter.
            long frame = _displayStats.FrameCount;
            bool blinkOn = (frame & 0x10) != 0;
            // The hardware cursor blinks on its own counter, at roughly twice the
            // character-blink rate — use a different phase bit so they are independent.
            bool cursorOn = (frame & 0x08) != 0;
            int underlineRow = _crtc[(int)VgaCrtcRegister.UnderlineLocation] & 0x1F;

            int cursorStart = _crtc[(int)VgaCrtcRegister.CursorStart] & 0x1F;
            int cursorEnd = _crtc[(int)VgaCrtcRegister.CursorEnd] & 0x1F;
            bool cursorDisabled = (_crtc[(int)VgaCrtcRegister.CursorStart] & 0x20) != 0;
            uint cursorCell = (uint)((_crtc[(int)VgaCrtcRegister.CursorLocationHigh] << 8) | _crtc[(int)VgaCrtcRegister.CursorLocationLow]);

            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    // cell is the CRT controller's address counter (MA); the cursor is
                    // compared with the counter, the memory is read at the rotated address.
                    uint cell = (startCell + (uint)(row * stride) + (uint)col) & _cellMask;
                    uint memory = ToMemoryAddress(cell);
                    byte ch = ReadPlaneByte(0, memory);
                    byte attr = ReadPlaneByte(1, memory);

                    int fgIndex = attr & 0x0F;
                    int bgIndex = blinkEnable ? (attr >> 4) & 0x07 : (attr >> 4) & 0x0F;
                    bool blinkBit = blinkEnable && (attr & 0x80) != 0;

                    uint fg = ResolveAttributeColor(fgIndex);
                    uint bg = ResolveAttributeColor(bgIndex);

                    // A blinking character shows its background during the off phase.
                    bool drawForeground = !(blinkBit && !blinkOn);

                    bool isCursorCell = !cursorDisabled && cursorOn && cell == (cursorCell & _cellMask);

                    // Attribute bit 3 selects the per-character font map (A when set).
                    uint fontBank = (attr & 0x08) != 0 ? fontBankA : fontBankB;

                    for (int y = 0; y < charHeight; y++)
                    {
                        byte glyph = ReadPlaneByte(2, (fontBank + (uint)(ch * 32) + (uint)y) & PlaneAddrMask);
                        int screenY = row * charHeight + y;
                        if (screenY >= screenHeight)
                        {
                            break;
                        }

                        bool inCursorRange = isCursorCell && y >= cursorStart && y <= cursorEnd;

                        // Monochrome-emulation underline: attribute 0x01 (mono underline)
                        // forces the whole glyph row to foreground at the underline scan line.
                        bool underlineRowOn = (attr & 0x77) == 0x01 && y == underlineRow;

                        for (int x = 0; x < charWidth; x++)
                        {
                            int screenX = col * charWidth + x;
                            if (screenX >= screenWidth)
                            {
                                break;
                            }

                            bool pixelOn = drawForeground && GlyphDotOn(glyph, x, ch, lineGraphics);

                            if (inCursorRange || underlineRowOn)
                            {
                                pixelOn = true;
                            }

                            buffer[screenY * screenWidth + screenX] = pixelOn ? fg : bg;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Resolve a font-bank byte offset within plane 2 from the Sequencer
        /// character-map-select register (SR3).
        /// </summary>
        /// <param name="charMapA">
        /// True for character map A (SR3 bits 3-2 + bit 5), false for character map B
        /// (SR3 bits 1-0 + bit 4). Attribute bit 3 chooses between them per character.
        /// </param>
        /// <returns>
        /// The byte offset of the selected 8 KB font bank inside plane 2.
        /// </returns>
        private uint GetFontBankOffset(bool charMapA)
        {
            byte sr3 = _seq[(int)VgaSequencerRegister.CharacterMapSelect];
            int sel;
            if (charMapA)
            {
                sel = (sr3 & 0x0C) >> 2;
                sel |= (sr3 & 0x20) != 0 ? 0x04 : 0x00;
            }
            else
            {
                sel = sr3 & 0x03;
                sel |= (sr3 & 0x10) != 0 ? 0x04 : 0x00;
            }
            // The 3-bit bank number maps to byte offsets with a 0x2000 stride in the
            // scrambled VGA order.
            return (uint)((sel & 0x03) * 0x4000 + ((sel & 0x04) != 0 ? 0x2000 : 0));
        }

        // ── Private — packed 256-colour rendering (mode 13h) ─────────────────────────

        // The frame is the dot and scan-line grid the CRT controller sends to the monitor, as
        // for the other modes: (Horizontal Display End + 1) x 8 dots by Vertical Display End
        // + 1 lines. In this mode the attribute controller clocks a pixel out on every other
        // dot clock (Cirrus CL-GD542X Technical Reference Manual, January 1994, 8.3 AR10 bit
        // 6, "pixels are clocked on every other clock cycle ... This is used with mode 13"),
        // so each pixel is two dots wide: mode 13h's 80 character clocks give 640 dots and 320
        // pixels. Which memory row a scan line shows comes from GetGraphicsRowAddress (CR09).
        // Chain-4 puts pixel p of a row in plane p & 3 at cell p >> 2 from the row's address.
        private void RenderPacked256(uint[] buffer)
        {
            int width = _capabilities.Width;
            int height = _capabilities.Height;
            int pixels = width >> 1;

            int stride = GetRowStride();
            // An unprogrammed Offset register: rows follow each other with no gap.
            if (stride < 1) stride = pixels >> 2;
            if (stride < 1) stride = 1;

            uint start = GetStartAddress();

            for (int y = 0; y < height; y++)
            {
                int rowBase = y * width;
                uint rowAddress = GetGraphicsRowAddress(y, start, stride);
                for (int p = 0; p < pixels; p++)
                {
                    byte pixel = ReadPlaneByte(p & 3, rowAddress + (uint)(p >> 2));
                    uint argb = _dacArgb[pixel & _dacPelMask];
                    int dot = rowBase + (p << 1);
                    buffer[dot] = argb;
                    buffer[dot + 1] = argb;
                }
            }
        }

        /// <summary>
        /// The display address of the memory row that a graphics scan line shows.
        /// </summary>
        /// <remarks>
        /// <para>Cirrus CL-GD542X Technical Reference Manual, January 1994, 6.11 CR9: bit 7
        /// "CRTC Scan Double: If this bit is programmed to a '1', every scanline is displayed
        /// twice in succession", and bits 4-0 are the character cell height in scan lines
        /// minus one. The CRT controller moves its display address on by the Offset register
        /// once per character row, in graphics modes as in text, so a cell height of two
        /// shows each memory row on two scan lines: that is how mode 13h (CR09 = 41h) shows
        /// 200 rows on 400 lines, and mode 0Dh (CR09 = C0h) does the same with Scan
        /// Double.</para>
        /// <para>NOT MODELLED here: CR17 bits 0 and 1, which put row scan counter bits 0 and 1
        /// on display address bits 13 and 14 (the CGA-compatible modes 4, 5 and 6), and the
        /// word and doubleword address rotation of CR17 bit 6 and CR14 bit 6; see
        /// Nuget/BUGS.md, "VGA chip: CR17 address substitution and rotation".</para>
        /// </remarks>
        /// <param name="scanLine">
        /// The scan line, from 0 at the top of the picture.
        /// </param>
        /// <param name="start">
        /// The display start address (CR0C/CR0D).
        /// </param>
        /// <param name="stride">
        /// How far the display address moves from one row to the next.
        /// </param>
        /// <returns>
        /// The display address of the first character clock of that scan line.
        /// </returns>
        private uint GetGraphicsRowAddress(int scanLine, uint start, int stride)
        {
            byte cr09 = _crtc[(int)VgaCrtcRegister.MaximumScanLine];
            int line = (cr09 & 0x80) != 0 ? scanLine >> 1 : scanLine;
            int cellHeight = (cr09 & 0x1F) + 1;
            return start + (uint)(line / cellHeight * stride);
        }

        // ── Private — planar 16-colour rendering (modes 10h/12h) ─────────────────────

        private void RenderPlanar16(uint[] buffer)
        {
            int width = _capabilities.Width;
            int height = _capabilities.Height;
            int bytesPerLine = width / 8;

            int stride = GetRowStride();
            if (stride < 1) stride = bytesPerLine;

            uint startCell = GetStartAddress();
            int planeEnable = _attr[(int)VgaAttributeRegister.ColorPlaneEnable] & 0x0F;

            for (int y = 0; y < height; y++)
            {
                int rowBase = y * width;
                uint lineCell = GetGraphicsRowAddress(y, startCell, stride);
                for (int byteCol = 0; byteCol < bytesPerLine; byteCol++)
                {
                    uint cell = ToMemoryAddress(lineCell + (uint)byteCol);
                    byte p0 = ReadPlaneByte(0, cell);
                    byte p1 = ReadPlaneByte(1, cell);
                    byte p2 = ReadPlaneByte(2, cell);
                    byte p3 = ReadPlaneByte(3, cell);

                    for (int bit = 0; bit < 8; bit++)
                    {
                        int mask = 0x80 >> bit;
                        int pixel = 0;
                        if ((p0 & mask) != 0) pixel |= 0x01;
                        if ((p1 & mask) != 0) pixel |= 0x02;
                        if ((p2 & mask) != 0) pixel |= 0x04;
                        if ((p3 & mask) != 0) pixel |= 0x08;

                        int screenX = byteCol * 8 + bit;
                        if (screenX >= width)
                        {
                            break;
                        }
                        buffer[rowBase + screenX] = ResolveAttributeColor(pixel & planeEnable);
                    }
                }
            }
        }

        // ── Private — attribute palette + colour-select to DAC ───────────────────────

        /// <summary>
        /// Map a 4-bit pixel value through the internal attribute palette, fold in the
        /// colour-select high bits, and resolve the final DAC entry to ARGB.
        /// </summary>
        /// <param name="pixelValue">
        /// The 4-bit pixel value (palette register index).
        /// </param>
        /// <returns>
        /// The ARGB colour for the pixel.
        /// </returns>
        private uint ResolveAttributeColor(int pixelValue)
        {
            return _dacArgb[(ResolveAttributeIndex(pixelValue) & _dacPelMask) & 0xFF];
        }

        /// <summary>
        /// Map a 4-bit pixel value through the internal attribute palette and the colour-select
        /// bits to the DAC entry it addresses, before the PEL mask.
        /// </summary>
        /// <param name="pixelValue">
        /// The 4-bit pixel value (palette register index).
        /// </param>
        /// <returns>
        /// The 8-bit DAC index.
        /// </returns>
        private int ResolveAttributeIndex(int pixelValue)
        {
            int p = _attr[pixelValue & 0x0F] & 0x3F;
            byte colorSelect = _attr[(int)VgaAttributeRegister.ColorSelect];
            bool select54 = (_attr[(int)VgaAttributeRegister.ModeControl] & (byte)VgaAttributeModeBits.PaletteSelect54) != 0;

            int dacIndex;
            if (select54)
            {
                // DAC bits 0-3 from the palette register, bits 4-5 from colour-select 0-1.
                dacIndex = (p & 0x0F) | ((colorSelect & 0x03) << 4);
            }
            else
            {
                dacIndex = p & 0x3F;
            }
            // DAC bits 6-7 always come from colour-select bits 2-3.
            dacIndex |= (colorSelect & 0x0C) << 4;

            return dacIndex;
        }

        /// <summary>
        /// Whether one dot of a character cell row is lit by the glyph.
        /// </summary>
        /// <param name="glyph">
        /// The font byte for this scan line of the character.
        /// </param>
        /// <param name="x">
        /// The dot within the cell, 0 to 8.
        /// </param>
        /// <param name="ch">
        /// The character code.
        /// </param>
        /// <param name="lineGraphics">
        /// Whether the attribute controller's line-graphics bit is set.
        /// </param>
        /// <returns>
        /// True when the dot shows the foreground.
        /// </returns>
        private static bool GlyphDotOn(byte glyph, int x, byte ch, bool lineGraphics)
        {
            if (x < 8)
            {
                return (glyph & (0x80 >> x)) != 0;
            }
            // 9th dot: replicate bit 0 for the line-drawing glyphs 0xC0-0xDF when
            // line-graphics is enabled, otherwise blank.
            return lineGraphics && ch >= 0xC0 && ch <= 0xDF && (glyph & 0x01) != 0;
        }

        // ── Private — the dot under the beam (for the monitor-sense comparator) ─────

        /// <summary>
        /// The DAC index the card is sending to the monitor at the current raster position, after the PEL mask.
        /// </summary>
        /// <remarks>
        /// <para>The sense comparator looks at the live colour lines, so it sees whatever dot the
        /// beam is on. The beam position comes from the card's raster counter, which is a fixed
        /// 525-line, 100-tick frame and not the CRT controller's own timing (a BUGS.md row). The
        /// line and the dot are scaled from that counter onto the active picture.</para>
        /// <para>The VGA BIOS clears the PEL mask before it tests the sense bit, so every dot
        /// then addresses DAC entry 0 and the dot under the beam does not change the answer.</para>
        /// </remarks>
        /// <returns>
        /// The DAC entry on the colour lines.
        /// </returns>
        private int DacIndexAtBeam()
        {
            if (_dacPelMask == 0)
            {
                return 0;
            }
            GetPictureSize(out int width, out int height);
            int activeLines = _ticksPerLine > 0 ? _vretraceStartTick / _ticksPerLine : 0;
            if (activeLines < 1 || _activeTicksPerLine < 1)
            {
                return 0;
            }
            int line = _frameTick / _ticksPerLine;
            int lineTick = _frameTick % _ticksPerLine;
            int y = line * height / activeLines;
            int x = lineTick * width / _activeTicksPerLine;
            if (y >= height) y = height - 1;
            if (x >= width) x = width - 1;

            return DacIndexAt(x, y) & _dacPelMask;
        }

        /// <summary>
        /// The DAC entry one dot of the VGA's own pictures (text, 16-colour and 256-colour)
        /// addresses, before the PEL mask: the "display data" the DAC is sent for that dot.
        /// </summary>
        /// <remarks>
        /// Decided the same way as the renderers. A chip built on this class uses it for
        /// something drawn over the picture that depends on the dot under it (a hardware mouse
        /// pointer that inverts the display data).
        /// </remarks>
        /// <param name="x">
        /// The dot column of the picture.
        /// </param>
        /// <param name="y">
        /// The line of the picture.
        /// </param>
        /// <returns>
        /// The 8-bit DAC index.
        /// </returns>
        protected int DacIndexAt(int x, int y)
        {
            GetPictureSize(out int width, out _);
            int index;
            if (Is256ColorMode())
            {
                int stride = GetRowStride();
                int pitch = stride > 0 ? stride * 4 : width;
                uint off = GetStartAddress() * 4 + (uint)(y * pitch) + (uint)x;
                index = ReadPlaneByte((int)(off & 3), off >> 2);
            }
            else if (_graphicsMode)
            {
                int stride = GetRowStride();
                if (stride < 1) stride = width / 8;
                uint cell = ToMemoryAddress(GetStartAddress() + (uint)(y * stride) + (uint)(x / 8));
                int mask = 0x80 >> (x & 7);
                int pixel = 0;
                if ((ReadPlaneByte(0, cell) & mask) != 0) pixel |= 0x01;
                if ((ReadPlaneByte(1, cell) & mask) != 0) pixel |= 0x02;
                if ((ReadPlaneByte(2, cell) & mask) != 0) pixel |= 0x04;
                if ((ReadPlaneByte(3, cell) & mask) != 0) pixel |= 0x08;
                index = ResolveAttributeIndex(pixel & _attr[(int)VgaAttributeRegister.ColorPlaneEnable] & 0x0F);
            }
            else
            {
                index = TextDacIndexAt(x, y);
            }
            return index;
        }

        /// <summary>
        /// The DAC index of one dot of the text screen, before the PEL mask.
        /// </summary>
        /// <param name="x">
        /// The dot column on the screen.
        /// </param>
        /// <param name="y">
        /// The scan line on the screen.
        /// </param>
        /// <returns>
        /// The DAC entry that dot shows, decided the same way as the text renderer.
        /// </returns>
        private int TextDacIndexAt(int x, int y)
        {
            int charWidth = GetCharWidth();
            int charHeight = GetCharHeight();
            int stride = GetRowStride();
            if (stride < 1) stride = GetActiveColumns();
            int row = y / charHeight;
            int dotX = x % charWidth;
            int dotY = y % charHeight;
            uint cell = (GetStartAddress() + (uint)(row * stride) + (uint)(x / charWidth)) & _cellMask;
            uint memory = ToMemoryAddress(cell);
            byte ch = ReadPlaneByte(0, memory);
            byte attr = ReadPlaneByte(1, memory);

            byte attrMode = _attr[(int)VgaAttributeRegister.ModeControl];
            bool blinkEnable = (attrMode & (byte)VgaAttributeModeBits.BlinkEnable) != 0;
            bool lineGraphics = (attrMode & (byte)VgaAttributeModeBits.LineGraphicsEnable) != 0;
            long frame = _displayStats.FrameCount;
            bool blinkOn = (frame & 0x10) != 0;
            bool cursorOn = (frame & 0x08) != 0;

            int fgIndex = attr & 0x0F;
            int bgIndex = blinkEnable ? (attr >> 4) & 0x07 : (attr >> 4) & 0x0F;
            bool drawForeground = !(blinkEnable && (attr & 0x80) != 0 && !blinkOn);

            uint fontBank = GetFontBankOffset(charMapA: (attr & 0x08) != 0);
            byte glyph = ReadPlaneByte(2, (fontBank + (uint)(ch * 32) + (uint)dotY) & PlaneAddrMask);
            bool pixelOn = drawForeground && GlyphDotOn(glyph, dotX, ch, lineGraphics);

            int cursorStart = _crtc[(int)VgaCrtcRegister.CursorStart] & 0x1F;
            int cursorEnd = _crtc[(int)VgaCrtcRegister.CursorEnd] & 0x1F;
            bool cursorDisabled = (_crtc[(int)VgaCrtcRegister.CursorStart] & 0x20) != 0;
            uint cursorCell = (uint)((_crtc[(int)VgaCrtcRegister.CursorLocationHigh] << 8) | _crtc[(int)VgaCrtcRegister.CursorLocationLow]);
            if (!cursorDisabled && cursorOn && cell == (cursorCell & _cellMask) && dotY >= cursorStart && dotY <= cursorEnd)
            {
                pixelOn = true;
            }
            int underlineRow = _crtc[(int)VgaCrtcRegister.UnderlineLocation] & 0x1F;
            if ((attr & 0x77) == 0x01 && dotY == underlineRow)
            {
                pixelOn = true;
            }
            return ResolveAttributeIndex(pixelOn ? fgIndex : bgIndex);
        }
    }
}
