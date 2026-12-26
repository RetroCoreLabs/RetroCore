//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Paints a <see cref="BusActivityMap"/> as a grid of cells: one pixel per cell in a square-ish
    /// bitmap, scaled up to fill the control without smoothing. Colour says which kind of access
    /// dominates the cell, brightness says how recently it happened; a cell that was touched but has
    /// cooled stays dimly lit so the "ever touched" picture survives.
    /// </summary>
    /// <remarks>
    /// Imperative code-behind by design: this is a render loop, not a view model. It owns the pixel
    /// buffer and the bitmap; the window hands it a map and a filter mask and calls
    /// <see cref="Repaint"/> on its timer.
    /// </remarks>
    public sealed class BusActivityHeatmapControl : Control
    {
        /// <summary>Brightness of a touched cell with no heat left, out of 255.</summary>
        private const int ColdFloor = 72;

        /// <summary>
        /// Legend colours, one per <see cref="BusActivityKind"/> in dense-index order. These carry
        /// meaning (red is a write, green is a read), so they are literal and not themed, the same
        /// as drive LEDs and VU meters; the window's legend names each one.
        /// </summary>
        private static readonly uint[] KindColours =
        {
            0x3FB950, // read      green
            0xFF5370, // write     red
            0x4FA3FF, // fetch     blue
            0xE8C34A, // I/O read  yellow
            0xFF9A3C, // I/O write orange
            0xD56CFF, // DMA       purple
            0x2FD6D6, // control   cyan
            0xE0E0E0, // data      white
            0xFFD479, // command   amber
        };

        private BusActivityMap? _map;
        private int _mask;
        private uint[] _pixels = Array.Empty<uint>();
        private WriteableBitmap? _bitmap;
        private int _gridWidth;
        private int _gridHeight;
        private Rect _drawn;

        /// <summary>Build the control with pixel-exact scaling.</summary>
        public BusActivityHeatmapControl()
        {
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
            MinWidth = 128;
            MinHeight = 128;
        }

        /// <summary>Cells across the grid.</summary>
        public int GridWidth
        {
            get { return _gridWidth; }
        }

        /// <summary>Cells down the grid.</summary>
        public int GridHeight
        {
            get { return _gridHeight; }
        }

        /// <summary>The brush for a kind, for legends and filter labels.</summary>
        /// <param name="kind">One kind.</param>
        /// <returns>A solid brush in the heat map's colour for that kind.</returns>
        public static IBrush LegendBrush(BusActivityKind kind)
        {
            int index = BusActivityKinds.IndexOf(kind);
            uint rgb = index < 0 ? 0x808080u : KindColours[index];
            return new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }

        /// <summary>Paint from another map (or none) with a kind filter.</summary>
        /// <param name="map">The map, or null to clear.</param>
        /// <param name="kindMask">Kinds to show.</param>
        public void SetMap(BusActivityMap? map, int kindMask)
        {
            _map = map;
            _mask = kindMask;

            if (map == null)
            {
                _pixels = Array.Empty<uint>();
                _gridWidth = 0;
                _gridHeight = 0;
                _bitmap = null;
                InvalidateVisual();
                return;
            }

            // Smallest power-of-two width whose square holds every cell, then as many rows as needed.
            int width = 1;
            while ((long)width * width < map.CellCount) width <<= 1;
            _gridWidth = width;
            _gridHeight = (map.CellCount + width - 1) / width;
            _pixels = new uint[_gridWidth * _gridHeight];
            _bitmap = new WriteableBitmap(new PixelSize(_gridWidth, _gridHeight), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Repaint();
        }

        /// <summary>Recompute every cell's colour from the map and push it to the bitmap.</summary>
        public void Repaint()
        {
            BusActivityMap? map = _map;
            if (map == null || _bitmap == null) return;

            ReadOnlySpan<byte> heat = map.Heat;
            int cells = map.CellCount;
            for (int cell = 0; cell < cells; cell++)
            {
                _pixels[cell] = ColourOf(map, cell, heat[cell]);
            }

            for (int i = cells; i < _pixels.Length; i++) _pixels[i] = 0xFF000000;

            Upload();
            InvalidateVisual();
        }

        /// <summary>The ARGB pixel painted for a cell. 0 when no map is set.</summary>
        /// <param name="cell">Cell index.</param>
        /// <returns>The pixel.</returns>
        public uint PixelOfCell(int cell)
        {
            return cell >= 0 && cell < _pixels.Length ? _pixels[cell] : 0;
        }

        /// <summary>The cell under a point in this control's coordinates, or -1 outside the drawn grid.</summary>
        /// <param name="point">A point in control coordinates.</param>
        /// <returns>Cell index or -1.</returns>
        public int CellAt(Point point)
        {
            if (_map == null || _drawn.Width <= 0 || _drawn.Height <= 0) return -1;
            if (!_drawn.Contains(point)) return -1;
            int x = (int)((point.X - _drawn.X) / _drawn.Width * _gridWidth);
            int y = (int)((point.Y - _drawn.Y) / _drawn.Height * _gridHeight);
            if (x < 0 || y < 0 || x >= _gridWidth || y >= _gridHeight) return -1;
            int cell = y * _gridWidth + x;
            return cell < _map.CellCount ? cell : -1;
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (_bitmap == null || _gridWidth == 0 || _gridHeight == 0)
            {
                _drawn = default;
                return;
            }

            // Fit the grid into the control, keeping cells square, centred.
            double scale = Math.Min(Bounds.Width / _gridWidth, Bounds.Height / _gridHeight);
            if (scale <= 0) return;
            double w = _gridWidth * scale;
            double h = _gridHeight * scale;
            _drawn = new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
            context.DrawImage(_bitmap, new Rect(0, 0, _gridWidth, _gridHeight), _drawn);
        }

        /// <summary>Colour for one cell: dominant kind's hue at the cell's brightness; black when nothing in the mask touched it.</summary>
        /// <param name="map">The map.</param>
        /// <param name="cell">Cell index.</param>
        /// <param name="heat">Cell heat.</param>
        /// <returns>An opaque BGRA pixel.</returns>
        private uint ColourOf(BusActivityMap map, int cell, byte heat)
        {
            BusActivityKind kind = map.DominantKind(cell, _mask);
            if (kind == BusActivityKind.None) return 0xFF000000;

            int index = BusActivityKinds.IndexOf(kind);
            uint rgb = index < 0 ? 0x808080u : KindColours[index];
            int level = ColdFloor + (255 - ColdFloor) * heat / 255;

            uint r = ((rgb >> 16) & 0xFF) * (uint)level / 255;
            uint g = ((rgb >> 8) & 0xFF) * (uint)level / 255;
            uint b = (rgb & 0xFF) * (uint)level / 255;
            return 0xFF000000 | (r << 16) | (g << 8) | b;
        }

        /// <summary>Copy the pixel buffer into the bitmap, row by row to honour its stride.</summary>
        private unsafe void Upload()
        {
            if (_bitmap == null) return;
            using (ILockedFramebuffer locked = _bitmap.Lock())
            {
                int rowBytes = locked.RowBytes;
                byte* destBase = (byte*)locked.Address;
                int srcRowBytes = _gridWidth * 4;
                fixed (uint* srcBase = _pixels)
                {
                    for (int y = 0; y < _gridHeight; y++)
                    {
                        byte* srcRow = (byte*)(srcBase + (y * _gridWidth));
                        byte* destRow = destBase + (y * rowBytes);
                        Buffer.MemoryCopy(srcRow, destRow, rowBytes, srcRowBytes);
                    }
                }
            }
        }
    }
}
