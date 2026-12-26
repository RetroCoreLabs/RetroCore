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

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws one oscilloscope trace: a grid, a zero line, and a polyline through the points it was
    /// last given, scaled to the control. Pure presentation: the sampling, triggering and reduction
    /// to points live in the shared <c>WaveformScope</c>, which the owner runs on its refresh timer
    /// and feeds in through <see cref="Update"/>.
    /// </summary>
    public sealed class WaveformControl : Control
    {
        /// <summary>Fraction of half the height a full-scale sample reaches, so clipping stays visible inside the box.</summary>
        private const double Headroom = 0.9;

        private float[] _points = Array.Empty<float>();
        private int _count;
        private bool _silent = true;

        /// <summary>Build with a sensible default size for a mixer card.</summary>
        public WaveformControl()
        {
            Height = 72;
            MinWidth = 120;
        }

        /// <summary>How many points the last trace had. Exposed for tests.</summary>
        public int PointCount
        {
            get { return _count; }
        }

        /// <summary>True when the last trace was flat silence.</summary>
        public bool IsSilent
        {
            get { return _silent; }
        }

        /// <summary>Show a new trace. Copies the points; the caller may reuse its buffer.</summary>
        /// <param name="points">Display points, -1..1, left to right.</param>
        /// <param name="silent">True when the source produced no signal, so the trace is drawn dimmed.</param>
        public void Update(ReadOnlySpan<float> points, bool silent)
        {
            if (_points.Length < points.Length) _points = new float[points.Length];
            points.CopyTo(_points);
            _count = points.Length;
            _silent = silent;
            InvalidateVisual();
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            double width = Bounds.Width;
            double height = Bounds.Height;
            if (width <= 0 || height <= 0) return;

            // Brushes resolved per paint so a theme change recolours the next frame.
            IBrush background = Themes.ThemeBrushes.PanelBackground;
            Pen grid = new Pen(Themes.ThemeBrushes.Border, 1.0);
            Pen zero = new Pen(Themes.ThemeBrushes.SecondaryText, 1.0);
            Pen trace = new Pen(_silent ? Themes.ThemeBrushes.DisabledText : Themes.ThemeBrushes.Success, 1.5);

            context.FillRectangle(background, new Rect(0, 0, width, height));

            double centreY = height / 2.0;
            for (int i = 1; i < 4; i++)
            {
                double y = height * i / 4.0;
                context.DrawLine(grid, new Point(0, y), new Point(width, y));
            }

            for (int i = 1; i < 8; i++)
            {
                double x = width * i / 8.0;
                context.DrawLine(grid, new Point(x, 0), new Point(x, height));
            }

            context.DrawLine(zero, new Point(0, centreY), new Point(width, centreY));

            if (_count < 2) return;

            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext g = geometry.Open())
            {
                double xStep = width / (_count - 1);
                g.BeginFigure(new Point(0, YOf(_points[0], centreY)), false);
                for (int i = 1; i < _count; i++)
                {
                    g.LineTo(new Point(i * xStep, YOf(_points[i], centreY)));
                }

                g.EndFigure(false);
            }

            context.DrawGeometry(null, trace, geometry);
        }

        /// <summary>Screen Y of a sample: up is positive, clipped to full scale.</summary>
        /// <param name="sample">A sample.</param>
        /// <param name="centreY">The zero line.</param>
        /// <returns>The Y coordinate.</returns>
        private static double YOf(float sample, double centreY)
        {
            double s = sample > 1.0f ? 1.0 : sample < -1.0f ? -1.0 : sample;
            return centreY - s * centreY * Headroom;
        }
    }
}
