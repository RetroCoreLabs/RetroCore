//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Video.Vga;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The CL-GD5428's extended pictures: packed 256-colour and 15/16/24-bit direct colour.
    /// </summary>
    /// <remarks>
    /// <para>Sources: TRM 9-6/9-7 (SR7: bit 0 packed pixels with eight pixels to a character
    /// clock; bits 2:1 the character clock divider for 16- and 24-bit pixels), 9-72/9-73 (the
    /// hidden DAC register picks the pixel format), and appendix D1 sections 4-7 (the pixel
    /// layouts: 5-5-5 with bit 15 unused or, in mixed mode, picking a palette entry; 5-6-5;
    /// 8-8-8 stored blue, green, red).</para>
    /// <para>The picture's size is the CRT controller's: Horizontal Display End plus one
    /// character clocks wide, Vertical Display End plus one scan lines high, with the scan
    /// doubling and character height of CR9 and the interlace bit CR1A bit 0. Memory is read
    /// from the display start address (with CR1B's bits 16-18) and moves by the Offset
    /// register (with CR1B bit 4) per line.</para>
    /// <para>The address unit: in these modes one CRT controller address is one 32-bit fetch,
    /// four bytes (they need the 32-bit memory interface, TRM 9-7), and the Offset register is
    /// shifted left once with CR17 bit 6 set and twice with it clear (TRM 6-27). The TRM's own
    /// values agree: CR13 = A0h is 640 pixels of 16 bits (A0h x 2 x 4 = 1280 bytes) and F0h is
    /// 640 pixels of 24 bits (1920 bytes), both with CR17 bit 6 set (TRM 9-7); the Cirrus BIOS
    /// 1.41 sets mode 5Fh with CR13 = 50h, CR17 = E3h, CR14 = 00h (640 bytes, measured
    /// 2026-11-18). What CR14 bit 6 (double-word addressing) does in these modes the TRM does not
    /// say: such a picture is drawn black and its mode name says so (Nuget/BUGS.md).</para>
    /// </remarks>
    public partial class CirrusGd5428
    {
        // ── Constants ──

        // Bytes in one CRT controller address in the extended modes: one 32-bit fetch.
        private const uint AddressBytes = 4;

        // ── Protected methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// Claims the picture when SR7 bit 0 (packed 256-colour) or the hidden DAC's extended
        /// colour bit 7 is set; every other picture is the VGA's own.
        /// </remarks>
        protected override bool TryGetExtendedPicture(out int width, out int height, out int colourDepth, out string modeName)
        {
            width = 0;
            height = 0;
            colourDepth = 0;
            modeName = string.Empty;
            byte sr7 = _seqExt[(int)CirrusSequencerRegister.ExtendedSequencerMode];
            bool packed = (sr7 & (byte)CirrusExtendedSequencerModeBits.PackedPixel) != 0;
            PixelFormat format = GetPixelFormat();
            if (!packed && format == PixelFormat.Palette)
            {
                return false;
            }
            int bytesPerPixel = BytesPerPixel(format);
            width = (GetCrtcRegister((int)VgaCrtcRegister.HorizontalDisplayEnd) + 1) * PixelsPerCharacterClock(sr7, bytesPerPixel);
            height = GetPictureLines();
            colourDepth = format == PixelFormat.Palette ? 8 : bytesPerPixel * 8;
            modeName = "Cirrus " + width + "x" + height + " " + FormatName(format)
                + (DoubleWordAddressing() ? " (CR14 double-word addressing in this mode is not modelled)" : string.Empty);
            return true;
        }

        /// <inheritdoc/>
        protected override void RenderExtendedPicture(uint[] buffer, int width, int height)
        {
            PixelFormat format = GetPixelFormat();
            int bytesPerPixel = BytesPerPixel(format);
            if (DoubleWordAddressing())
            {
                ClearPicture(buffer, width, height);
                return;
            }
            uint start = GetStartAddress() * AddressBytes;
            uint pitch = LinePitch();
            byte mask = PixelMask;
            bool mixed = (_hiddenDac & 0x10) != 0;
            for (int y = 0; y < height; y++)
            {
                uint line = start + (uint)y * pitch;
                int row = y * width;
                switch (format)
                {
                    case PixelFormat.Palette:
                        for (int x = 0; x < width; x++)
                        {
                            buffer[row + x] = GetDacColour(ReadDisplayMemory(line + (uint)x) & mask);
                        }
                        break;
                    case PixelFormat.Rgb555:
                    case PixelFormat.Rgb565:
                        for (int x = 0; x < width; x++)
                        {
                            uint a = line + (uint)(x * 2);
                            int v = ReadDisplayMemory(a) | (ReadDisplayMemory(a + 1) << 8);
                            buffer[row + x] = SixteenBitColour(format, v, mixed, mask);
                        }
                        break;
                    case PixelFormat.Rgb888:
                        for (int x = 0; x < width; x++)
                        {
                            // Blue at the lowest address, then green, then red (TRM D1-10).
                            uint a = line + (uint)(x * 3);
                            uint b = ReadDisplayMemory(a);
                            uint g = ReadDisplayMemory(a + 1);
                            uint r = ReadDisplayMemory(a + 2);
                            buffer[row + x] = 0xFF000000u | (r << 16) | (g << 8) | b;
                        }
                        break;
                    case PixelFormat.Rgb332:
                        for (int x = 0; x < width; x++)
                        {
                            // Red bits 7:5, green 4:2, blue 1:0; the palette is not used (TRM
                            // 1995 edition, B6-5, table B6-7).
                            int v = ReadDisplayMemory(line + (uint)x);
                            buffer[row + x] = 0xFF000000u | (Widen(v >> 5, 3) << 16) | (Widen((v >> 2) & 7, 3) << 8) | Widen(v & 3, 2);
                        }
                        break;
                    case PixelFormat.Grayscale:
                        for (int x = 0; x < width; x++)
                        {
                            // One byte, 256 shades of grey; the palette is not used (B6-5,
                            // table B6-8).
                            uint v = ReadDisplayMemory(line + (uint)x);
                            buffer[row + x] = 0xFF000000u | (v << 16) | (v << 8) | v;
                        }
                        break;
                    default:
                        // A hidden-DAC mode that is not built: black, and the mode name says so.
                        for (int x = 0; x < width; x++)
                        {
                            buffer[row + x] = 0xFF000000u;
                        }
                        break;
                }
            }
        }

        // ── Private methods ──

        // The colour one 16-bit pixel value shows in the 5-5-5 or 5-6-5 format. In mixed mode
        // (hidden DAC bit 4) a 5-5-5 value with bit 15 set picks a palette entry with bits 7:0
        // (TRM 9-73).
        private uint SixteenBitColour(PixelFormat format, int v, bool mixed, byte mask)
        {
            if (format == PixelFormat.Rgb565)
            {
                return Rgb((v >> 11) & 0x1F, 5, (v >> 5) & 0x3F, 6, v & 0x1F, 5);
            }
            if (mixed && (v & 0x8000) != 0)
            {
                return GetDacColour(v & 0xFF & mask);
            }
            return Rgb((v >> 10) & 0x1F, 5, (v >> 5) & 0x1F, 5, v & 0x1F, 5);
        }

        // The pixel format the hidden DAC register selects (TRM 9-72, 9-73; the table is read
        // from the clean copy in the 1995 edition, 9-81 and B6-2): bit 7 clear is VGA (palette);
        // bit 7 set with bit 6 clear is 5-5-5; with both set, bits 3:0 choose: 0000 5-5-5, 0001
        // 5-6-5, 0101 8-8-8, 1000 8-bit grayscale, 1001 3-3-2. 1010/1011 is "DAC power-down",
        // given for the CL-GD5428 on 9-81 but for the CL-GD5429 only on B6-2, so it is not
        // built; the others are reserved or CL-GD5425 only.
        private PixelFormat GetPixelFormat()
        {
            int hdr = _hiddenDac;
            if ((hdr & 0x80) == 0)
            {
                return PixelFormat.Palette;
            }
            if ((hdr & 0x40) == 0)
            {
                return PixelFormat.Rgb555;
            }
            switch (hdr & 0x0F)
            {
                case 0x0:
                    return PixelFormat.Rgb555;
                case 0x1:
                    return PixelFormat.Rgb565;
                case 0x5:
                    return PixelFormat.Rgb888;
                case 0x8:
                    return PixelFormat.Grayscale;
                case 0x9:
                    return PixelFormat.Rgb332;
                default:
                    return PixelFormat.NotModelled;
            }
        }

        // Bytes a pixel takes in memory for a format.
        private static int BytesPerPixel(PixelFormat format)
        {
            switch (format)
            {
                case PixelFormat.Rgb555:
                case PixelFormat.Rgb565:
                    return 2;
                case PixelFormat.Rgb888:
                    return 3;
                default:
                    return 1;
            }
        }

        // The format as the user sees it in the mode name.
        private string FormatName(PixelFormat format)
        {
            switch (format)
            {
                case PixelFormat.Palette:
                    return "256 colours";
                case PixelFormat.Rgb555:
                    return (_hiddenDac & 0x10) != 0 ? "32K colours (mixed with palette)" : "32K colours (5-5-5)";
                case PixelFormat.Rgb565:
                    return "64K colours (5-6-5)";
                case PixelFormat.Rgb888:
                    return "16M colours (8-8-8)";
                case PixelFormat.Rgb332:
                    return "256 colours (3-3-2)";
                case PixelFormat.Grayscale:
                    return "256 greys";
                default:
                    return "(hidden DAC mode " + _hiddenDac.ToString("X2") + "h is not modelled)";
            }
        }

        // Pixels in one CRT controller character clock. SR7 bit 0 makes it eight pixels; the
        // clock divider of bits 2:1 keeps it eight pixels for 16- and 24-bit pixels (TRM 9-7:
        // "the CRTC is clocked with a character clock of 8 pixels"). With the divider at 00 the
        // character clock is eight bytes, so a wider pixel gives fewer pixels.
        private static int PixelsPerCharacterClock(byte sr7, int bytesPerPixel)
        {
            int divider = (sr7 & (byte)CirrusExtendedSequencerModeBits.ClockDividerMask) >> 1;
            if (divider != 0)
            {
                return 8;
            }
            return bytesPerPixel >= 2 ? 8 / bytesPerPixel : 8;
        }

        // True when CR14 bit 6 (double-word addressing) is set, which the TRM does not describe
        // for the extended modes.
        private bool DoubleWordAddressing()
            => (GetCrtcRegister((int)VgaCrtcRegister.UnderlineLocation) & 0x40) != 0;

        // The bytes from one picture line to the next: the Offset register with its ninth bit
        // (CR1B bit 4), shifted left once with CR17 bit 6 set and twice with it clear (TRM
        // 6-27), in four-byte addresses.
        private uint LinePitch()
        {
            uint offset = GetCrtcRegister((int)VgaCrtcRegister.Offset);
            if ((_crtcExt[(int)CirrusCrtcRegister.ExtendedDisplayControls] & (byte)CirrusExtendedDisplayBits.Offset8) != 0)
            {
                offset |= 0x100;
            }
            int shift = (GetCrtcRegister((int)VgaCrtcRegister.ModeControl) & 0x40) != 0 ? 1 : 2;
            return (offset << shift) * AddressBytes;
        }

        // Black over the whole picture.
        private static void ClearPicture(uint[] buffer, int width, int height)
        {
            int count = width * height;
            for (int i = 0; i < count; i++)
            {
                buffer[i] = 0xFF000000u;
            }
        }

        // The number of picture lines: the active scan lines over the scan lines one memory line
        // is shown for (CR9: bit 7 doubles, bits 4:0 + 1 repeat), doubled when interlaced
        // (CR1A bit 0, both fields of the frame).
        private int GetPictureLines()
        {
            byte cr9 = GetCrtcRegister((int)VgaCrtcRegister.MaximumScanLine);
            int repeat = ((cr9 & 0x1F) + 1) * ((cr9 & 0x80) != 0 ? 2 : 1);
            int lines = GetActivePixelHeight() / repeat;
            if ((_crtcExt[(int)CirrusCrtcRegister.MiscellaneousControl] & 0x01) != 0)
            {
                lines *= 2;
            }
            return lines < 1 ? 1 : lines;
        }

        // One colour from components of the given widths, each widened to eight bits by
        // repeating its top bits.
        private static uint Rgb(int r, int rBits, int g, int gBits, int b, int bBits)
        {
            uint r8 = (uint)((r << (8 - rBits)) | (r >> (2 * rBits - 8)));
            uint g8 = (uint)((g << (8 - gBits)) | (g >> (2 * gBits - 8)));
            uint b8 = (uint)((b << (8 - bBits)) | (b >> (2 * bBits - 8)));
            return 0xFF000000u | (r8 << 16) | (g8 << 8) | b8;
        }

        // A component of the given width widened to eight bits by repeating its bits from the
        // top (3 bits 101 -> 10110110). The TRM does not give the DAC's output levels for the
        // 3-3-2 mode; repeating the bits puts the lowest code at black and the highest at full.
        private static uint Widen(int value, int bits)
        {
            uint result = 0;
            int filled = 0;
            while (filled < 8)
            {
                result = (result << bits) | (uint)value;
                filled += bits;
            }
            return result >> (filled - 8);
        }

        // ── Nested types ──

        // The pixel formats of the hidden DAC register.
        private enum PixelFormat
        {
            Palette,
            Rgb555,
            Rgb565,
            Rgb888,
            Rgb332,
            Grayscale,
            NotModelled,
        }
    }
}
