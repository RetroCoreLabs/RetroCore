//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source: Cirrus Logic, CL-GD542X Technical Reference Manual, January 1994: SR10-SR13 (9-14 to
// 9-17), appendix D3 (the hardware cursor), SR7 bits 2:1 (9-7, no cursor in 24-bit modes).
//

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The CL-GD5428's hardware graphics cursor (the mouse pointer the chip draws itself) and the
    /// three extra DAC colours it and the border use.
    /// </summary>
    /// <remarks>
    /// <para><b>The pattern (TRM D3-2 to D3-4).</b> Two one-bit planes, read from the top 16 KB of
    /// display memory. Per pixel: plane 0 = 0 and plane 1 = 0 is transparent; 0 and 1 inverts the
    /// display data; 1 and 0 is cursor colour 0 (DAC entry 256, the background); 1 and 1 is cursor
    /// colour 1 (DAC entry 257, the foreground). A 32 x 32 pattern is 256 bytes: 128 bytes of
    /// plane 1 then 128 bytes of plane 0, four bytes to a line; SR13 bits 5:0 pick one of 64. A
    /// 64 x 64 pattern is 1024 bytes: each line is eight bytes of plane 1 followed by eight bytes
    /// of plane 0; SR13 bits 5:2 pick one of 16.</para>
    /// <para>Which half is which plane is NOT the TRM's order. The TRM gives the planes as 64
    /// bytes in each of the four memory planes (32 x 32), "the first 32 bytes of each memory plane
    /// are from Cursor Plane 0", and 2 bytes per memory plane per line (64 x 64), plane 0's line
    /// first. Seen as one row of bytes - this chip's memory order, byte = plane + 4 x cell - that
    /// puts plane 0 first. But Cirrus's own Windows 3.1 driver v1.43 for this chip, read that way,
    /// draws the Windows arrow with an inverted outline instead of a black one: it stores the
    /// pixels that are to be the arrow (fill and outline) in the second half and the white fill in
    /// the first (measured 2026-11-18, PcAtWin311CirrusTests). With the first half as plane 1 the
    /// arrow is black-edged and white, as Windows draws it, and table D3-1 holds. The 64 x 64
    /// order is taken the same way; no program that uses it has been run (Nuget/BUGS.md row).
    /// Within a line the lowest
    /// address is the leftmost eight pixels and the most significant bit of a byte the leftmost
    /// pixel: the TRM does not state the bit order (Nuget/BUGS.md row); it is the VGA's own order
    /// for planar pixels and the order the TRM gives for colour expansion (D8-7).</para>
    /// <para><b>Position.</b> SR10/SR11 give bits 10:3 of X and Y, bits 7:5 of the index used to
    /// write them bits 2:0. X is in pixels from the left of the picture and Y in scan lines from
    /// its top.</para>
    /// <para><b>Where it is drawn.</b> The TRM names 16-colour planar, 256-colour, 32K and 64K
    /// colour graphics modes (D3-1). In the 24-bit mode it says the cursor is not supported
    /// (9-7); there it is not drawn. In a text mode the TRM does not say; it is not drawn
    /// (BUGS.md row).</para>
    /// <para><b>Inverted display data.</b> In the palette modes the 8-bit value sent to the DAC is
    /// inverted before the DAC looks it up; in the 15/16-bit modes the 16-bit data is inverted
    /// (9-7: "the Cursor Data Invert function will operate on the actual 15-, 16-, or 18-bit RGB
    /// data presented to the DAC").</para>
    /// </remarks>
    public partial class CirrusGd5428
    {
        // ── Constants ──

        // The cursor patterns sit in the top 16 KB of display memory (TRM D3-3).
        private const uint CursorAreaBytes = 16 * 1024;

        // The three extra DAC entries (TRM 9-16): 256 the cursor background (colour 0), 257 the
        // foreground (colour 1), 258 the border colour. Reached as DAC indexes x0h, xFh and x2h
        // while SR12 bit 1 is set.
        private const int ExtraDacCount = 3;
        private const int ExtraDacBackground = 0;
        private const int ExtraDacForeground = 1;
        private const int ExtraDacBorder = 2;

        // ── Fields ──

        // The extra DAC entries' 6-bit red, green and blue.
        private readonly byte[] _extraDac = new byte[ExtraDacCount * 3];

        // ── Properties ──

        /// <summary>
        /// Gets whether the graphics cursor is on (SR12 bit 0).
        /// </summary>
        public bool CursorEnabled
            => (_seqExt[(int)CirrusSequencerRegister.CursorAttributes] & (byte)CirrusCursorAttributeBits.Enable) != 0;

        /// <summary>
        /// Gets the cursor's size in pixels: 32 or 64 (SR12 bit 2).
        /// </summary>
        public int CursorSize
            => (_seqExt[(int)CirrusSequencerRegister.CursorAttributes] & (byte)CirrusCursorAttributeBits.Size64) != 0 ? 64 : 32;

        /// <summary>
        /// Gets the display-memory byte address of the active cursor pattern (TRM D3-3, SR13).
        /// </summary>
        public uint CursorPatternAddress
        {
            get
            {
                // The top 16 KB of the memory the chip addresses (SR13, TRM 9-17: "the highest
                // addressed 16 Kbytes of display memory").
                uint top = (uint)AddressedMemoryBytes - CursorAreaBytes;
                int select = _seqExt[(int)CirrusSequencerRegister.CursorPatternSelect];
                return CursorSize == 64
                    ? top + (uint)((select >> 2) & 0x0F) * 1024u
                    : top + (uint)(select & 0x3F) * 256u;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Gets one of the three extra DAC colours as 0xAARRGGBB.
        /// </summary>
        /// <param name="entry">
        /// 0 for DAC entry 256 (cursor background), 1 for 257 (cursor foreground), 2 for 258
        /// (border).
        /// </param>
        /// <returns>
        /// The colour.
        /// </returns>
        public uint GetExtraDacColour(int entry)
        {
            int i = entry * 3;
            return Rgb(_extraDac[i] & 0x3F, 6, _extraDac[i + 1] & 0x3F, 6, _extraDac[i + 2] & 0x3F, 6);
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// Draws the graphics cursor over the picture when SR12 bit 0 is set.
        /// </remarks>
        protected override void RenderOverlay(uint[] buffer, int width, int height)
        {
            if (!CursorEnabled)
            {
                return;
            }
            bool extended = TryGetExtendedPicture(out _, out _, out _, out _);
            PixelFormat format = GetPixelFormat();
            if (extended && format != PixelFormat.Palette && format != PixelFormat.Rgb555 && format != PixelFormat.Rgb565)
            {
                // 24-bit and the hidden-DAC modes that are not built: no cursor (TRM 9-7).
                return;
            }
            if (!extended && !IsGraphicsMode)
            {
                return;
            }

            int size = CursorSize;
            uint pattern = CursorPatternAddress;
            int cursorX = CursorX;
            int cursorY = CursorY;
            int scanLines = GetActivePixelHeight();
            if ((_crtcExt[(int)CirrusCrtcRegister.MiscellaneousControl] & 0x01) != 0)
            {
                // Interlaced (CR1A bit 0): the vertical registers count the lines of one field,
                // and the frame is both fields. The cursor Y is a line of the whole frame:
                // Cirrus's own Windows 3.1 driver v1.43 puts the pointer in the middle of the
                // interlaced 1024 x 768 mode at Y = 384 (measured 2026-11-18,
                // PcAtWin311CirrusTests); the TRM (9-15) says only "scanline offset". See the
                // hardware cursor row in Nuget/BUGS.md.
                scanLines *= 2;
            }
            if (scanLines < 1)
            {
                scanLines = height;
            }
            uint background = GetExtraDacColour(ExtraDacBackground);
            uint foreground = GetExtraDacColour(ExtraDacForeground);

            for (int cy = 0; cy < size; cy++)
            {
                int scanLine = cursorY + cy;
                if (scanLine >= scanLines)
                {
                    break;
                }
                int y = scanLine * height / scanLines;
                // Plane 1 is the first half (or the first eight bytes of a 64-pixel line), plane
                // 0 the second: see the class remarks for why this is not the TRM's order.
                uint plane0;
                uint plane1;
                if (size == 64)
                {
                    plane1 = pattern + (uint)(cy * 16);
                    plane0 = plane1 + 8;
                }
                else
                {
                    plane1 = pattern + (uint)(cy * 4);
                    plane0 = plane1 + 128;
                }
                for (int cx = 0; cx < size; cx++)
                {
                    int x = cursorX + cx;
                    if (x >= width)
                    {
                        break;
                    }
                    int bit = 0x80 >> (cx & 7);
                    uint byteOffset = (uint)(cx >> 3);
                    bool p0 = (ReadDisplayMemory(plane0 + byteOffset) & bit) != 0;
                    bool p1 = (ReadDisplayMemory(plane1 + byteOffset) & bit) != 0;
                    if (p0)
                    {
                        buffer[y * width + x] = p1 ? foreground : background;
                    }
                    else if (p1)
                    {
                        buffer[y * width + x] = InvertedColourAt(x, y, extended, format);
                    }
                }
            }
        }

        // ── Private methods ──

        // The colour the dot at (x, y) shows with its display data inverted.
        private uint InvertedColourAt(int x, int y, bool extended, PixelFormat format)
        {
            if (!extended)
            {
                return GetDacColour(~DacIndexAt(x, y) & PixelMask);
            }
            uint line = GetStartAddress() * AddressBytes + (uint)y * LinePitch();
            if (format == PixelFormat.Palette)
            {
                return GetDacColour(~ReadDisplayMemory(line + (uint)x) & PixelMask);
            }
            uint a = line + (uint)(x * 2);
            int v = ReadDisplayMemory(a) | (ReadDisplayMemory(a + 1) << 8);
            return SixteenBitColour(format, ~v & 0xFFFF, (_hiddenDac & 0x10) != 0, PixelMask);
        }

        // Which extra DAC entry a DAC index reaches while SR12 bit 1 is set: x0h is 256, xFh is
        // 257, x2h is 258 (TRM 9-16); -1 for an ordinary entry.
        private int ExtraDacEntry(int index)
        {
            if ((_seqExt[(int)CirrusSequencerRegister.CursorAttributes] & (byte)CirrusCursorAttributeBits.ExtraDacColours) == 0)
            {
                return -1;
            }
            switch (index & 0x0F)
            {
                case 0x0:
                    return ExtraDacBackground;
                case 0xF:
                    return ExtraDacForeground;
                case 0x2:
                    return ExtraDacBorder;
                default:
                    return -1;
            }
        }

        // A write to the DAC data port: true when it went to an extra entry.
        private bool WriteExtraDac(byte value)
        {
            int entry = ExtraDacEntry(DacWriteIndex);
            if (entry < 0)
            {
                return false;
            }
            _extraDac[entry * 3 + DacComponent] = (byte)(value & 0x3F);
            StepDacWrite();
            return true;
        }

        // A read of the DAC data port: true when it came from an extra entry.
        private bool ReadExtraDac(bool peek, out byte value)
        {
            value = 0;
            int entry = ExtraDacEntry(DacReadIndex);
            if (entry < 0)
            {
                return false;
            }
            value = _extraDac[entry * 3 + DacComponent];
            if (!peek)
            {
                StepDacRead();
            }
            return true;
        }
    }
}
