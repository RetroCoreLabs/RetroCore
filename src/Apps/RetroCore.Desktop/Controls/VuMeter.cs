//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// A classic segmented LED VU meter: a horizontal row of cells that light up to the current
    /// level (green → yellow → red), with a slowly-decaying peak-hold marker.
    /// </summary>
    /// <remarks>
    /// Driven by <see cref="SetLevel(double)"/> from the owner's refresh timer. Pure presentation —
    /// it holds no audio state; the caller supplies a normalised 0..1 level each tick. Subclasses
    /// <see cref="StackPanel"/> so the segment cells are ordinary children (cheap to recolour).
    /// </remarks>
    public sealed class VuMeter : StackPanel
    {
        /// <summary>Off (unlit) cell colour.</summary>
        private static readonly IBrush OffBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A));

        /// <summary>Green zone colour (normal level).</summary>
        private static readonly IBrush GreenBrush = new SolidColorBrush(Color.FromRgb(0x33, 0xFF, 0x66));

        /// <summary>Yellow zone colour (hot).</summary>
        private static readonly IBrush YellowBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xD4, 0x79));

        /// <summary>Red zone colour (near clipping).</summary>
        private static readonly IBrush RedBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5B, 0x5B));

        /// <summary>Refresh ticks between peak-hold decay steps.</summary>
        private const int DecayTicks = 4;

        /// <summary>The segment cells, left (quiet) to right (loud).</summary>
        private readonly Border[] _segments;

        /// <summary>The per-segment lit colour (green/yellow/red by position).</summary>
        private readonly IBrush[] _onColors;

        /// <summary>The currently-held peak segment index, or -1 when none.</summary>
        private int _peakHold = -1;

        /// <summary>Counts refresh ticks for peak-hold decay pacing.</summary>
        private int _decayCounter;

        /// <summary>
        /// Builds a VU meter with the given number of segments.
        /// </summary>
        /// <param name="segments">
        /// The number of LED cells (defaults to 24).
        /// </param>
        public VuMeter(int segments = 24)
        {
            Orientation = Orientation.Horizontal;
            Spacing = 1;
            VerticalAlignment = VerticalAlignment.Center;

            if (segments < 1)
            {
                segments = 1;
            }

            _segments = new Border[segments];
            _onColors = new IBrush[segments];

            for (int i = 0; i < segments; i++)
            {
                // Zone boundaries: lower 70% green, next 20% yellow, top 10% red.
                double frac = (double)i / segments;
                _onColors[i] = frac >= 0.9 ? RedBrush : (frac >= 0.7 ? YellowBrush : GreenBrush);

                Border cell = new Border
                {
                    Width = 6,
                    Height = 14,
                    CornerRadius = new CornerRadius(1),
                    Background = OffBrush,
                };
                _segments[i] = cell;
                Children.Add(cell);
            }
        }

        /// <summary>
        /// Sets the meter to a normalised level (0..1), updating lit cells + the peak-hold marker.
        /// </summary>
        /// <param name="level">
        /// The level in 0..1 (values above 1 are clamped — i.e. clipping pins the meter full).
        /// </param>
        public void SetLevel(double level)
        {
            if (level < 0.0)
            {
                level = 0.0;
            }
            else if (level > 1.0)
            {
                level = 1.0;
            }

            int lit = (int)Math.Round(level * _segments.Length);
            int top = lit - 1;

            // Peak hold rises instantly to a new peak, then decays one cell every few ticks.
            if (top > _peakHold)
            {
                _peakHold = top;
                _decayCounter = 0;
            }
            else
            {
                _decayCounter++;
                if (_decayCounter >= DecayTicks)
                {
                    _decayCounter = 0;
                    if (_peakHold >= 0)
                    {
                        _peakHold--;
                    }
                }
            }

            for (int i = 0; i < _segments.Length; i++)
            {
                bool on = i < lit;
                bool isHold = i == _peakHold && _peakHold >= 0;
                _segments[i].Background = on || isHold ? _onColors[i] : OffBrush;
            }
        }
    }
}
