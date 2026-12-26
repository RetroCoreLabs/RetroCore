//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// A single VIC-II palette entry, convertible to a packed 32-bit pixel.
    /// </summary>
    /// <remarks>
    /// The conversion is canonical ARGB <c>0xAARRGGBB</c> — the same convention
    /// the host framebuffer (and the Avalonia swizzle path) expects. The high
    /// byte stays the alpha so the VIC-II sprite / foreground-background colour
    /// multiplexer can keep using the alpha channel as a per-source bitmask
    /// (tests against <c>0xFF000000</c> and <c>0x00FFFFFF</c> rely on this).
    /// </remarks>
    public readonly struct ColorMap
    {
        /// <summary>Red channel (0-255).</summary>
        public readonly byte R;

        /// <summary>Green channel (0-255).</summary>
        public readonly byte G;

        /// <summary>Blue channel (0-255).</summary>
        public readonly byte B;

        /// <summary>Alpha channel (0-255, defaults to fully opaque).</summary>
        public readonly byte A;

        /// <summary>
        /// Construct a palette entry from individual channel bytes.
        /// </summary>
        /// <param name="r">Red channel.</param>
        /// <param name="g">Green channel.</param>
        /// <param name="b">Blue channel.</param>
        /// <param name="a">Alpha channel (defaults to opaque).</param>
        public ColorMap(byte r, byte g, byte b, byte a = 0xFF)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>
        /// Construct a palette entry from int channel values (truncated to bytes).
        /// </summary>
        /// <param name="r">Red channel.</param>
        /// <param name="g">Green channel.</param>
        /// <param name="b">Blue channel.</param>
        /// <param name="a">Alpha channel (defaults to opaque).</param>
        public ColorMap(int r, int g, int b, int a = 0xFF)
        {
            R = (byte)r;
            G = (byte)g;
            B = (byte)b;
            A = (byte)a;
        }

        /// <summary>
        /// Pack the entry into a 32-bit ARGB pixel (<c>0xAARRGGBB</c>).
        /// </summary>
        /// <param name="v">Palette entry to convert.</param>
        public static implicit operator uint(ColorMap v)
        {
            return (uint)(v.A << 24 | v.R << 16 | v.G << 8 | v.B);
        }
    }
}
