//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// How a printed page is drawn, for every front end and the PDF writer alike: the stand-in
    /// font's sizes, where an underline goes, the dots of a bit image as pixels, and the size of
    /// the paper on a screen.
    /// </summary>
    /// <remarks>
    /// <para>Only the drawing calls themselves belong to a front end (Avalonia, SDL, a browser);
    /// every number they need comes from here, so the window and the PDF put the same thing in the
    /// same place.</para>
    /// <para><b>The stand-in font.</b> No printer model has its own font yet (the real font ROMs
    /// come later, see the printer plan), so every text run is drawn in Courier whatever font it
    /// names. Courier is 0.6 of its size wide, which makes 12 point exactly 10 characters per inch.
    /// A front end tells the user so (<see cref="StandInNote"/>).</para>
    /// </remarks>
    public static class PrinterPageDrawing
    {
        // ── Constants ──

        /// <summary>
        /// The width of one Courier character as a part of the font size.
        /// </summary>
        public const double CourierAdvance = 0.6;

        /// <summary>
        /// How far below the baseline an underline's top sits, as a part of the font size.
        /// </summary>
        public const double UnderlineOffset = 0.12;

        /// <summary>
        /// How thick an underline is, as a part of the font size.
        /// </summary>
        public const double UnderlineThickness = 0.05;

        /// <summary>
        /// The screen resolution a zoom of 1 is measured against: at 96 pixels per inch the paper
        /// is drawn at its real size on a screen with the usual Windows scale.
        /// </summary>
        public const double ScreenPixelsPerInch = 96.0;

        /// <summary>
        /// The name of the font every text run is drawn in until the printer models bring their own.
        /// </summary>
        public const string StandInFontName = "Courier";

        // ── Public methods ──

        /// <summary>
        /// Gets the screen pixels one point of paper takes at a zoom.
        /// </summary>
        /// <param name="zoom">
        /// The zoom, 1 for the real paper size.
        /// </param>
        /// <returns>
        /// The pixels per point.
        /// </returns>
        public static double PixelsPerPoint(double zoom)
        {
            return zoom * ScreenPixelsPerInch / PrinterPage.PointsPerInch;
        }

        /// <summary>
        /// Gets the width a text run takes on the paper in the stand-in font.
        /// </summary>
        /// <param name="item">
        /// The text run.
        /// </param>
        /// <returns>
        /// The width in points; 0 for an item that is not a text run.
        /// </returns>
        public static double TextWidth(PrinterPageItem item)
        {
            if (item == null || item.Kind != PrinterPageItemKind.Text) return 0;
            return item.Text.Length * item.FontSize * CourierAdvance;
        }

        /// <summary>
        /// Gets the rectangle drawn under an underlined text run.
        /// </summary>
        /// <param name="item">
        /// The text run.
        /// </param>
        /// <param name="x">
        /// The left edge in points.
        /// </param>
        /// <param name="top">
        /// The top edge in points from the top of the sheet.
        /// </param>
        /// <param name="width">
        /// The width in points.
        /// </param>
        /// <param name="height">
        /// The height in points.
        /// </param>
        /// <returns>
        /// True when the item is an underlined text run with at least one character.
        /// </returns>
        public static bool TryGetUnderline(PrinterPageItem item, out double x, out double top, out double width, out double height)
        {
            x = 0;
            top = 0;
            width = 0;
            height = 0;
            if (item == null || item.Kind != PrinterPageItemKind.Text || (item.Style & PrinterTextStyle.Underline) == 0 || item.Text.Length == 0)
            {
                return false;
            }
            x = item.X;
            top = item.Y + item.FontSize * UnderlineOffset;
            width = TextWidth(item);
            height = item.FontSize * UnderlineThickness;
            return true;
        }

        /// <summary>
        /// Writes the dots of a bit image as pixels, one pixel per dot, row by row from the top.
        /// </summary>
        /// <param name="item">
        /// The bit image.
        /// </param>
        /// <param name="pixels">
        /// Where the pixels go: at least <see cref="PrinterPageItem.DotColumns"/> times
        /// <see cref="PrinterPageItem.DotRows"/> of them, with no gap between rows.
        /// </param>
        /// <param name="ink">
        /// The pixel value for a dot of ink.
        /// </param>
        /// <param name="blank">
        /// The pixel value where there is no dot.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="item"/> is not a bit image or <paramref name="pixels"/> is
        /// too short.
        /// </exception>
        public static void FillBitImagePixels(PrinterPageItem item, Span<uint> pixels, uint ink, uint blank)
        {
            if (item == null || item.Kind != PrinterPageItemKind.BitImage || item.Dots == null)
            {
                throw new ArgumentException("The item is not a bit image.", nameof(item));
            }
            int columns = item.DotColumns;
            int rows = item.DotRows;
            if (pixels.Length < columns * rows)
            {
                throw new ArgumentException("Too few pixels for " + columns + " by " + rows + " dots.", nameof(pixels));
            }
            byte[] dots = item.Dots;
            int rowBytes = (columns + 7) / 8;
            for (int row = 0; row < rows; row++)
            {
                int source = row * rowBytes;
                int target = row * columns;
                for (int column = 0; column < columns; column++)
                {
                    // The leftmost dot is bit 7 of the row's first byte; a 1 bit is ink.
                    bool set = (dots[source + (column >> 3)] & (0x80 >> (column & 7))) != 0;
                    pixels[target + column] = set ? ink : blank;
                }
            }
        }

        /// <summary>
        /// Gets the note a front end shows for a page whose text is drawn in a stand-in font, naming
        /// the fonts the printer asked for.
        /// </summary>
        /// <param name="page">
        /// The page, or null.
        /// </param>
        /// <returns>
        /// The note, or an empty string when the page has no text.
        /// </returns>
        public static string StandInNote(PrinterPage? page)
        {
            if (page == null)
            {
                return string.Empty;
            }
            IReadOnlyList<PrinterPageItem> items = page.Items;
            List<string> fonts = new List<string>();
            for (int i = 0; i < items.Count; i++)
            {
                PrinterPageItem item = items[i];
                if (item.Kind != PrinterPageItemKind.Text || fonts.Contains(item.FontName))
                {
                    continue;
                }
                fonts.Add(item.FontName);
            }
            if (fonts.Count == 0)
            {
                return string.Empty;
            }
            StringBuilder note = new StringBuilder();
            note.Append("Courier stand-in: the text is drawn in Courier, not in the printer's own font (asked for: ");
            for (int i = 0; i < fonts.Count; i++)
            {
                if (i > 0) note.Append(", ");
                note.Append(fonts[i]);
            }
            note.Append(").");
            return note.ToString();
        }
    }
}
