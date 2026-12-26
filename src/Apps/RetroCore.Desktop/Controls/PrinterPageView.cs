//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using RetroCore.Abstractions.Printing;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws one printed page at its real paper size times a zoom: the white sheet, its text runs,
    /// bit images and filled rectangles, placed where the page model puts them.
    /// </summary>
    /// <remarks>
    /// <para>Only the Avalonia drawing calls live here. Every number (the screen size of a point,
    /// the stand-in font's width, the underline, the dots of a bit image) comes from the shared
    /// <see cref="PrinterPageDrawing"/>, which the PDF writer uses too.</para>
    /// <para>The page it is given must not change while it is shown: the printer window hands it
    /// a finished page or a <see cref="PrinterPage.Snapshot"/> of the page in progress.</para>
    /// </remarks>
    public sealed class PrinterPageView : Control
    {
        // ── Fields ──

        // Paper and ink are deliberately NOT themed: this is the printed sheet, not the app's
        // chrome, and white paper with black ink is what the printout looks like under every theme.
        private static readonly IBrush s_paper = Brushes.White;
        private static readonly IBrush s_ink = Brushes.Black;

        // The stand-in font (see PrinterPageDrawing): the host's Courier, with the usual
        // monospaced fallbacks for a system without it.
        private static readonly FontFamily s_courier = new FontFamily("Courier New, Courier, Liberation Mono, Cousine, monospace");

        // One bitmap per bit image, built the first time it is drawn. A snapshot of the page in
        // progress shares its items with the one before, so a bitmap is kept while its item is
        // still on the page shown. The list holds the same items as the dictionary's keys, so they
        // can be walked without an enumerator.
        private readonly Dictionary<PrinterPageItem, WriteableBitmap> _bitmaps = new Dictionary<PrinterPageItem, WriteableBitmap>();
        private readonly List<PrinterPageItem> _bitmapItems = new List<PrinterPageItem>();

        private PrinterPage? _page;
        private double _zoom = 1.0;

        // ── Constants ──

        // Bgra8888 pixel values for a dot of ink and for no dot: opaque black, fully see-through.
        private const uint InkPixel = 0xFF000000;
        private const uint BlankPixel = 0x00000000;

        // ── Properties ──

        /// <summary>
        /// Gets the page drawn, or null when there is none.
        /// </summary>
        public PrinterPage? Page => _page;

        /// <summary>
        /// Gets the zoom, 1 for the real paper size.
        /// </summary>
        public double Zoom => _zoom;

        /// <summary>
        /// Gets the screen pixels one point of paper takes at the zoom.
        /// </summary>
        public double PixelsPerPoint => PrinterPageDrawing.PixelsPerPoint(_zoom);

        // ── Public methods ──

        /// <summary>
        /// Shows a page.
        /// </summary>
        /// <param name="page">
        /// The page, or null to show nothing; it must not change while shown.
        /// </param>
        public void SetPage(PrinterPage? page)
        {
            if (ReferenceEquals(page, _page))
            {
                return;
            }
            _page = page;
            DropBitmapsNotOn(page);
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <summary>
        /// Sets the zoom.
        /// </summary>
        /// <param name="zoom">
        /// The zoom, 1 for the real paper size.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="zoom"/> is not above 0.
        /// </exception>
        public void SetZoom(double zoom)
        {
            if (zoom <= 0) throw new ArgumentOutOfRangeException(nameof(zoom), "A zoom must be above 0.");
            if (zoom == _zoom)
            {
                return;
            }
            _zoom = zoom;
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            PrinterPage? page = _page;
            if (page == null)
            {
                return;
            }
            double scale = PixelsPerPoint;
            context.FillRectangle(s_paper, new Rect(0, 0, page.Width * scale, page.Height * scale));

            IReadOnlyList<PrinterPageItem> items = page.Items;
            for (int i = 0; i < items.Count; i++)
            {
                PrinterPageItem item = items[i];
                switch (item.Kind)
                {
                    case PrinterPageItemKind.Text:
                        DrawText(context, item, scale);
                        break;

                    case PrinterPageItemKind.BitImage:
                        DrawBitImage(context, item, scale);
                        break;

                    case PrinterPageItemKind.FilledRectangle:
                        context.FillRectangle(s_ink, new Rect(item.X * scale, item.Y * scale, item.Width * scale, item.Height * scale));
                        break;
                }
            }
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size availableSize)
        {
            PrinterPage? page = _page;
            if (page == null)
            {
                return default;
            }
            double scale = PixelsPerPoint;
            return new Size(page.Width * scale, page.Height * scale);
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            DropBitmapsNotOn(null);
        }

        // ── Private methods ──

        // A text run in the stand-in font, its baseline at the item's Y.
        private static void DrawText(DrawingContext context, PrinterPageItem item, double scale)
        {
            if (item.Text.Length > 0)
            {
                Typeface typeface = new Typeface(s_courier,
                    (item.Style & PrinterTextStyle.Italic) != 0 ? FontStyle.Italic : FontStyle.Normal,
                    (item.Style & PrinterTextStyle.Bold) != 0 ? FontWeight.Bold : FontWeight.Normal);
                FormattedText text = new FormattedText(item.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    typeface, item.FontSize * scale, s_ink);
                // FormattedText is placed by the top of its line; the page model gives the baseline.
                context.DrawText(text, new Point(item.X * scale, item.Y * scale - text.Baseline));
            }
            if (PrinterPageDrawing.TryGetUnderline(item, out double x, out double top, out double width, out double height))
            {
                context.FillRectangle(s_ink, new Rect(x * scale, top * scale, width * scale, height * scale));
            }
        }

        // A bit image: one bitmap pixel per dot, stretched over the item's rectangle without
        // smoothing, so every dot stays a sharp square as on the paper.
        private void DrawBitImage(DrawingContext context, PrinterPageItem item, double scale)
        {
            WriteableBitmap bitmap = BitmapFor(item);
            Rect source = new Rect(0, 0, item.DotColumns, item.DotRows);
            Rect target = new Rect(item.X * scale, item.Y * scale, item.Width * scale, item.Height * scale);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                context.DrawImage(bitmap, source, target);
            }
        }

        // The bitmap of a bit image, built from its dots the first time it is drawn.
        private WriteableBitmap BitmapFor(PrinterPageItem item)
        {
            if (_bitmaps.TryGetValue(item, out WriteableBitmap? cached))
            {
                return cached;
            }
            WriteableBitmap bitmap = new WriteableBitmap(new PixelSize(item.DotColumns, item.DotRows), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (ILockedFramebuffer buffer = bitmap.Lock())
            {
                uint[] pixels = new uint[item.DotColumns * item.DotRows];
                PrinterPageDrawing.FillBitImagePixels(item, pixels, InkPixel, BlankPixel);
                unsafe
                {
                    // Row by row: the framebuffer's rows may be wider than the image.
                    for (int row = 0; row < item.DotRows; row++)
                    {
                        Span<uint> target = new Span<uint>((byte*)buffer.Address + row * buffer.RowBytes, item.DotColumns);
                        pixels.AsSpan(row * item.DotColumns, item.DotColumns).CopyTo(target);
                    }
                }
            }
            _bitmaps[item] = bitmap;
            _bitmapItems.Add(item);
            return bitmap;
        }

        // Frees the bitmaps of the items that are not on the page (all of them for null).
        private void DropBitmapsNotOn(PrinterPage? page)
        {
            for (int i = _bitmapItems.Count - 1; i >= 0; i--)
            {
                PrinterPageItem item = _bitmapItems[i];
                if (page != null && IsOn(page, item))
                {
                    continue;
                }
                _bitmaps[item].Dispose();
                _bitmaps.Remove(item);
                _bitmapItems.RemoveAt(i);
            }
        }

        // True when the item is one of the page's items (the same object).
        private static bool IsOn(PrinterPage page, PrinterPageItem item)
        {
            IReadOnlyList<PrinterPageItem> items = page.Items;
            for (int i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i], item))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
