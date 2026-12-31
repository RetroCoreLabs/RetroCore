//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Media;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The outlines of keys and of the symbols printed on them, such as arrows. Symbols are drawn as
    /// shapes, so they look the same with every font.
    /// </summary>
    internal static class KeyShapes
    {
        private const double CornerRadius = 4;

        /// <summary>
        /// Says whether a print consists only of symbols that are drawn as shapes.
        /// </summary>
        /// <param name="text">
        /// The print; a line break puts what follows on the next line.
        /// </param>
        /// <returns>
        /// True when every character has a shape.
        /// </returns>
        public static bool IsSymbols(string text)
        {
            bool any = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') continue;
                if (!IsSymbol(text[i])) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Draws symbols beside each other, and under each other after a line break.
        /// </summary>
        /// <param name="text">
        /// The symbols.
        /// </param>
        /// <param name="size">
        /// The height and width of one symbol.
        /// </param>
        /// <returns>
        /// The shape, with its top left corner at 0, 0.
        /// </returns>
        public static Geometry Symbols(string text, double size)
        {
            StreamGeometry shape = new StreamGeometry();
            using StreamGeometryContext context = shape.Open();
            double x = 0;
            double y = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    x = 0;
                    y += size;
                    continue;
                }
                AddSymbol(new Pen(context, x, y, size), text[i]);
                x += size * 1.15;
            }
            return shape;
        }

        /// <summary>
        /// Makes the outline of a key: a rectangle with round corners, or an L when a corner is taken out.
        /// </summary>
        /// <param name="width">
        /// The key's width in pixels.
        /// </param>
        /// <param name="height">
        /// The key's height in pixels.
        /// </param>
        /// <param name="shape">
        /// The key's shape, or null for a rectangle.
        /// </param>
        /// <param name="unit">
        /// Pixels in one key unit.
        /// </param>
        /// <returns>
        /// The outline.
        /// </returns>
        public static Geometry Cap(double width, double height, KeyShape? shape, double unit)
        {
            if (shape == null || shape.CutWidth <= 0 || shape.CutHeight <= 0)
            {
                return new RectangleGeometry(new Rect(0, 0, width, height), CornerRadius, CornerRadius);
            }

            double cutX = shape.CutWidth * unit;
            double cutY = shape.CutHeight * unit;
            // The L with its top left corner taken out, clockwise; the other corners are its mirror images.
            Point[] corners =
            {
                new Point(cutX, 0), new Point(width, 0), new Point(width, height), new Point(0, height),
                new Point(0, cutY), new Point(cutX, cutY),
            };
            bool right = shape.CutCorner == KeyCorner.TopRight || shape.CutCorner == KeyCorner.BottomRight;
            bool bottom = shape.CutCorner == KeyCorner.BottomLeft || shape.CutCorner == KeyCorner.BottomRight;
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new Point(right ? width - corners[i].X : corners[i].X, bottom ? height - corners[i].Y : corners[i].Y);
            }

            StreamGeometry outline = new StreamGeometry();
            using StreamGeometryContext context = outline.Open();
            for (int i = 0; i < corners.Length; i++)
            {
                Point corner = corners[i];
                Point from = Towards(corner, corners[(i + corners.Length - 1) % corners.Length]);
                Point to = Towards(corner, corners[(i + 1) % corners.Length]);
                if (i == 0) context.BeginFigure(from, isFilled: true);
                else context.LineTo(from);
                context.QuadraticBezierTo(corner, to);
            }
            context.EndFigure(isClosed: true);
            return outline;
        }

        /// <summary>
        /// Finds the part of a key its print goes on: beside the corner taken out of an L.
        /// </summary>
        /// <param name="width">
        /// The key's width in pixels.
        /// </param>
        /// <param name="height">
        /// The key's height in pixels.
        /// </param>
        /// <param name="shape">
        /// The key's shape, or null for a rectangle.
        /// </param>
        /// <param name="unit">
        /// Pixels in one key unit.
        /// </param>
        /// <returns>
        /// The rectangle for the print.
        /// </returns>
        public static Rect PrintArea(double width, double height, KeyShape? shape, double unit)
        {
            if (shape == null || shape.CutWidth <= 0 || shape.CutHeight <= 0) return new Rect(0, 0, width, height);
            double cut = shape.CutWidth * unit;
            bool left = shape.CutCorner == KeyCorner.TopLeft || shape.CutCorner == KeyCorner.BottomLeft;
            return new Rect(left ? cut : 0, 0, width - cut, height);
        }

        private static Point Towards(Point from, Point to)
        {
            Vector way = to - from;
            return from + (way * (CornerRadius / way.Length));
        }

        private static bool IsSymbol(char c)
        {
            switch (c)
            {
                case '\u2190': case '\u2191': case '\u2192': case '\u2193':     // arrows
                case '\u25C4': case '\u25B2': case '\u25BA': case '\u25BC':     // solid triangles
                case '\u21E4': case '\u21E5':                                   // tab to the left and right
                case '\u21B5': case '\u21E7': case '\u2302':                    // new line, Shift, house
                case '\u21E6': case '\u21E8': case '\u21E9':                   // hollow arrows
                case '\u2196': case '\u21DF': case '\u2B91':                   // up to the left, line feed, new paragraph
                case '\u23B5': case '\u3030': case '\u2C65':                   // space, zigzag, small a struck out
                    return true;
                default:
                    return false;
            }
        }

        // Places are parts of the symbol's square, from its top left corner.
        private static void AddSymbol(Pen p, char c)
        {
            switch (c)
            {
                case '\u2190':
                    p.Line(1, 0.5, 0.3, 0.5);
                    p.Solid(0, 0.5, 0.38, 0.25, 0.38, 0.75);
                    break;
                case '\u2192':
                    p.Line(0, 0.5, 0.7, 0.5);
                    p.Solid(1, 0.5, 0.62, 0.25, 0.62, 0.75);
                    break;
                case '\u2191':
                    p.Line(0.5, 1, 0.5, 0.3);
                    p.Solid(0.5, 0, 0.25, 0.38, 0.75, 0.38);
                    break;
                case '\u2193':
                    p.Line(0.5, 0, 0.5, 0.7);
                    p.Solid(0.5, 1, 0.25, 0.62, 0.75, 0.62);
                    break;
                case '\u25C4':
                    p.Solid(0.05, 0.5, 0.95, 0.1, 0.95, 0.9);
                    break;
                case '\u25BA':
                    p.Solid(0.95, 0.5, 0.05, 0.1, 0.05, 0.9);
                    break;
                case '\u25B2':
                    p.Solid(0.5, 0.1, 0.05, 0.9, 0.95, 0.9);
                    break;
                case '\u25BC':
                    p.Solid(0.5, 0.9, 0.05, 0.1, 0.95, 0.1);
                    break;
                case '\u21E4':
                    p.Line(1, 0.5, 0.35, 0.5);
                    p.Solid(0.12, 0.5, 0.45, 0.28, 0.45, 0.72);
                    p.Line(0.05, 0.2, 0.05, 0.8);
                    break;
                case '\u21E5':
                    p.Line(0, 0.5, 0.65, 0.5);
                    p.Solid(0.88, 0.5, 0.55, 0.28, 0.55, 0.72);
                    p.Line(0.95, 0.2, 0.95, 0.8);
                    break;
                case '\u21B5':
                    p.Line(0.92, 0.15, 0.92, 0.65);
                    p.Line(0.97, 0.65, 0.3, 0.65);
                    p.Solid(0, 0.65, 0.38, 0.42, 0.38, 0.88);
                    break;
                case '\u21E7':
                    p.Outline(0.5, 0.05, 0.95, 0.5, 0.7, 0.5, 0.7, 0.95, 0.3, 0.95, 0.3, 0.5, 0.05, 0.5);
                    break;
                case '\u21E9':
                    p.Outline(0.5, 0.95, 0.95, 0.5, 0.7, 0.5, 0.7, 0.05, 0.3, 0.05, 0.3, 0.5, 0.05, 0.5);
                    break;
                case '\u21E6':
                    p.Outline(0.05, 0.5, 0.5, 0.95, 0.5, 0.7, 0.95, 0.7, 0.95, 0.3, 0.5, 0.3, 0.5, 0.05);
                    break;
                case '\u21E8':
                    p.Outline(0.95, 0.5, 0.5, 0.95, 0.5, 0.7, 0.05, 0.7, 0.05, 0.3, 0.5, 0.3, 0.5, 0.05);
                    break;
                case '\u2196':
                    p.Line(0.95, 0.95, 0.25, 0.25);
                    p.Solid(0.05, 0.05, 0.5, 0.2, 0.2, 0.5);
                    break;
                case '\u21DF':
                    // A line down through three bars (photograph of an ND 246 keyboard, as the next four).
                    p.Line(0.5, 0, 0.5, 0.75);
                    p.Solid(0.5, 1, 0.32, 0.7, 0.68, 0.7);
                    p.Line(0.1, 0.18, 0.9, 0.18);
                    p.Line(0.1, 0.36, 0.9, 0.36);
                    p.Line(0.1, 0.54, 0.9, 0.54);
                    break;
                case '\u2B91':
                    p.Outline(0.9, 0.06, 0.1, 0.06, 0.1, 0.8, 0.6, 0.8, 0.6, 0.95, 0.95, 0.67, 0.6, 0.4, 0.6, 0.54, 0.36, 0.54, 0.36, 0.32, 0.9, 0.32);
                    break;
                case '\u23B5':
                    p.Line(0.08, 0.45, 0.08, 0.75);
                    p.Line(0.02, 0.75, 0.98, 0.75);
                    p.Line(0.92, 0.45, 0.92, 0.75);
                    break;
                case '\u3030':
                    p.Line(0, 0.8, 0.2, 0.2);
                    p.Line(0.2, 0.2, 0.35, 0.8);
                    p.Line(0.35, 0.8, 0.52, 0.2);
                    p.Line(0.52, 0.2, 0.68, 0.8);
                    p.Line(0.68, 0.8, 0.83, 0.2);
                    p.Line(0.83, 0.2, 1, 0.8);
                    break;
                case '\u2C65':
                    p.Outline(0.65, 0.65, 0.58, 0.83, 0.42, 0.9, 0.26, 0.83, 0.19, 0.65, 0.26, 0.47, 0.42, 0.4, 0.58, 0.47);
                    p.Line(0.67, 0.38, 0.67, 0.92);
                    p.Line(0.92, 0.1, 0.12, 0.98);
                    break;
                case '\u2302':
                    p.Outline(0.5, 0.05, 0.95, 0.5, 0.8, 0.5, 0.8, 0.95, 0.2, 0.95, 0.2, 0.5, 0.05, 0.5);
                    break;
            }
        }

        // Adds the parts of one symbol to a shape. Lines are narrow solid bars, so that the whole symbol
        // is one filled shape in one colour.
        private readonly struct Pen
        {
            private const double Thickness = 0.12;

            private readonly StreamGeometryContext _context;
            private readonly double _x;
            private readonly double _y;
            private readonly double _size;

            public Pen(StreamGeometryContext context, double x, double y, double size)
            {
                _context = context;
                _x = x;
                _y = y;
                _size = size;
            }

            public void Line(double x1, double y1, double x2, double y2)
            {
                Vector way = new Vector(x2 - x1, y2 - y1);
                Vector side = new Vector(-way.Y, way.X) * (Thickness / 2 / way.Length);
                Solid(x1 + side.X, y1 + side.Y, x2 + side.X, y2 + side.Y, x2 - side.X, y2 - side.Y, x1 - side.X, y1 - side.Y);
            }

            // Each side of a closed figure as a bar.
            public void Outline(params double[] xy)
            {
                for (int i = 0; i < xy.Length; i += 2)
                {
                    int next = (i + 2) % xy.Length;
                    Line(xy[i], xy[i + 1], xy[next], xy[next + 1]);
                }
            }

            public void Solid(params double[] xy)
            {
                // All figures run the same way round, so that where two lie over each other stays filled.
                double area = 0;
                for (int i = 0; i < xy.Length; i += 2)
                {
                    int next = (i + 2) % xy.Length;
                    area += (xy[i] * xy[next + 1]) - (xy[next] * xy[i + 1]);
                }
                int points = xy.Length / 2;
                _context.SetFillRule(FillRule.NonZero);
                for (int i = 0; i < points; i++)
                {
                    int at = 2 * (area >= 0 ? i : points - 1 - i);
                    Point point = new Point(_x + (xy[at] * _size), _y + (xy[at + 1] * _size));
                    if (i == 0) _context.BeginFigure(point, isFilled: true);
                    else _context.LineTo(point);
                }
                _context.EndFigure(isClosed: true);
            }
        }
    }
}
