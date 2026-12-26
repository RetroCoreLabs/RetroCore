//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// One sheet of paper a printer model has printed: its size, the printer's dot resolution, and
    /// the things placed on it.
    /// </summary>
    /// <remarks>
    /// <para><b>Units.</b> Every position and size is in points, 1/72 inch, measured from the TOP
    /// LEFT corner of the sheet with y growing downwards, the way the paper leaves the printer. A
    /// writer that counts from the bottom (PDF) turns it round itself.</para>
    /// <para><b>The items</b> (<see cref="PrinterPageItem"/>): a text run with font, size and style,
    /// a bit image (dots, one bit each), and a filled rectangle. Every printer model, from a plain
    /// text printer to a laser printer, puts its output into this one shape, so every output
    /// (PDF folder, drawn window) reads one shape.</para>
    /// <para><b>Threads.</b> The printer model adds items on the machine's thread while a drawn
    /// window may read the page in progress on the UI thread. <see cref="Add"/> and
    /// <see cref="Snapshot"/> take the same lock, so a reader on another thread takes a
    /// <see cref="Snapshot"/> and draws that; <see cref="Items"/> is for the thread that prints.
    /// <see cref="Revision"/> tells a reader whether anything was added since its last look.</para>
    /// </remarks>
    public sealed class PrinterPage
    {
        // ── Fields ──

        private readonly List<PrinterPageItem> _items = new List<PrinterPageItem>();

        // Held by Add and Snapshot, so a page in progress can be copied from another thread.
        private readonly object _gate = new object();

        // Counts the items added; read without the lock by a window checking for changes.
        private int _revision;

        // ── Constants ──

        /// <summary>
        /// Points per inch: the unit every size and position on a page is given in.
        /// </summary>
        public const double PointsPerInch = 72.0;

        /// <summary>
        /// US Letter width, 8.5 inches, in points.
        /// </summary>
        public const double LetterWidth = 612.0;

        /// <summary>
        /// US Letter height, 11 inches, in points.
        /// </summary>
        public const double LetterHeight = 792.0;

        /// <summary>
        /// A4 width, 210 mm, in points.
        /// </summary>
        public const double A4Width = 595.276;

        /// <summary>
        /// A4 height, 297 mm, in points.
        /// </summary>
        public const double A4Height = 841.89;

        // ── Constructors ──

        /// <summary>
        /// Builds an empty page.
        /// </summary>
        /// <param name="number">
        /// The page's number within its print job, from 1.
        /// </param>
        /// <param name="width">
        /// The paper width in points.
        /// </param>
        /// <param name="height">
        /// The paper height in points.
        /// </param>
        /// <param name="dotsPerInchX">
        /// The printer's horizontal dot resolution (dots per inch); 0 when it prints no dots.
        /// </param>
        /// <param name="dotsPerInchY">
        /// The printer's vertical dot resolution (dots per inch); 0 when it prints no dots.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="width"/> or <paramref name="height"/> is not above 0, or a
        /// resolution is below 0.
        /// </exception>
        public PrinterPage(int number, double width, double height, int dotsPerInchX, int dotsPerInchY)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "A page must have a width.");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "A page must have a height.");
            if (dotsPerInchX < 0) throw new ArgumentOutOfRangeException(nameof(dotsPerInchX));
            if (dotsPerInchY < 0) throw new ArgumentOutOfRangeException(nameof(dotsPerInchY));
            Number = number;
            Width = width;
            Height = height;
            DotsPerInchX = dotsPerInchX;
            DotsPerInchY = dotsPerInchY;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the page's number within its print job, from 1.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// Gets the paper width in points.
        /// </summary>
        public double Width { get; }

        /// <summary>
        /// Gets the paper height in points.
        /// </summary>
        public double Height { get; }

        /// <summary>
        /// Gets the printer's horizontal dot resolution in dots per inch (0 when it prints no dots).
        /// </summary>
        public int DotsPerInchX { get; }

        /// <summary>
        /// Gets the printer's vertical dot resolution in dots per inch (0 when it prints no dots).
        /// </summary>
        public int DotsPerInchY { get; }

        /// <summary>
        /// Gets the things placed on the page, in the order they were printed.
        /// </summary>
        public IReadOnlyList<PrinterPageItem> Items => _items;

        /// <summary>
        /// Gets a value indicating whether nothing has been placed on the page.
        /// </summary>
        public bool IsEmpty => _items.Count == 0;

        /// <summary>
        /// Gets a number that goes up by one with every item placed, for a reader on another thread
        /// that wants to know whether the page changed since it last looked.
        /// </summary>
        public int Revision => Volatile.Read(ref _revision);

        // ── Public methods ──

        /// <summary>
        /// Places an item on the page.
        /// </summary>
        /// <param name="item">
        /// The item.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="item"/> is null.
        /// </exception>
        public void Add(PrinterPageItem item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            lock (_gate)
            {
                _items.Add(item);
                Volatile.Write(ref _revision, _revision + 1);
            }
        }

        /// <summary>
        /// Copies the page as it is now: the same number, size and resolution, and the items placed
        /// so far. Safe to call from another thread while the printer model is still adding items.
        /// </summary>
        /// <returns>
        /// A new page that later items do not change.
        /// </returns>
        public PrinterPage Snapshot()
        {
            PrinterPage copy = new PrinterPage(Number, Width, Height, DotsPerInchX, DotsPerInchY);
            lock (_gate)
            {
                // An item does not change once it is built, so the copy shares them.
                copy._items.AddRange(_items);
                copy._revision = _revision;
            }
            return copy;
        }
    }
}
