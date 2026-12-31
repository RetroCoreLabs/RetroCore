//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Media;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// A moulded key cap as seen from above: its sloping sides, its front and its top, each in its own
    /// shade of the key's colour.
    /// </summary>
    internal sealed class KeyCap
    {
        /// <summary>
        /// The style class of the light on the top of a key.
        /// </summary>
        public const string GlossClass = "keygloss";

        // How light each face is: the light falls from the upper left, as on the photographs.
        private const double FootShade = 0.80;
        private const double LeftShade = 0.90;
        private const double RightShade = 0.72;
        private const double EdgeShade = 0.55;

        private readonly List<(Path Face, double Shade)> _faces = new List<(Path, double)>();
        private readonly Path _outline;

        /// <summary>
        /// Draws a cap.
        /// </summary>
        /// <param name="on">
        /// The canvas of the key.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="width">
        /// The key's width in pixels.
        /// </param>
        /// <param name="height">
        /// The key's height in pixels.
        /// </param>
        /// <param name="unit">
        /// Pixels in one key unit.
        /// </param>
        /// <param name="slopes">
        /// The width of the sloping sides as seen from above.
        /// </param>
        public KeyCap(Canvas on, KeyDefinition key, double width, double height, double unit, Thickness slopes)
        {
            Geometry outline = KeyShapes.Cap(width, height, key.Shape, unit);
            _outline = Face(on, outline, FootShade);
            _outline.StrokeThickness = 0.8;
            if (key.Shape == null || key.Shape.CutWidth <= 0)
            {
                // The corners of the sides meet those of the top.
                double low = height - slopes.Bottom;
                Face(on, Side(new Point(0, 0), new Point(slopes.Left + 2, slopes.Top + 2), new Point(slopes.Left + 2, low - 2), new Point(0, height)), LeftShade).Clip = outline;
                Face(on, Side(new Point(width, 0), new Point(width - slopes.Right - 2, slopes.Top + 2), new Point(width - slopes.Right - 2, low - 2), new Point(width, height)), RightShade).Clip = outline;
            }
            Geometry top = KeyShapes.Top(width, height, key.Shape, unit, slopes);
            Face(on, top, 1);
            Path gloss = new Path { Data = top, Fill = s_gloss, Stroke = s_rim, StrokeThickness = 0.7, IsHitTestVisible = false };
            gloss.Classes.Add(GlossClass);
            on.Children.Add(gloss);
        }

        /// <summary>
        /// Paints the cap.
        /// </summary>
        /// <param name="colour">
        /// The colour of the plastic.
        /// </param>
        public void Paint(Color colour)
        {
            for (int i = 0; i < _faces.Count; i++) _faces[i].Face.Fill = new SolidColorBrush(Shaded(colour, _faces[i].Shade));
            _outline.Stroke = new SolidColorBrush(Shaded(colour, EdgeShade));
        }

        /// <summary>
        /// Makes a colour darker or lighter.
        /// </summary>
        /// <param name="colour">
        /// The colour.
        /// </param>
        /// <param name="shade">
        /// 1 for no change, less for darker, more for lighter.
        /// </param>
        /// <returns>
        /// The new colour.
        /// </returns>
        public static Color Shaded(Color colour, double shade) =>
            Color.FromRgb(Part(colour.R, shade), Part(colour.G, shade), Part(colour.B, shade));

        private static byte Part(byte part, double shade) => (byte)Math.Clamp(part * shade, 0, 255);

        private Path Face(Canvas on, Geometry shape, double shade)
        {
            Path face = new Path { Data = shape };
            face.Classes.Add(VirtualKeyboardControl.CapClass);
            on.Children.Add(face);
            _faces.Add((face, shade));
            return face;
        }

        private static StreamGeometry Side(Point a, Point b, Point c, Point d)
        {
            StreamGeometry shape = new StreamGeometry();
            using StreamGeometryContext context = shape.Open();
            context.BeginFigure(a, isFilled: true);
            context.LineTo(b);
            context.LineTo(c);
            context.LineTo(d);
            context.EndFigure(isClosed: true);
            return shape;
        }

        // The top is a shallow bowl: lighter at the far edge, a little darker towards the front, and its own
        // colour in the middle.
        private static readonly IBrush s_gloss = Gradient((0, 0x30, 0xFF), (0.4, 0, 0xFF), (0.8, 0, 0x00), (1, 0x14, 0x00));

        // The light on the rim of the top.
        private static readonly IBrush s_rim = Gradient((0, 0x50, 0xFF), (0.6, 0x20, 0xFF), (1, 0x48, 0xFF));

        private static LinearGradientBrush Gradient(params (double At, byte Strength, byte Grey)[] stops)
        {
            LinearGradientBrush brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            };
            for (int i = 0; i < stops.Length; i++)
            {
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(stops[i].Strength, stops[i].Grey, stops[i].Grey, stops[i].Grey), stops[i].At));
            }
            return brush;
        }
    }
}
