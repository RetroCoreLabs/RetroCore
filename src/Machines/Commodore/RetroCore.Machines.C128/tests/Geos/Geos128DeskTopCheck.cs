//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Decides whether the GEOS 128 deskTop, with the boot disk "System 128" opened, is on a
    /// display, from two fixed parts of the picture the display shows.
    /// </summary>
    /// <remarks>
    /// <para>The two parts, found by looking at the pictures of the first run that reached the
    /// deskTop (2026-12-26, pictures 026 to 035 of both boot tests):</para>
    /// <para>1. the words <c>file view disk select page options</c> of the menu bar. The word
    /// <c>geos</c> to the left of them is left out because the pointer rests on it after the
    /// boot;</para>
    /// <para>2. the title <c>System 128</c> of the disk window, which the deskTop draws only
    /// after it has read the disk's directory.</para>
    /// <para>The clock at the top right is left out (it changes), and so is the line with the
    /// number of files and free blocks (it changes when the disk is written).</para>
    /// <para>Each part is turned into a checksum of its shapes, not its colours: every pixel
    /// counts as the number of the colour in the order the colours first show in the part.
    /// So a change of the palette does not fail the check, and any changed pixel does.
    /// Measured on that run: the menu bar part is right from the moment the deskTop draws its
    /// menu, the title part only two steps later, and both are wrong on every earlier picture
    /// (the BASIC screen, the uncleared bitmap, the grey start screen), so the check does fail
    /// before the deskTop is there.</para>
    /// </remarks>
    internal readonly struct Geos128DeskTopCheck
    {
        // ── Constants ──

        /// <summary>What the check wants, for the report.</summary>
        public const string Expected = "bitmap mode on, the menu bar words and the window title 'System 128' drawn as on the 2026-12-26 pictures";

        // The 80-column picture is the VDC's 640x200 frame with no border, so picture and
        // GEOS screen coordinates are the same.
        private static readonly Geos128PicturePart s_menu80 = new Geos128PicturePart("menu bar", 40, 2, 216, 10, 0xDADBCA74);
        private static readonly Geos128PicturePart s_title80 = new Geos128PicturePart("window title", 228, 16, 88, 10, 0x12F18E4E);

        // The 40-column picture is the VIC's 392x272 frame with the border. Measured on the
        // deskTop picture: the 320x200 GEOS screen starts at pixel (32, 36) of it.
        /// <summary>Picture column of GEOS screen column 0 on the 40-column picture.</summary>
        public const int Vic40Left = 32;

        /// <summary>Picture row of GEOS screen row 0 on the 40-column picture.</summary>
        public const int Vic40Top = 36;

        private static readonly Geos128PicturePart s_menu40 = new Geos128PicturePart("menu bar", Vic40Left + 26, Vic40Top + 2, 174, 10, 0x58140314);
        private static readonly Geos128PicturePart s_title40 = new Geos128PicturePart("window title", Vic40Left + 104, Vic40Top + 18, 60, 10, 0x888B14AC);

        // ── Constructors ──

        private Geos128DeskTopCheck(bool passed, string found)
        {
            Passed = passed;
            Found = found;
        }

        // ── Properties ──

        /// <summary>Gets a value indicating whether the deskTop is on the display.</summary>
        public bool Passed { get; }

        /// <summary>Gets what was found, for the report.</summary>
        public string Found { get; }

        // ── Public methods ──

        /// <summary>
        /// Checks the 80-column (VDC) display.
        /// </summary>
        /// <param name="bench">The running bench.</param>
        /// <returns>The outcome.</returns>
        public static Geos128DeskTopCheck On80(Geos128Bench bench)
        {
            // VDC register 25 bit 7 = bitmap mode (GEOS128-VDC-NOTES.md in the Chips.MOS package).
            bool bitmap = (bench.VdcRegisterValue(25) & 0x80) != 0;
            int width;
            int height;
            uint[]? pixels = bench.CaptureVdc(out width, out height);
            return Judge(bitmap, pixels, width, height, s_menu80, s_title80);
        }

        /// <summary>
        /// Checks the 40-column (VIC) display.
        /// </summary>
        /// <param name="bench">The running bench.</param>
        /// <returns>The outcome.</returns>
        public static Geos128DeskTopCheck On40(Geos128Bench bench)
        {
            // VIC control register 1 ($D011) bit 5 = bitmap mode. Asked of the VIC itself: the
            // chip gives no text screen while that bit is set (Vic2Base.ReadTextScreen). A read
            // of $D011 through the machine's memory would see RAM whenever GEOS has the I/O
            // block switched out, which it has at times (seen once in the first run).
            bool bitmap = bench.Machine.ReadScreenText().Length == 0;
            int width;
            int height;
            uint[]? pixels = bench.CaptureVic(out width, out height);
            return Judge(bitmap, pixels, width, height, s_menu40, s_title40);
        }

        /// <summary>
        /// Gives the shape checksum of a rectangle of a picture: FNV-1a (offset 2166136261,
        /// prime 16777619) over one number per pixel, row by row, the number being the order in
        /// which the pixel's colour first showed in the rectangle (0, 1, 2, ...).
        /// </summary>
        /// <param name="pixels">The picture.</param>
        /// <param name="width">Pixels per row of the picture.</param>
        /// <param name="left">Left edge of the rectangle.</param>
        /// <param name="top">Top edge of the rectangle.</param>
        /// <param name="partWidth">Width of the rectangle.</param>
        /// <param name="partHeight">Height of the rectangle.</param>
        /// <returns>The checksum.</returns>
        public static uint ShapeChecksum(uint[] pixels, int width, int left, int top, int partWidth, int partHeight)
        {
            List<uint> colours = new List<uint>(4);
            uint checksum = 2166136261;
            for (int y = top; y < top + partHeight; y++)
            {
                int row = y * width;
                for (int x = left; x < left + partWidth; x++)
                {
                    uint colour = pixels[row + x];
                    int number = colours.IndexOf(colour);
                    if (number < 0)
                    {
                        number = colours.Count;
                        colours.Add(colour);
                    }
                    checksum = (checksum ^ (uint)number) * 16777619;
                }
            }
            return checksum;
        }

        // ── Private methods ──

        private static Geos128DeskTopCheck Judge(bool bitmap, uint[]? pixels, int width, int height, Geos128PicturePart menu, Geos128PicturePart title)
        {
            if (pixels == null)
            {
                return new Geos128DeskTopCheck(false, "no frame on the display");
            }
            if (!menu.Fits(width, height) || !title.Fits(width, height))
            {
                return new Geos128DeskTopCheck(false, "bitmap mode " + (bitmap ? "on" : "off") + ", the picture is "
                    + width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture) + ", too small to hold the two parts");
            }
            uint menuFound = ShapeChecksum(pixels, width, menu.Left, menu.Top, menu.Width, menu.Height);
            uint titleFound = ShapeChecksum(pixels, width, title.Left, title.Top, title.Width, title.Height);
            bool passed = bitmap && menuFound == menu.Checksum && titleFound == title.Checksum;
            string found = "bitmap mode " + (bitmap ? "on" : "off")
                + ", " + menu.Describe(menuFound)
                + ", " + title.Describe(titleFound);
            return new Geos128DeskTopCheck(passed, found);
        }
    }

    /// <summary>
    /// A rectangle of a picture and the shape checksum it must have.
    /// </summary>
    internal readonly struct Geos128PicturePart
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Geos128PicturePart"/> struct.
        /// </summary>
        /// <param name="name">What the part shows.</param>
        /// <param name="left">Left edge, in picture pixels.</param>
        /// <param name="top">Top edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="checksum">The checksum <see cref="Geos128DeskTopCheck.ShapeChecksum"/> must give.</param>
        public Geos128PicturePart(string name, int left, int top, int width, int height, uint checksum)
        {
            Name = name;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            Checksum = checksum;
        }

        /// <summary>Gets what the part shows.</summary>
        public string Name { get; }

        /// <summary>Gets the left edge.</summary>
        public int Left { get; }

        /// <summary>Gets the top edge.</summary>
        public int Top { get; }

        /// <summary>Gets the width.</summary>
        public int Width { get; }

        /// <summary>Gets the height.</summary>
        public int Height { get; }

        /// <summary>Gets the checksum the part must have.</summary>
        public uint Checksum { get; }

        /// <summary>
        /// Tells whether the part lies inside a picture of the given size.
        /// </summary>
        /// <param name="pictureWidth">Width of the picture.</param>
        /// <param name="pictureHeight">Height of the picture.</param>
        /// <returns><c>true</c> when it fits.</returns>
        public bool Fits(int pictureWidth, int pictureHeight)
        {
            return Left + Width <= pictureWidth && Top + Height <= pictureHeight;
        }

        /// <summary>
        /// Gives the part with the checksum found, for the report.
        /// </summary>
        /// <param name="found">The checksum found.</param>
        /// <returns>The text.</returns>
        public string Describe(uint found)
        {
            return Name + " at (" + Left.ToString(CultureInfo.InvariantCulture) + "," + Top.ToString(CultureInfo.InvariantCulture) + ") "
                + Width.ToString(CultureInfo.InvariantCulture) + "x" + Height.ToString(CultureInfo.InvariantCulture)
                + " checksum $" + found.ToString("X8", CultureInfo.InvariantCulture)
                + (found == Checksum ? " (as wanted)" : " (wanted $" + Checksum.ToString("X8", CultureInfo.InvariantCulture) + ")");
        }
    }
}
