//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Media;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws what is around the keys of a keyboard whose look is known: the panel, the strip with the
    /// lamps, the stripes and the dark opening the keys stand in.
    /// </summary>
    internal static class KeyboardCase
    {
        /// <summary>
        /// Room between the outermost keys and the edge of the case, in pixels.
        /// </summary>
        public const double Margin = 26;

        private const double PanelMargin = 13;

        // The opening is a little larger than the key and its neighbours' gap.
        private const double Opening = 1.5;

        private static readonly IBrush s_openingBrush = new SolidColorBrush(Color.FromRgb(0x12, 0x11, 0x10));

        /// <summary>
        /// Draws the parts of the case that lie below the keys.
        /// </summary>
        /// <param name="canvas">
        /// The canvas the keys are placed on. The case reaches out over its sides.
        /// </param>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        /// <param name="look">
        /// The look.
        /// </param>
        /// <param name="unit">
        /// Pixels in one key unit.
        /// </param>
        /// <param name="size">
        /// The size of the area the keys and lamps cover.
        /// </param>
        public static void Draw(Canvas canvas, KeyboardLayout layout, KeyboardLook look, double unit, Size size)
        {
            int at = 0;
            Rect keys = new Rect(size);
            if (look.PanelColor != null) Add(canvas, ref at, new RectangleGeometry(keys.Inflate(PanelMargin), 6, 6), Brush(look.PanelColor));
            if (look.LampStripColor != null) DrawLampStrip(canvas, ref at, layout, look, unit, size.Width);
            DrawStripes(canvas, ref at, look, keys.Inflate(Margin));

            GeometryGroup openings = new GeometryGroup { FillRule = FillRule.NonZero };
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    if (key.Category == KeyCategory.Spacer) continue;
                    openings.Children.Add(new RectangleGeometry(new Rect((section.OriginColumn + key.Column) * unit, (section.OriginRow + key.Row) * unit,
                        key.Width * unit, key.Height * unit).Inflate(Opening), 3, 3));
                }
            }
            Add(canvas, ref at, openings, s_openingBrush);
        }

        private static void DrawLampStrip(Canvas canvas, ref int at, KeyboardLayout layout, KeyboardLook look, double unit, double width)
        {
            double first = double.MaxValue;
            double last = double.MinValue;
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                if (layout.Indicators[i].Placement != IndicatorPlacement.Standalone) continue;
                first = System.Math.Min(first, layout.Indicators[i].Row * unit);
                last = System.Math.Max(last, layout.Indicators[i].Row * unit);
            }
            if (last < first) return;
            const double Room = 8;
            const double LampHeight = 13;
            Add(canvas, ref at, new RectangleGeometry(new Rect(new Point(0, first - Room), new Point(width, last + LampHeight + Room)), 2, 2), Brush(look.LampStripColor!));
        }

        // Slanted stripes that run from the lower edge of the case up to its right edge.
        private static void DrawStripes(Canvas canvas, ref int at, KeyboardLook look, Rect outside)
        {
            const double StripeWidth = 17;
            const double Reach = 185;
            const double Slant = 0.8;
            double left = outside.Right - Reach;
            Geometry clip = new RectangleGeometry(outside, 10, 10);
            for (int i = 0; i < look.Stripes.Count; i++)
            {
                double foot = left + (i * StripeWidth);
                double up = Reach / Slant;
                StreamGeometry stripe = new StreamGeometry();
                using (StreamGeometryContext context = stripe.Open())
                {
                    context.BeginFigure(new Point(foot, outside.Bottom), isFilled: true);
                    context.LineTo(new Point(foot + StripeWidth, outside.Bottom));
                    context.LineTo(new Point(foot + StripeWidth + Reach, outside.Bottom - up));
                    context.LineTo(new Point(foot + Reach, outside.Bottom - up));
                    context.EndFigure(isClosed: true);
                }
                Add(canvas, ref at, stripe, Brush(look.Stripes[i])).Clip = clip;
            }
        }

        private static Path Add(Canvas canvas, ref int at, Geometry shape, IBrush brush)
        {
            Path drawn = new Path { Data = shape, Fill = brush, IsHitTestVisible = false };
            canvas.Children.Insert(at++, drawn);
            return drawn;
        }

        private static SolidColorBrush Brush(string colour) => new SolidColorBrush(Color.Parse(colour));
    }
}
