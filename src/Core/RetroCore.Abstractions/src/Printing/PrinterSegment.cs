//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>Whether a <see cref="PrinterSegment"/> holds a line of text or a bit-image graphics strip.</summary>
    public enum PrinterSegmentKind
    {
        /// <summary>A line of printed text.</summary>
        Text,

        /// <summary>A dot-matrix bit-image strip (7 dots tall, one byte per column).</summary>
        Graphics
    }

    /// <summary>
    /// One element of a captured printout, in print order — either a text line or a
    /// dot-matrix graphics strip. A printer that mixes text and bit-image graphics
    /// (Commodore MPS-801/803) emits a sequence of these; <see cref="PrinterPdf"/>
    /// renders them top-to-bottom preserving order.
    /// </summary>
    /// <remarks>
    /// A graphics strip is <see cref="GraphicsHeight"/> dots tall (7 for the MPS
    /// printers). Each entry of <see cref="Columns"/> is one vertical column: bit 0 is
    /// the TOP dot, bit 6 the bottom — the MPS-803 bit-image layout. A set bit is ink.
    /// </remarks>
    public readonly struct PrinterSegment
    {
        /// <summary>The number of vertical dots in a graphics strip (MPS bit-image = 7).</summary>
        public const int GraphicsHeight = 7;

        private PrinterSegment(PrinterSegmentKind kind, string text, byte[]? columns)
        {
            Kind = kind;
            Text = text;
            Columns = columns;
        }

        /// <summary>Whether this segment is text or graphics.</summary>
        public PrinterSegmentKind Kind { get; }

        /// <summary>The text (valid when <see cref="Kind"/> is <see cref="PrinterSegmentKind.Text"/>).</summary>
        public string Text { get; }

        /// <summary>The bit-image columns (valid when <see cref="Kind"/> is <see cref="PrinterSegmentKind.Graphics"/>); one byte per column, bit 0 = top dot.</summary>
        public byte[]? Columns { get; }

        /// <summary>Create a text segment.</summary>
        /// <param name="text">The line of text.</param>
        /// <returns>The segment.</returns>
        public static PrinterSegment ForText(string text)
        {
            return new PrinterSegment(PrinterSegmentKind.Text, text ?? string.Empty, null);
        }

        /// <summary>Create a graphics segment from a run of bit-image columns.</summary>
        /// <param name="columns">One byte per column; bit 0 is the top dot, bit 6 the bottom.</param>
        /// <returns>The segment.</returns>
        public static PrinterSegment ForGraphics(byte[] columns)
        {
            return new PrinterSegment(PrinterSegmentKind.Graphics, string.Empty, columns ?? System.Array.Empty<byte>());
        }
    }
}
