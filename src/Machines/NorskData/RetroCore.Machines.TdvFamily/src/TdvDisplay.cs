//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.TexasInstruments;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The TDV-2215 character display: 2 KB character RAM (U51) and 2 KB attribute RAM (U52) as the
    /// CPU sees them through the 0x6000 window, the U63 character generator ROM, the U55 attribute
    /// lookup PROM, and the pixel rendering the TMS9927 timing selects.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout</b></para>
    /// The CPU writes rows at a stride of 0x100 (row r, column c is at 0x6000 + r x 0x100 + c), so the
    /// RAMs are addressed with 13 bits here, as the legacy machine did. One character cell is 8 dots
    /// wide and <see cref="Tms9927.ScansPerDataRow"/> scan lines high; the generator ROM is addressed
    /// with the character code in A4-A11 and the scan line in A0-A3 (RS0-RS3 from the VTC). On the
    /// real board a cell is 9 dots wide (20.2608 MHz / 9 / 112 / 402 = 50.00 Hz); the ninth, blank,
    /// dot is not drawn.
    /// <para><b>Kept from the legacy renderer, on purpose</b></para>
    ///  - The VTC's first displayed row (its up-scroll command) selects which RAM row is the top of
    ///    the screen: screen row y shows RAM row (y + first) mod data rows per frame. The firmware
    ///    scrolls by rotating rows this way (its routine at 0x0685 maps rows mod 25), so ignoring the
    ///    start row draws every row in the wrong place once the host has scrolled.
    /// <para><b>The attribute generator: U55</b></para>
    /// What a cell looks like on any scan line is a lookup in the 512 x 4 attribute PROM U55
    /// (82S131, dump 961127), wired as the mainboard schematic (sheet 3 of the KiCad redraw in the
    /// tandberg-tdv2200-series repository) shows:
    ///  - A0: BLKFRQ, the blink phase (<see cref="BlinkPhase"/>).
    ///  - A1..A4: AB0..AB3, the cell's attribute from the attribute RAM.
    ///  - A5: UNLIEN, the underline scan line (<see cref="UnderlineScan"/>).
    ///  - A6: /CURSEN, low when the cursor is on this cell and CEN (control port 2 bit 4) is set.
    ///  - A7: VON, high while VOF (control port 2 bit 3) is clear and the beam is in the picture.
    ///  - A8: BKCUR, control port 2 bit 2.
    /// The four outputs are latched with the character (74LS374 U65) and drive the video track:
    ///  - bit 0: ELONG, double width.
    ///  - bit 1: INVERT, the dot stream inverted.
    ///  - bit 2: low = INVIS, the dot stream stopped.
    ///  - bit 3: low = LOWINT, low intensity.
    /// Read from the dump, the attribute bits the firmware stores come out as: 1 inverse video, 2
    /// low intensity, 4 underline (on the underline scan: invisible and inverted, a solid line),
    /// 8 blink (visible while BLKFRQ is high), 0xE double width, 0xF invisible. Those are the
    /// meanings the probe tests found by feeding the firmware; the PROM is where they come from.
    /// A blinking underline (0xC) blinks the line and not the character; the line cursor is the
    /// cell's underline scan inverted, blinking; the block cursor is the whole cell inverted and
    /// steady; VOF blanks the whole picture; CEN clear leaves no cursor at all.
    /// <para><b>Double width</b></para>
    /// The PROM asserts ELONG for attribute 0xE only. How the video track stretches the dots is not
    /// modelled from the schematic; the drawing kept here is the one measured against the firmware's
    /// own header lines: the glyph paints sixteen dots over its own cell and the next, where the
    /// firmware stores a space with the same attribute.
    /// <para><b>Rendering</b></para>
    /// Rendering happens in <see cref="GetDisplayBuffer"/>, which the host pulls every UI frame;
    /// <see cref="Tick"/> is one frame: it advances the blink divider and marks the frame.
    /// </remarks>
    [Chip(50,
        Name = "TDV-2215 display",
        Description = "Character display: 2 KB char RAM + 2 KB attribute RAM, U63 character generator, U55 attribute PROM, 80 x 25 cells of 8 x 14 dots",
        Manufacturer = "Tandberg",
        PartNumber = "U51/U52/U55/U63",
        Year = 1982)]
    public sealed class TdvDisplay : DisplayChipBase
    {
        /// <summary>
        /// Character and attribute RAM as addressed by the CPU: 13 address bits.
        /// </summary>
        public const int RamSize = 0x2000;

        /// <summary>
        /// Address mask for the RAMs.
        /// </summary>
        public const int RamMask = RamSize - 1;

        /// <summary>
        /// Dots drawn per character cell.
        /// </summary>
        public const int CellWidth = 8;

        /// <summary>
        /// Framebuffer width: 80 cells of 8 dots.
        /// </summary>
        public const int PixelWidth = 640;

        /// <summary>
        /// Framebuffer height: 25 rows of 14 scan lines.
        /// </summary>
        public const int PixelHeight = 350;

        /// <summary>
        /// The foreground colour, DarkSeaGreen as the legacy display used.
        /// </summary>
        public const uint ForegroundColour = 0xFF8FBC8F;

        /// <summary>
        /// The background colour, black.
        /// </summary>
        public const uint BackgroundColour = 0xFF000000;

        /// <summary>
        /// The foreground colour of a low-intensity cell: the same green at half brightness.
        /// </summary>
        public const uint LowIntensityColour = 0xFF485E48;

        /// <summary>
        /// Attribute bit: inverse video.
        /// </summary>
        public const byte AttributeInverse = 0x1;

        /// <summary>
        /// Attribute bit: low intensity.
        /// </summary>
        public const byte AttributeLowIntensity = 0x2;

        /// <summary>
        /// Attribute bit: underline.
        /// </summary>
        public const byte AttributeUnderline = 0x4;

        /// <summary>
        /// Attribute bit: blink.
        /// </summary>
        public const byte AttributeBlink = 0x8;

        /// <summary>
        /// Attribute value: invisible (every bit set).
        /// </summary>
        public const byte AttributeInvisible = 0xF;

        /// <summary>
        /// Attribute value: double width, the character drawn over its own cell and the next.
        /// </summary>
        public const byte AttributeDoubleWidth = 0xE;

        /// <summary>
        /// The scan line of a cell that carries the underline and the line cursor: 11, RS0 and RS1
        /// and RS3 set with RS2 clear.
        /// </summary>
        /// <remarks>
        /// UNLIEN is NOR(RS2, NAND(RS0, RS3, strap SW27)) on the schematic, and SW27 brings RS1
        /// into the NAND. With the strap fitted the line is scan 11 alone, which is the "11th scan"
        /// the service manual describes for the line cursor; without it scans 9 and 11 would both
        /// light. Whether the strap is fitted on a given terminal has not been checked; the manual's
        /// description is what is modelled.
        /// </remarks>
        public const int UnderlineScan = 11;

        /// <summary>
        /// Frames in one period of the blink divider: 20.
        /// </summary>
        /// <remarks>
        /// BLKFRQ comes from a 74LS390 (U89) clocked by VSYNC: two divide-by-two stages into the
        /// divide-by-five stage, whose middle output (Q2, high for two of its five states) is the
        /// blink signal. So the period is 4 x 5 = 20 frames, high for 8 of them: 2.5 Hz at 50 Hz,
        /// on 160 ms and off 240 ms. The service manual's text says "one sixteenth of VSYNC, 3.12
        /// Hz"; the schematic's part does not divide by sixteen, and the schematic is followed.
        /// </remarks>
        public const int BlinkPeriodFrames = 20;

        /// <summary>
        /// The first frame of the period in which BLKFRQ is high: the divide-by-five stage's
        /// states 2 and 3, frames 8 to 15.
        /// </summary>
        public const int BlinkHighFromFrame = 8;

        /// <summary>
        /// Frames per period in which BLKFRQ is high.
        /// </summary>
        public const int BlinkHighFrames = 8;

        /// <summary>
        /// U55 address bit 0: BLKFRQ.
        /// </summary>
        private const int PromBlkfrq = 1 << 0;

        /// <summary>
        /// U55 address bit 5: UNLIEN, the underline scan line.
        /// </summary>
        private const int PromUnlien = 1 << 5;

        /// <summary>
        /// U55 address bit 6: /CURSEN, set when the cursor is NOT on the cell (or CEN is clear).
        /// </summary>
        private const int PromCursenN = 1 << 6;

        /// <summary>
        /// U55 address bit 7: VON, video on.
        /// </summary>
        private const int PromVon = 1 << 7;

        /// <summary>
        /// U55 address bit 8: BKCUR, the block cursor.
        /// </summary>
        private const int PromBkcur = 1 << 8;

        /// <summary>
        /// U55 output bit 0: ELONG, double width.
        /// </summary>
        private const byte PromElong = 1 << 0;

        /// <summary>
        /// U55 output bit 1: INVERT, the dot stream inverted.
        /// </summary>
        private const byte PromInvert = 1 << 1;

        /// <summary>
        /// U55 output bit 2: high while the dot stream is shown; low is INVIS.
        /// </summary>
        private const byte PromVisible = 1 << 2;

        /// <summary>
        /// U55 output bit 3: high for normal intensity; low is LOWINT.
        /// </summary>
        private const byte PromNormalIntensity = 1 << 3;

        private readonly byte[] _charRam = new byte[RamSize];
        private readonly byte[] _attrRam = new byte[RamSize];
        private readonly uint[] _pixels = new uint[PixelWidth * PixelHeight];
        private readonly Tms9927 _vtc;
        private readonly byte[] _attributeProm;

        // The bits the attribute RAM keeps: 0x0F on the TDV 2215, 0xFF on the TDV 2200/9 S.
        private readonly byte _attributeMask;

        /// <summary>
        /// The blink divider's state: frames since reset, modulo <see cref="BlinkPeriodFrames"/>.
        /// </summary>
        private int _blinkFrame;

        /// <summary>
        /// The control latches, read for BKCUR, CEN and VOF. Null when the display is built on its
        /// own in a test: the cursor is then enabled, the video on and the cursor a line.
        /// </summary>
        private readonly TdvControlPorts? _ports;
        private readonly byte[] _charRom;

        /// <summary>
        /// Creates the display.
        /// </summary>
        /// <param name="vtc">
        /// The video timer whose registers give the geometry and the cursor.
        /// </param>
        /// <param name="characterRom">
        /// The 4 KB U63 character generator: 256 characters of 16 rows, one byte per row.
        /// </param>
        /// <param name="attributeProm">
        /// The 512-entry U55 attribute lookup PROM, one 4-bit value per byte.
        /// </param>
        /// <param name="ports">
        /// The control latches, read for BKCUR, CEN and VOF. Null (a display built on its own)
        /// means cursor enabled, video on, line cursor.
        /// </param>
        public TdvDisplay(Tms9927 vtc, byte[] characterRom, byte[] attributeProm, TdvControlPorts? ports = null)
            : this(vtc, characterRom, attributeProm, ports, 4)
        {
        }

        /// <summary>
        /// Creates the display for a board whose attribute RAM is a given number of bits wide.
        /// </summary>
        /// <remarks>
        /// The TDV 2215's attribute RAM keeps 4 bits, the TDV 2200/9 S's 8 (see
        /// <see cref="TdvControlPorts(int)"/>). Only the low four reach the attribute PROM U55 here:
        /// U55 is the same 512 x 4 dump on both boards, with four attribute address lines. Bits 6-7
        /// pick the 4 KB page of a 16 KB character ROM (proven 13 December 2026 against the TDV 2200/9 S
        /// User's Guide figure 10.1 and the U63 dots; Tdv2200GraphicSetsTests checks all 768 ESC A-L codes);
        /// bits 4-5 are stored and read back, and what they drive is not known.
        /// </remarks>
        /// <param name="vtc">
        /// The video timer.
        /// </param>
        /// <param name="characterRom">
        /// The character generator.
        /// </param>
        /// <param name="attributeProm">
        /// The 512-entry U55 attribute lookup PROM.
        /// </param>
        /// <param name="ports">
        /// The control latches, or null.
        /// </param>
        /// <param name="attributeBits">
        /// 4 or 8.
        /// </param>
        public TdvDisplay(Tms9927 vtc, byte[] characterRom, byte[] attributeProm, TdvControlPorts? ports, int attributeBits)
            : base(0, 0, "TDV-2215 display")
        {
            if (attributeBits != 4 && attributeBits != 8)
            {
                throw new ArgumentOutOfRangeException(nameof(attributeBits), "The attribute RAM is 4 or 8 bits wide.");
            }
            _attributeMask = (byte)((1 << attributeBits) - 1);
            _vtc = vtc ?? throw new ArgumentNullException(nameof(vtc));
            _charRom = characterRom ?? throw new ArgumentNullException(nameof(characterRom));
            _attributeProm = attributeProm ?? throw new ArgumentNullException(nameof(attributeProm));
            if (attributeProm.Length != 512)
            {
                throw new ArgumentException("the U55 attribute PROM is 512 entries", nameof(attributeProm));
            }
            _ports = ports;

            _capabilities = new DisplayCapabilities
            {
                Width = PixelWidth,
                Height = PixelHeight,
                ScaleFactor = 2,
                RefreshRate = 50.0,
                ColorDepth = 32,
                DisplayName = "TDV-2215 display",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                RenderingMode = DisplayRenderingMode.Frame,
                VideoMode = "80 x 25 text",
                SupportedVideoModes = new[] { "80 x 25 text, 8 x 14 dot cells from the U63 character generator" },
                CrystalHz = 20_260_800,
            };
            Framebuffer = _pixels;

            for (int i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = BackgroundColour;
            }
        }

        /// <summary>
        /// BLKFRQ: the blink phase the board's divider is in. Blinking text shows while it is high;
        /// the line cursor shows while it is low.
        /// </summary>
        public bool BlinkPhase => _blinkFrame >= BlinkHighFromFrame && _blinkFrame < BlinkHighFromFrame + BlinkHighFrames;

        /// <summary>
        /// Reads the character RAM.
        /// </summary>
        /// <param name="address">
        /// CPU address inside the 0x6000 window; 13 bits are used.
        /// </param>
        /// <returns>
        /// The character code.
        /// </returns>
        public byte ReadCharacter(uint address)
        {
            return _charRam[address & RamMask];
        }

        /// <summary>
        /// Reads the attribute RAM.
        /// </summary>
        /// <param name="address">
        /// CPU address inside the 0x6000 window; 13 bits are used.
        /// </param>
        /// <returns>
        /// The 4-bit attribute stored with the character.
        /// </returns>
        public byte ReadAttribute(uint address)
        {
            return _attrRam[address & RamMask];
        }

        /// <summary>
        /// Stores a character and its attribute, as a CPU write with CHRW set does.
        /// </summary>
        /// <param name="address">
        /// CPU address inside the 0x6000 window; 13 bits are used.
        /// </param>
        /// <param name="character">
        /// The character code.
        /// </param>
        /// <param name="attribute">
        /// The attribute register value at the time of the write.
        /// </param>
        public void WriteCharacter(uint address, byte character, byte attribute)
        {
            int index = (int)(address & RamMask);
            _charRam[index] = character;
            _attrRam[index] = (byte)(attribute & _attributeMask);
        }

        /// <summary>
        /// Stores a character only, as a CPU write with CHRW set and ATRW clear does: the attribute
        /// RAM keeps what it has.
        /// </summary>
        /// <param name="address">
        /// CPU address inside the 0x6000 window; 13 bits are used.
        /// </param>
        /// <param name="character">
        /// The character code.
        /// </param>
        public void WriteCharacter(uint address, byte character)
        {
            _charRam[address & RamMask] = character;
        }

        /// <summary>
        /// Stores an attribute only, as a CPU write with ATRW set and CHRW clear does: the character
        /// RAM keeps what it has. This is how the firmware paints attributes onto existing text.
        /// </summary>
        /// <param name="address">
        /// CPU address inside the 0x6000 window; 13 bits are used.
        /// </param>
        /// <param name="attribute">
        /// The attribute register value at the time of the write.
        /// </param>
        public void WriteAttribute(uint address, byte attribute)
        {
            _attrRam[address & RamMask] = (byte)(attribute & _attributeMask);
        }

        /// <summary>
        /// Clears both RAMs, as a power-on does.
        /// </summary>
        public void ClearRam()
        {
            Array.Clear(_charRam, 0, _charRam.Length);
            Array.Clear(_attrRam, 0, _attrRam.Length);
        }

        /// <summary>
        /// The text of one display row, for tests, diagnostics and machine.screen.text, read by what
        /// each cell draws.
        /// </summary>
        /// <remarks>
        /// A cell with code 20h..7Eh on character ROM page 0 reads as that ASCII character. Any other
        /// cell reads as the ASCII character whose page-0 glyph is the same 16 dot rows as the glyph
        /// the cell draws, so a character the firmware stores at another code still reads right
        /// (measured 2026-12-10: '@' from SINTRAN, C0h with its parity bit, is stored as 01h and
        /// drawn as '@'). A glyph that matches no ASCII glyph, and an empty cell, read as a dot.
        /// </remarks>
        /// <param name="row">
        /// Data row, 0..24.
        /// </param>
        /// <returns>
        /// The row as text.
        /// </returns>
        public string GetRowText(int row)
        {
            int columns = _vtc.IsConfigurationValid ? Math.Min(_vtc.CharactersPerDataRow, PixelWidth / CellWidth) : PixelWidth / CellWidth;
            int ramRow = RamRowForScreenRow(row);
            char[] text = new char[columns];
            for (int c = 0; c < columns; c++)
            {
                int cell = ((ramRow << 8) + c) & RamMask;
                text[c] = CharacterDrawnAt(cell);
            }
            return new string(text);
        }

        /// <summary>
        /// One frame: steps the blink divider, marks the frame for the host and counts it.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled)
            {
                return;
            }
            _blinkFrame++;
            if (_blinkFrame >= BlinkPeriodFrames)
            {
                _blinkFrame = 0;
            }
            HasFrame();
            RecordFrameRendered();
            VSync();
            VSync(false);
        }

        /// <summary>
        /// Renders the current character RAM into the framebuffer and returns it.
        /// </summary>
        /// <returns>
        /// The 640 x 350 ARGB pixels.
        /// </returns>
        public override uint[]? GetDisplayBuffer()
        {
            Render();
            HasFrame(false);
            return _pixels;
        }

        /// <summary>
        /// Not bus mapped; the memory map reads the character RAM through <see cref="ReadCharacter"/>.
        /// </summary>
        /// <param name="address">
        /// Ignored.
        /// </param>
        /// <returns>
        /// Always 0.
        /// </returns>
        public override byte Read(uint address) => 0x00;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <summary>
        /// Not bus mapped; the memory map writes the character RAM through <see cref="WriteCharacter(uint, byte)"/>.
        /// </summary>
        /// <param name="address">
        /// Ignored.
        /// </param>
        /// <param name="value">
        /// Ignored.
        /// </param>
        public override void Write(uint address, byte value)
        {
            // Not bus mapped: the memory map routes the 0x6000 window through WriteCharacter.
        }

        /// <summary>
        /// Power-on state: both RAMs cleared, the blink divider at zero (MCL clears U89) and the
        /// frame statistics reset.
        /// </summary>
        public override void Reset()
        {
            ClearRam();
            _blinkFrame = 0;
            ResetVideoChip();
        }

        /// <summary>
        /// The ASCII character a display cell draws, or a dot when its glyph is no ASCII glyph.
        /// </summary>
        /// <param name="cell">
        /// Address in the character and attribute RAMs.
        /// </param>
        /// <returns>
        /// The character.
        /// </returns>
        private char CharacterDrawnAt(int cell)
        {
            byte code = _charRam[cell];
            int romMask = _charRom.Length - 1;
            // Same page selection as Render: attribute bits 6-7 pick a 4 KB page (masked away on a 4 KB ROM).
            int glyphBase = (((_attrRam[cell] >> 6) << 12) | (code << 4)) & romMask;
            if (glyphBase == code << 4 && code >= 0x20 && code < 0x7F)
            {
                return (char)code;
            }

            bool empty = true;
            for (int i = 0; i < 16; i++)
            {
                if (_charRom[(glyphBase + i) & romMask] != 0)
                {
                    empty = false;
                    break;
                }
            }
            if (empty)
            {
                return '.';
            }

            for (int ascii = 0x21; ascii < 0x7F; ascii++)
            {
                int asciiBase = ascii << 4;
                bool same = true;
                for (int i = 0; i < 16; i++)
                {
                    if (_charRom[(glyphBase + i) & romMask] != _charRom[(asciiBase + i) & romMask])
                    {
                        same = false;
                        break;
                    }
                }
                if (same)
                {
                    return (char)ascii;
                }
            }

            return '.';
        }

        /// <summary>
        /// The RAM row shown at a screen row: the VTC's first displayed row (advanced by its up-scroll
        /// command) plus the screen row, wrapped at the data rows per frame.
        /// </summary>
        /// <param name="screenRow">
        /// Screen row, 0 at the top.
        /// </param>
        /// <returns>
        /// The character RAM row (the row index in the 0x100-stride layout).
        /// </returns>
        private int RamRowForScreenRow(int screenRow)
        {
            int rowsPerFrame = _vtc.DataRowsPerFrame;
            if (rowsPerFrame <= 0)
            {
                return screenRow;
            }
            return (screenRow + _vtc.FirstDisplayedRow) % rowsPerFrame;
        }

        /// <summary>
        /// The screen row a RAM row is shown at: the inverse of <see cref="RamRowForScreenRow"/>.
        /// </summary>
        /// <param name="ramRow">
        /// Character RAM row.
        /// </param>
        /// <returns>
        /// Screen row, 0 at the top.
        /// </returns>
        private int ScreenRowForRamRow(int ramRow)
        {
            int rowsPerFrame = _vtc.DataRowsPerFrame;
            if (rowsPerFrame <= 0)
            {
                return ramRow;
            }
            return (ramRow - _vtc.FirstDisplayedRow + rowsPerFrame) % rowsPerFrame;
        }

        /// <summary>
        /// True when the PROM asserts ELONG for an attribute: the cell is drawn double width.
        /// </summary>
        /// <param name="attribute">
        /// The 4-bit attribute.
        /// </param>
        /// <returns>
        /// True for a double-width attribute (0xE in the fitted dump).
        /// </returns>
        private bool IsDoubleWidth(byte attribute)
        {
            return (_attributeProm[PromVon | PromCursenN | ((attribute & 0x0F) << 1)] & PromElong) != 0;
        }

        /// <summary>
        /// Draws every cell the VTC registers describe into the framebuffer, each scan line of each
        /// cell through the U55 lookup.
        /// </summary>
        private void Render()
        {
            if (!_vtc.IsConfigurationValid)
            {
                return;
            }

            int columns = Math.Min(_vtc.CharactersPerDataRow, PixelWidth / CellWidth);
            int scans = _vtc.ScansPerDataRow;
            // The chip shows all its data rows per frame (R3). R6, the last displayed data row, is
            // the scroll position: the RAM row shown at the bottom, the row after it at the top
            // (RamRowForScreenRow). It is not a row count: the firmware moves it while scrolling
            // (R6 = 5 in plain SINTRAN use, 11h after NOTIS-BG cleared the screen, measured
            // 2026-12-10), and drawing only R6 + 1 rows left the rest of the picture showing old text.
            int rows = Math.Min(_vtc.DataRowsPerFrame, PixelHeight / Math.Max(1, scans));
            // The cursor row register holds a RAM row (the firmware writes the row its own scroll
            // mapping produced, routine 0x145C), and the chip compares it with the data row counter,
            // which starts at the first displayed row. So on screen the cursor sits at that RAM row
            // minus the first displayed row.
            int cursorRow = ScreenRowForRamRow(_vtc.CursorRowAddress);
            int cursorColumn = _vtc.CursorCharacterAddress;
            // The three control port 2 bits the attribute generator reads. Without the latches
            // (a display built on its own) the picture is on, the cursor enabled and a line.
            bool cursorEnabled = _ports == null || _ports.Cen;
            bool videoOn = _ports == null || !_ports.Vof;
            bool blockCursor = _ports != null && _ports.Bkcur;
            int frameAddress = (blockCursor ? PromBkcur : 0) | (videoOn ? PromVon : 0) | (BlinkPhase ? PromBlkfrq : 0);
            int romMask = _charRom.Length - 1;

            for (int row = 0; row < rows; row++)
            {
                int rowBase = RamRowForScreenRow(row) << 8;
                bool cursorRowHere = cursorEnabled && row == cursorRow;
                for (int scan = 0; scan < scans; scan++)
                {
                    int y = row * scans + scan;
                    if (y >= PixelHeight)
                    {
                        break;
                    }
                    int lineBase = y * PixelWidth;
                    int scanAddress = frameAddress | (scan == UnderlineScan ? PromUnlien : 0);

                    for (int column = 0; column < columns; column++)
                    {
                        int x = lineBase + column * CellWidth;
                        int cell = (rowBase + column) & RamMask;
                        // Four attribute bits address U55 (see the constructor).
                        byte attribute = (byte)(_attrRam[cell] & 0x0F);
                        // Attribute bits 6-7 pick a 4 KB page of the 9 S's 16 KB U63 (picture = page x
                        // 100h + character). PROVEN 13 December 2026: the TDV 2200/9 S User's Guide figure
                        // 10.1 (scan pages 32-33) prints every ESC A-L character with its code, and every
                        // sample matches this rule against the U63 dots; Tdv2200GraphicSetsTests checks all
                        // 768 codes through the firmware. Which ROM pins the two bits reach on the 9 S board
                        // is still not read (no 9 S schematic held). Also read in the
                        // ROM: ESC [ / ESC \ with Extended Control Off store 02/03 with attribute 40,
                        // and page 1 holds the Norwegian AE and O-slash there; ESC H stores AD with
                        // attribute 80, and page 2 holds the tab-stop mark there. A 4 KB ROM (2215)
                        // masks the page away.
                        int page = (_attrRam[cell] >> 6) << 12;
                        int glyphBase = page | (_charRam[cell] << 4);
                        byte code = _charRam[cell];
                        bool cursorHere = cursorRowHere && column == cursorColumn;
                        byte mode = _attributeProm[scanAddress | (cursorHere ? 0 : PromCursenN) | (attribute << 1)];

                        if ((mode & PromElong) != 0)
                        {
                            // Double width: a glyph paints sixteen dots, its own cell and the next,
                            // where the firmware stores a space with the same attribute (the setup
                            // header has its letters at columns 30, 32, 34 ... with spaces between,
                            // after a leading double-width space at 29). That trailing space is the
                            // glyph's right half and paints nothing of its own; a double-width space
                            // that does not follow a glyph paints its eight dots of paper.
                            bool blank = code == 0x20 || code == 0x00;
                            if (blank)
                            {
                                bool trailingHalf = column > 0
                                    && IsDoubleWidth(_attrRam[(rowBase + column - 1) & RamMask])
                                    && _charRam[(rowBase + column - 1) & RamMask] != 0x20
                                    && _charRam[(rowBase + column - 1) & RamMask] != 0x00;
                                if (!trailingHalf)
                                {
                                    PaintDots(x, 0, mode, CellWidth, 1);
                                }
                                continue;
                            }
                            int spanCells = column + 1 < columns ? 2 : 1;
                            if (!cursorHere && cursorRowHere && spanCells == 2 && column + 1 == cursorColumn)
                            {
                                // The cursor on the trailing half is the cursor on the glyph.
                                mode = _attributeProm[scanAddress | (attribute << 1)];
                            }
                            byte wide = _charRom[((scan & 0x0F) | glyphBase) & romMask];
                            PaintDots(x, wide, mode, CellWidth * spanCells, 2);
                            continue;
                        }

                        PaintDots(x, _charRom[((scan & 0x0F) | glyphBase) & romMask], mode, CellWidth, 1);
                    }
                }
            }
        }

        /// <summary>
        /// The video track: puts one cell's dots on a scan line as the U55 outputs say, INVIS
        /// stopping the dot stream, INVERT inverting it and LOWINT dimming it.
        /// </summary>
        /// <param name="x">
        /// Index of the cell's first pixel in the framebuffer.
        /// </param>
        /// <param name="dots">
        /// The character generator's eight dots for the scan line, bit 7 leftmost.
        /// </param>
        /// <param name="mode">
        /// The U55 output for the cell and scan line.
        /// </param>
        /// <param name="pixels">
        /// Pixels to paint: 8, or 16 for a double-width glyph.
        /// </param>
        /// <param name="stretch">
        /// Pixels per dot: 1, or 2 for a double-width glyph.
        /// </param>
        private void PaintDots(int x, byte dots, byte mode, int pixels, int stretch)
        {
            if ((mode & PromVisible) == 0)
            {
                dots = 0;
            }
            if ((mode & PromInvert) != 0)
            {
                dots = (byte)~dots;
            }
            uint ink = (mode & PromNormalIntensity) != 0 ? ForegroundColour : LowIntensityColour;
            for (int bit = 0; bit < pixels; bit++)
            {
                _pixels[x + bit] = ((dots >> (7 - bit / stretch)) & 1) != 0 ? ink : BackgroundColour;
            }
        }
    }
}
