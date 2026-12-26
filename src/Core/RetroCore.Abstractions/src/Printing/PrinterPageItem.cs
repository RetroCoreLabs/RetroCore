//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// What a <see cref="PrinterPageItem"/> is.
    /// </summary>
    public enum PrinterPageItemKind
    {
        /// <summary>
        /// A run of text in one font, size and style.
        /// </summary>
        Text,

        /// <summary>
        /// A block of printed dots, one bit per dot.
        /// </summary>
        BitImage,

        /// <summary>
        /// A rectangle filled with ink (a rule, a box, a bar).
        /// </summary>
        FilledRectangle,
    }

    /// <summary>
    /// The style of a text run.
    /// </summary>
    [Flags]
    public enum PrinterTextStyle
    {
        /// <summary>
        /// Plain text.
        /// </summary>
        None = 0,

        /// <summary>
        /// Bold (emphasized) text.
        /// </summary>
        Bold = 1,

        /// <summary>
        /// Italic text.
        /// </summary>
        Italic = 2,

        /// <summary>
        /// Underlined text.
        /// </summary>
        Underline = 4,
    }

    /// <summary>
    /// One thing placed on a <see cref="PrinterPage"/>: a text run, a bit image or a filled
    /// rectangle.
    /// </summary>
    /// <remarks>
    /// Positions and sizes are in points from the top left corner of the sheet, y downwards (see
    /// <see cref="PrinterPage"/>). Build one with <see cref="TextRun"/>, <see cref="BitImage"/> or
    /// <see cref="FilledRectangle"/>; the properties that do not belong to the item's kind are 0,
    /// empty or null.
    /// </remarks>
    public sealed class PrinterPageItem
    {
        // ── Constructors ──

        // The one constructor the three factories lead to.
        private PrinterPageItem(PrinterPageItemKind kind, double x, double y, double width, double height)
        {
            Kind = kind;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        // ── Properties ──

        /// <summary>
        /// Gets what the item is.
        /// </summary>
        public PrinterPageItemKind Kind { get; }

        /// <summary>
        /// Gets the left edge, in points from the left of the sheet.
        /// </summary>
        public double X { get; }

        /// <summary>
        /// Gets the vertical position in points from the top of the sheet: the text baseline for a
        /// text run, the top edge for a bit image or a rectangle.
        /// </summary>
        public double Y { get; }

        /// <summary>
        /// Gets the width in points (0 for a text run, whose width the font decides).
        /// </summary>
        public double Width { get; }

        /// <summary>
        /// Gets the height in points (0 for a text run).
        /// </summary>
        public double Height { get; }

        /// <summary>
        /// Gets the text of a text run.
        /// </summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>
        /// Gets the font name of a text run, for example <c>Courier</c>.
        /// </summary>
        public string FontName { get; private set; } = string.Empty;

        /// <summary>
        /// Gets the font size of a text run in points.
        /// </summary>
        public double FontSize { get; private set; }

        /// <summary>
        /// Gets the style of a text run.
        /// </summary>
        public PrinterTextStyle Style { get; private set; }

        /// <summary>
        /// Gets the width of a bit image in dots.
        /// </summary>
        public int DotColumns { get; private set; }

        /// <summary>
        /// Gets the height of a bit image in dots.
        /// </summary>
        public int DotRows { get; private set; }

        /// <summary>
        /// Gets the dots of a bit image: row by row from the top, each row padded to whole bytes,
        /// the leftmost dot in bit 7 of a row's first byte, a 1 bit being ink.
        /// </summary>
        public byte[]? Dots { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Builds a text run.
        /// </summary>
        /// <param name="x">
        /// The left edge of the first character, in points.
        /// </param>
        /// <param name="baseline">
        /// The baseline, in points from the top of the sheet.
        /// </param>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="fontName">
        /// The font, for example <c>Courier</c>.
        /// </param>
        /// <param name="fontSize">
        /// The font size in points.
        /// </param>
        /// <param name="style">
        /// The style.
        /// </param>
        /// <returns>
        /// The item.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="fontSize"/> is not above 0.
        /// </exception>
        public static PrinterPageItem TextRun(double x, double baseline, string text, string fontName, double fontSize, PrinterTextStyle style)
        {
            if (fontSize <= 0) throw new ArgumentOutOfRangeException(nameof(fontSize), "A font needs a size.");
            PrinterPageItem item = new PrinterPageItem(PrinterPageItemKind.Text, x, baseline, 0, 0);
            item.Text = text ?? string.Empty;
            item.FontName = string.IsNullOrEmpty(fontName) ? "Courier" : fontName;
            item.FontSize = fontSize;
            item.Style = style;
            return item;
        }

        /// <summary>
        /// Builds a bit image.
        /// </summary>
        /// <param name="x">
        /// The left edge in points.
        /// </param>
        /// <param name="top">
        /// The top edge in points.
        /// </param>
        /// <param name="dotColumns">
        /// The width in dots.
        /// </param>
        /// <param name="dotRows">
        /// The height in dots.
        /// </param>
        /// <param name="dotWidth">
        /// The distance between two dot columns, in points.
        /// </param>
        /// <param name="dotHeight">
        /// The distance between two dot rows, in points.
        /// </param>
        /// <param name="dots">
        /// The dots, packed as <see cref="Dots"/> says; the array is kept, not copied.
        /// </param>
        /// <returns>
        /// The item.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="dots"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="dots"/> is shorter than the size needs.
        /// </exception>
        public static PrinterPageItem BitImage(double x, double top, int dotColumns, int dotRows, double dotWidth, double dotHeight, byte[] dots)
        {
            if (dots == null) throw new ArgumentNullException(nameof(dots));
            if (dotColumns <= 0 || dotRows <= 0) throw new ArgumentException("A bit image needs at least one dot.");
            int rowBytes = (dotColumns + 7) / 8;
            if (dots.Length < rowBytes * dotRows) throw new ArgumentException("Too few bytes for " + dotColumns + " by " + dotRows + " dots.", nameof(dots));
            PrinterPageItem item = new PrinterPageItem(PrinterPageItemKind.BitImage, x, top, dotColumns * dotWidth, dotRows * dotHeight);
            item.DotColumns = dotColumns;
            item.DotRows = dotRows;
            item.Dots = dots;
            return item;
        }

        /// <summary>
        /// Builds a filled rectangle.
        /// </summary>
        /// <param name="x">
        /// The left edge in points.
        /// </param>
        /// <param name="top">
        /// The top edge in points.
        /// </param>
        /// <param name="width">
        /// The width in points.
        /// </param>
        /// <param name="height">
        /// The height in points.
        /// </param>
        /// <returns>
        /// The item.
        /// </returns>
        public static PrinterPageItem FilledRectangle(double x, double top, double width, double height)
        {
            return new PrinterPageItem(PrinterPageItemKind.FilledRectangle, x, top, width, height);
        }

        /// <summary>
        /// Gets whether one dot of a bit image is ink.
        /// </summary>
        /// <param name="column">
        /// The dot column, from 0 at the left.
        /// </param>
        /// <param name="row">
        /// The dot row, from 0 at the top.
        /// </param>
        /// <returns>
        /// True when the dot is ink; false outside the image or for an item that is not a bit image.
        /// </returns>
        public bool DotAt(int column, int row)
        {
            if (Dots == null || column < 0 || row < 0 || column >= DotColumns || row >= DotRows) return false;
            int rowBytes = (DotColumns + 7) / 8;
            return (Dots[row * rowBytes + (column >> 3)] & (0x80 >> (column & 7))) != 0;
        }
    }
}
