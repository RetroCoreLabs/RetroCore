//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Apple I 40×24 character terminal. Ported conceptually from the legacy
    /// Apple I emulator: when the CPU writes ASCII to <c>$D012</c>, the byte
    /// appears at the cursor position; CR (<c>$0D</c>) moves the cursor to the
    /// start of the next line; when the cursor passes the bottom row the
    /// display scrolls up one line.
    ///
    /// <para><b>PIA semantics</b>: <c>$D012</c> reads with bit 7 set when the
    /// display is busy. Our emulated display can always accept the next
    /// character, so bit 7 is permanently clear — WozMon's <c>ECHO</c>
    /// subroutine's <c>BMI ECHO</c> check falls through immediately.</para>
    ///
    /// <para>Framebuffer is 280×192 ARGB (40 cols × 24 rows × 7×8 pixel
    /// cells). Uppercase letters, digits, and symbols use the same glyph table
    /// the AppleIIDisplay ships; Apple I only uses the <c>$A0..$DF</c> subset.</para>
    /// </summary>
    [Chip(60,
        Name = "Apple I Video",
        Description = "Apple I 40×24 monochrome character display — discrete TTL video generator (no single VDC).",
        Manufacturer = "Apple Computer",
        PartNumber = "(discrete TTL)",
        Year = 1976)]
    public sealed class AppleIDisplay : IDisplayChip, ISchedulableDevice
    {
        private const int TextCols = 40;
        private const int TextRows = 24;
        private const int CharCellWidth = 7;
        private const int CharCellHeight = 8;
        private const int ScreenWidth = TextCols * CharCellWidth;    // 280
        private const int ScreenHeight = TextRows * CharCellHeight;  // 192

        // Apple-1 cursor cadence. The real terminal has NO inverse/block cursor:
        // its hardware blinks the "@" glyph (screen code $40) at the cursor cell.
        // A 555 timer drives the blink with a ~0.52 s period that is ON for 2 of
        // every 3 counts. At 60 fps that is ~31 frames/period, ON for ~21 (2/3)
        // and OFF for ~10 (1/3).
        private const int CursorGlyph = 0x40;               // '@' — the Apple-1 cursor character.
        private const int CursorBlinkPeriodFrames = 31;
        private const int CursorBlinkOnFrames = 21;

        private const uint ColorBlack = 0xFF000000;
        private const uint ColorGreen = 0xFF33FF33;   // P1 phosphor — Apple I used a modified Sanyo TV.

        private readonly byte[] _screen = new byte[TextCols * TextRows];
        private readonly uint[] _displayBuffer = new uint[ScreenWidth * ScreenHeight];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _displayStats;
        private bool _hasNewFrame;
        private int _cursorCol;
        private int _cursorRow;
        private int _cursorBlinkCounter;

        /// <summary>Construct the display. Initialises the framebuffer to black and places the cursor in the top-left cell.</summary>
        public AppleIDisplay()
        {
            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                ScaleFactor = 2,
                RefreshRate = AppleIClock.PictureHz,
                ColorDepth = 1,
                DisplayName = "Apple I Display",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "40x24 Text",
                RenderingMode = DisplayRenderingMode.Frame,
                SupportedVideoModes = new[]
                {
                    "40×24 text (mono)",
                },
                // NTSC colour subcarrier × 4 — the master crystal driving the
                // Apple I video TTL network.
                CrystalHz = 14_318_180,
            };
            _displayStats = new DisplayStatistics
            {
                FrameCount = 0,
                CurrentFPS = AppleIClock.PictureHz,
                VideoMode = "40x24 Text",
            };
            Clear();
        }

        /// <inheritdoc/>
        public string Name => "Apple I Display";
        /// <inheritdoc/>
        public string ChipType => "Video";
        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;
        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;
        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _displayStats;
        /// <inheritdoc/>
        public bool HasNewFrame { get { bool r = _hasNewFrame; _hasNewFrame = false; return r; } }
        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer() { _hasNewFrame = false; return _displayBuffer; }
        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>Clear the screen and put the cursor back in the top-left cell.</summary>
        public void Clear()
        {
            Array.Clear(_screen);
            _cursorCol = 0;
            _cursorRow = 0;
            _hasNewFrame = true;
        }

        /// <summary>Reset the display — clears the screen and the frame counter.</summary>
        public void Reset()
        {
            Clear();
            _displayStats.FrameCount = 0;
            _cursorBlinkCounter = 0;
        }

        // ── PIA side ──────────────────────────────────────────────────────────

        /// <summary>
        /// PIA read of <c>$D012</c> / <c>$D013</c>. <c>$D012</c> bit 7 signals
        /// "busy" — we always return 0 (ready).
        /// </summary>
        public byte Read(uint address)
        {
            // $D012 bit 7 = busy. We're always ready; return 0.
            return 0;
        }

        /// <summary>PIA write of <c>$D012</c> / <c>$D013</c>. <c>$D012</c> writes emit characters to the screen.</summary>
        public void Write(uint address, byte value)
        {
            if ((address & 0x0003) != 0x02) return;   // only $D012 writes matter.
            EmitCharacter((byte)(value & 0x7F));
        }

        private void EmitCharacter(byte ascii)
        {
            if (ascii == 0x0D)
            {
                // CR — advance to next line, wrap cursor to column 0.
                _cursorCol = 0;
                _cursorRow++;
                if (_cursorRow >= TextRows) ScrollUp();
                _hasNewFrame = true;
                return;
            }

            // Ignore everything below space except CR.
            if (ascii < 0x20) return;

            _screen[_cursorRow * TextCols + _cursorCol] = ascii;
            _cursorCol++;
            if (_cursorCol >= TextCols)
            {
                _cursorCol = 0;
                _cursorRow++;
                if (_cursorRow >= TextRows) ScrollUp();
            }
            _hasNewFrame = true;
        }

        private void ScrollUp()
        {
            Buffer.BlockCopy(_screen, TextCols, _screen, 0, TextCols * (TextRows - 1));
            Array.Clear(_screen, TextCols * (TextRows - 1), TextCols);
            _cursorRow = TextRows - 1;
        }

        // ── Render ────────────────────────────────────────────────────────────

        /// <summary>Draws one picture. The scheduler calls it at the picture rate.</summary>
        /// <param name="tick">The scheduler's tick; not used.</param>
        public void Clock(in SchedulerTick tick) => RenderFrame();

        /// <summary>Paint the current text buffer into the ARGB framebuffer.</summary>
        public void RenderFrame()
        {
            Array.Fill(_displayBuffer, ColorBlack);

            // Advance the cursor-blink phase. The Apple-1 cursor is the blinking
            // "@" glyph (NOT an inverse block — see CursorGlyph); ON for the
            // first 2/3 of each ~0.52 s period, OFF for the last 1/3.
            _cursorBlinkCounter++;
            if (_cursorBlinkCounter >= CursorBlinkPeriodFrames) _cursorBlinkCounter = 0;
            bool cursorOn = _cursorBlinkCounter < CursorBlinkOnFrames;

            for (int row = 0; row < TextRows; row++)
            {
                for (int col = 0; col < TextCols; col++)
                {
                    // The cursor cell shows the blinking "@" in place of whatever
                    // glyph is there, exactly like the real terminal's cursor
                    // logic (the cursor cell's content is replaced by $40 while drawing).
                    if (cursorOn && row == _cursorRow && col == _cursorCol)
                    {
                        RenderGlyph(CursorGlyph, col * CharCellWidth, row * CharCellHeight, ColorGreen);
                        continue;
                    }

                    byte ch = _screen[row * TextCols + col];
                    if (ch == 0) continue;
                    RenderGlyph(ch, col * CharCellWidth, row * CharCellHeight, ColorGreen);
                }
            }

            _hasNewFrame = true;
            // TODO: RecordFrameRendered — chip extends ChipBase directly, needs Path C tracker (see Chips.Sun/TODO.md)
            _displayStats.FrameCount++;
        }

        private void RenderGlyph(byte ascii, int x, int y, uint color)
        {
            // Map ASCII to the glyph table below. Apple I: $20..$5F visible subset.
            int idx = ascii - 0x20;
            if (idx < 0 || idx >= Font.Length / 8) return;

            int glyphBase = idx * 8;
            for (int dy = 0; dy < 7; dy++)   // glyphs are 5×7 drawn in 7×8 cells.
            {
                byte rowBits = Font[glyphBase + dy];
                int py = y + dy;
                if (py >= ScreenHeight) break;
                for (int dx = 0; dx < 5; dx++)
                {
                    if (((rowBits >> (4 - dx)) & 1) != 0)
                    {
                        int px = x + dx + 1;   // 1-pixel left padding for the 7-wide cell.
                        if (px < ScreenWidth)
                        {
                            _displayBuffer[py * ScreenWidth + px] = color;
                        }
                    }
                }
            }
        }

        // ── Font ──────────────────────────────────────────────────────────────
        // 5×7 uppercase + digits + common symbols. Bit layout: bit 4 = leftmost.
        // Covers ASCII $20..$5F (96 glyphs × 8 rows = 768 bytes).
        private static readonly byte[] Font =
        {
            // $20 space
            0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
            // $21 !
            0x04,0x04,0x04,0x04,0x00,0x04,0x00,0x00,
            // $22 "
            0x0A,0x0A,0x00,0x00,0x00,0x00,0x00,0x00,
            // $23 #
            0x0A,0x1F,0x0A,0x1F,0x0A,0x00,0x00,0x00,
            // $24 $
            0x04,0x0F,0x14,0x0E,0x05,0x1E,0x04,0x00,
            // $25 %
            0x19,0x1A,0x02,0x04,0x08,0x0B,0x13,0x00,
            // $26 &
            0x08,0x14,0x14,0x08,0x15,0x12,0x0D,0x00,
            // $27 '
            0x04,0x04,0x00,0x00,0x00,0x00,0x00,0x00,
            // $28 (
            0x02,0x04,0x08,0x08,0x08,0x04,0x02,0x00,
            // $29 )
            0x08,0x04,0x02,0x02,0x02,0x04,0x08,0x00,
            // $2A *
            0x00,0x0A,0x04,0x1F,0x04,0x0A,0x00,0x00,
            // $2B +
            0x00,0x04,0x04,0x1F,0x04,0x04,0x00,0x00,
            // $2C ,
            0x00,0x00,0x00,0x00,0x04,0x04,0x08,0x00,
            // $2D -
            0x00,0x00,0x00,0x1F,0x00,0x00,0x00,0x00,
            // $2E .
            0x00,0x00,0x00,0x00,0x00,0x04,0x00,0x00,
            // $2F /
            0x01,0x02,0x04,0x08,0x10,0x00,0x00,0x00,
            // $30 0
            0x0E,0x11,0x13,0x15,0x19,0x11,0x0E,0x00,
            // $31 1
            0x04,0x0C,0x04,0x04,0x04,0x04,0x0E,0x00,
            // $32 2
            0x0E,0x11,0x01,0x06,0x08,0x10,0x1F,0x00,
            // $33 3
            0x1F,0x02,0x04,0x02,0x01,0x11,0x0E,0x00,
            // $34 4
            0x02,0x06,0x0A,0x12,0x1F,0x02,0x02,0x00,
            // $35 5
            0x1F,0x10,0x1E,0x01,0x01,0x11,0x0E,0x00,
            // $36 6
            0x06,0x08,0x10,0x1E,0x11,0x11,0x0E,0x00,
            // $37 7
            0x1F,0x01,0x02,0x04,0x08,0x08,0x08,0x00,
            // $38 8
            0x0E,0x11,0x11,0x0E,0x11,0x11,0x0E,0x00,
            // $39 9
            0x0E,0x11,0x11,0x0F,0x01,0x02,0x0C,0x00,
            // $3A :
            0x00,0x04,0x00,0x00,0x00,0x04,0x00,0x00,
            // $3B ;
            0x00,0x04,0x00,0x00,0x04,0x04,0x08,0x00,
            // $3C <
            0x02,0x04,0x08,0x10,0x08,0x04,0x02,0x00,
            // $3D =
            0x00,0x00,0x1F,0x00,0x1F,0x00,0x00,0x00,
            // $3E >
            0x08,0x04,0x02,0x01,0x02,0x04,0x08,0x00,
            // $3F ?
            0x0E,0x11,0x01,0x02,0x04,0x00,0x04,0x00,
            // $40 @
            0x0E,0x11,0x01,0x0D,0x15,0x15,0x0E,0x00,
            // $41 A
            0x0E,0x11,0x11,0x11,0x1F,0x11,0x11,0x00,
            // $42 B
            0x1E,0x11,0x11,0x1E,0x11,0x11,0x1E,0x00,
            // $43 C
            0x0E,0x11,0x10,0x10,0x10,0x11,0x0E,0x00,
            // $44 D
            0x1C,0x12,0x11,0x11,0x11,0x12,0x1C,0x00,
            // $45 E
            0x1F,0x10,0x10,0x1E,0x10,0x10,0x1F,0x00,
            // $46 F
            0x1F,0x10,0x10,0x1E,0x10,0x10,0x10,0x00,
            // $47 G
            0x0E,0x11,0x10,0x17,0x11,0x11,0x0F,0x00,
            // $48 H
            0x11,0x11,0x11,0x1F,0x11,0x11,0x11,0x00,
            // $49 I
            0x0E,0x04,0x04,0x04,0x04,0x04,0x0E,0x00,
            // $4A J
            0x07,0x02,0x02,0x02,0x02,0x12,0x0C,0x00,
            // $4B K
            0x11,0x12,0x14,0x18,0x14,0x12,0x11,0x00,
            // $4C L
            0x10,0x10,0x10,0x10,0x10,0x10,0x1F,0x00,
            // $4D M
            0x11,0x1B,0x15,0x15,0x11,0x11,0x11,0x00,
            // $4E N
            0x11,0x11,0x19,0x15,0x13,0x11,0x11,0x00,
            // $4F O
            0x0E,0x11,0x11,0x11,0x11,0x11,0x0E,0x00,
            // $50 P
            0x1E,0x11,0x11,0x1E,0x10,0x10,0x10,0x00,
            // $51 Q
            0x0E,0x11,0x11,0x11,0x15,0x12,0x0D,0x00,
            // $52 R
            0x1E,0x11,0x11,0x1E,0x14,0x12,0x11,0x00,
            // $53 S
            0x0F,0x10,0x10,0x0E,0x01,0x01,0x1E,0x00,
            // $54 T
            0x1F,0x04,0x04,0x04,0x04,0x04,0x04,0x00,
            // $55 U
            0x11,0x11,0x11,0x11,0x11,0x11,0x0E,0x00,
            // $56 V
            0x11,0x11,0x11,0x11,0x11,0x0A,0x04,0x00,
            // $57 W
            0x11,0x11,0x11,0x15,0x15,0x15,0x0A,0x00,
            // $58 X
            0x11,0x11,0x0A,0x04,0x0A,0x11,0x11,0x00,
            // $59 Y
            0x11,0x11,0x11,0x0A,0x04,0x04,0x04,0x00,
            // $5A Z
            0x1F,0x01,0x02,0x04,0x08,0x10,0x1F,0x00,
            // $5B [
            0x0E,0x08,0x08,0x08,0x08,0x08,0x0E,0x00,
            // $5C \
            0x10,0x08,0x04,0x02,0x01,0x00,0x00,0x00,
            // $5D ]
            0x0E,0x02,0x02,0x02,0x02,0x02,0x0E,0x00,
            // $5E ^
            0x04,0x0A,0x11,0x00,0x00,0x00,0x00,0x00,
            // $5F _
            0x00,0x00,0x00,0x00,0x00,0x00,0x1F,0x00,
        };
    }
}
