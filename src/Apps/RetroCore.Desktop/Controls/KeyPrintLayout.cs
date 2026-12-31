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
using Avalonia.Media;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Places the print on a key by its measured size: each text gets smaller until it is inside the
    /// key and touches no other print.
    /// </summary>
    internal sealed class KeyPrintLayout
    {
        /// <summary>
        /// The size of a character graphic, in pixels.
        /// </summary>
        public const double GlyphSize = 12;

        private const double SingleCharacterSize = 15;
        private const double WordSize = 12;
        private const double SmallSize = 9;
        private const double SmallestSize = 5;

        // A text of several words goes on two lines rather than get smaller than this.
        private const double TwoLineSize = 9;

        // Words get narrower letters before they get smaller ones, as on real keys; not narrower than this.
        private const double NarrowestLetters = 0.7;

        private const double SideMargin = 3;
        private const double Gap = 0.75;

        // Text is measured once at this size; its ink then grows and shrinks with the size.
        private const double MeasuringSize = 100;

        private readonly Rect _area;
        private readonly Typeface _face;
        private readonly List<Print> _prints = new List<Print>();
        private readonly Rect _lamp;

        /// <summary>
        /// Places the print of a key.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="area">
        /// The part of the key the print goes on.
        /// </param>
        /// <param name="lamp">
        /// The lamp in the key, which no print may touch; an empty rectangle when there is none.
        /// </param>
        /// <param name="face">
        /// The font.
        /// </param>
        public KeyPrintLayout(KeyDefinition key, Rect area, Rect lamp, Typeface face)
        {
            _area = area;
            _lamp = lamp;
            _face = face;
            for (int i = 0; i < key.Legends.Count; i++)
            {
                KeyLegend legend = key.Legends[i];
                // Print above and below the key is not on it.
                if (legend.Position == LegendPosition.AboveKey || legend.Position == LegendPosition.BelowKey) continue;
                if (legend.Glyph == null && string.IsNullOrWhiteSpace(legend.Text)) continue;
                _prints.Add(new Print(legend, face));
            }

            for (int i = 0; i < _prints.Count; i++) FitWidth(_prints[i]);
            PlaceAll();
            // Each round moves or shrinks one print, so this ends.
            for (int round = 0; round < 200 && Improve(); round++) PlaceAll();
        }

        /// <summary>
        /// The prints, each with its size and place.
        /// </summary>
        public IReadOnlyList<Print> Prints => _prints;

        /// <summary>
        /// Finds how much narrower a text has to be drawn to fit a width.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="size">
        /// The font size.
        /// </param>
        /// <param name="face">
        /// The font.
        /// </param>
        /// <param name="room">
        /// The width there is.
        /// </param>
        /// <returns>
        /// 1 when it fits as it is, else a smaller number.
        /// </returns>
        public static double NarrowingFor(string text, double size, Typeface face, double room)
        {
            Print print = new Print(new KeyLegend(text), face);
            return Math.Min(1, room / print.InkAt(size).Width);
        }

        private void FitWidth(Print print)
        {
            if (print.IsGlyph) return;
            double room = _area.Width - (2 * SideMargin);
            double fits = room / print.InkAt(print.Size).Width;
            if (fits >= 1) return;
            if (fits * print.Size < TwoLineSize && print.BreakAtSpace(_face))
            {
                fits = room / print.InkAt(print.Size).Width;
            }
            if (!print.IsSymbols) print.Narrowing = Math.Clamp(fits, NarrowestLetters, 1);
            print.Size = Math.Clamp(print.Size * fits / print.Narrowing, SmallestSize, print.Size);
        }

        private void PlaceAll()
        {
            // Outer prints first; the one in the middle gets the room they leave.
            double top = _area.Top;
            double bottom = _area.Bottom;
            for (int i = 0; i < _prints.Count; i++)
            {
                Print print = _prints[i];
                if (print.Legend.Position == LegendPosition.Center) continue;
                bool above = IsAbove(print.Legend.Position);
                double cap = print.CapHeight;
                double y = above ? _area.Top + 3 : _area.Bottom - (print.IsGlyph ? 3 : 4) - cap;
                print.MoveTo(HorizontalPlace(print), y);
                if (!print.PushesTheMiddle) continue;
                if (above) top = Math.Max(top, y + cap);
                else bottom = Math.Min(bottom, y);
            }
            for (int i = 0; i < _prints.Count; i++)
            {
                Print print = _prints[i];
                if (print.Legend.Position != LegendPosition.Center) continue;
                print.MoveTo(HorizontalPlace(print), ((top + bottom) / 2) - (print.CapHeight / 2));
            }
        }

        private double HorizontalPlace(Print print)
        {
            Rect ink = print.InkAt(print.Size);
            switch (print.Legend.Position)
            {
                case LegendPosition.TopLeft:
                case LegendPosition.BottomLeft:
                    return _area.Left + SideMargin - ink.X;
                case LegendPosition.TopRight:
                case LegendPosition.BottomRight:
                    return _area.Right - SideMargin - ink.Right;
                default:
                    return _area.Center.X - ink.Center.X;
            }
        }

        // Finds the first print that is off the key or touches something, and moves it or makes it smaller.
        private bool Improve()
        {
            Rect inside = _area.Deflate(1);
            for (int i = 0; i < _prints.Count; i++)
            {
                Print print = _prints[i];
                if ((!inside.Contains(print.Ink) || Touches(print.Ink, _lamp)) && print.Shrink()) return true;
                for (int j = i + 1; j < _prints.Count; j++)
                {
                    Print other = _prints[j];
                    if (!Touches(print.Ink, other.Ink)) continue;
                    if (print.Legend.Position == LegendPosition.Center && other.StartPushing()) return true;
                    if (other.Legend.Position == LegendPosition.Center && print.StartPushing()) return true;
                    if (print.Size >= other.Size ? print.Shrink() || other.Shrink() : other.Shrink() || print.Shrink()) return true;
                }
            }
            return false;
        }

        private static bool Touches(Rect a, Rect b) => b.Width > 0 && a.Inflate(Gap).Intersects(b);

        private static bool IsAbove(LegendPosition position) =>
            position == LegendPosition.Top || position == LegendPosition.TopLeft || position == LegendPosition.TopRight;

        /// <summary>
        /// One text, row of symbols or character graphic on a key.
        /// </summary>
        internal sealed class Print
        {
            private Rect _measured;
            private double _capTop;
            private double _capHeight;
            private Point _origin;

            public Print(KeyLegend legend, Typeface face)
            {
                Legend = legend;
                Text = legend.Text;
                IsGlyph = legend.Glyph != null && legend.Glyph.Length >= 8;
                IsSymbols = !IsGlyph && KeyShapes.IsSymbols(Text);
                bool small = legend.Style != LegendStyle.Normal || legend.Position != LegendPosition.Center;
                Size = small ? SmallSize : (Text.Length > 2 && !IsSymbols ? WordSize : SingleCharacterSize);
                // Print along the whole top or bottom moves the middle one away; so do the C64's graphics,
                // which are as high as half the key. Print in a corner does so only when it is in the way.
                PushesTheMiddle = IsGlyph || legend.Position == LegendPosition.Top || legend.Position == LegendPosition.Bottom
                    || legend.Position == LegendPosition.Front;
                Measure(face);
            }

            public KeyLegend Legend { get; }

            /// <summary>
            /// What is printed: the legend's text, with a line break when it did not fit on one line.
            /// </summary>
            public string Text { get; private set; }

            public bool IsGlyph { get; }

            public bool IsSymbols { get; }

            public bool PushesTheMiddle { get; private set; }

            /// <summary>
            /// The font size, or the size of one symbol.
            /// </summary>
            public double Size { get; set; }

            /// <summary>
            /// How wide the letters are drawn: 1 for the width the font gives them, less for narrower ones.
            /// </summary>
            public double Narrowing { get; set; } = 1;

            /// <summary>
            /// The height from the top of the capitals in the first line to the foot of the last line.
            /// Texts are set by this, so that letters with a tail stand on the same line as the others.
            /// </summary>
            public double CapHeight => IsGlyph ? GlyphSize : _capHeight * Size / MeasuringSize;

            /// <summary>
            /// Where the text block goes.
            /// </summary>
            public Point Origin => _origin;

            /// <summary>
            /// The rectangle the ink covers on the key.
            /// </summary>
            public Rect Ink => InkAt(Size).Translate(_origin);

            public static double LineHeight(double size) => size * 1.1;

            public Rect InkAt(double size)
            {
                if (IsGlyph) return new Rect(0, 0, GlyphSize, GlyphSize);
                double scale = size / MeasuringSize;
                return new Rect(_measured.X * scale * Narrowing, _measured.Y * scale, _measured.Width * scale * Narrowing, _measured.Height * scale);
            }

            // Sets the left edge of the text block and the top of the capitals.
            public void MoveTo(double x, double capTop) =>
                _origin = new Point(x, IsGlyph ? capTop : capTop - (_capTop * Size / MeasuringSize));

            public bool Shrink()
            {
                if (IsGlyph || Size <= SmallestSize) return false;
                Size = Math.Max(SmallestSize, Size - 0.5);
                return true;
            }

            public bool StartPushing()
            {
                if (PushesTheMiddle) return false;
                PushesTheMiddle = true;
                return true;
            }

            // Puts the words on two lines, as equal in length as they get.
            public bool BreakAtSpace(Typeface face)
            {
                if (Text.Contains('\n')) return false;
                int best = -1;
                for (int i = 1; i < Text.Length - 1; i++)
                {
                    if (Text[i] == ' ' && (best < 0 || Math.Abs((2 * i) - Text.Length) < Math.Abs((2 * best) - Text.Length))) best = i;
                }
                if (best < 0) return false;
                Text = Text.Substring(0, best) + "\n" + Text.Substring(best + 1);
                Measure(face);
                return true;
            }

            private void Measure(Typeface face)
            {
                if (IsGlyph) return;
                if (IsSymbols)
                {
                    _measured = KeyShapes.Symbols(Text, MeasuringSize).Bounds;
                    // A symbol's square is a little larger than a capital; its place is that of the square.
                    _capTop = 0;
                    _capHeight = MeasuringSize * LinesIn(Text);
                    return;
                }
                FormattedText text = Format(Text, face);
                FormattedText capital = Format("H", face);
                Rect capitalInk = capital.BuildGeometry(default)!.Bounds;
                _measured = text.BuildGeometry(default)?.Bounds ?? default;
                _capTop = capitalInk.Top;
                _capHeight = capitalInk.Height + ((LinesIn(Text) - 1) * LineHeight(MeasuringSize));
            }

            private static FormattedText Format(string text, Typeface face) =>
                new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, MeasuringSize, Brushes.Black)
                {
                    TextAlignment = TextAlignment.Center,
                    LineHeight = LineHeight(MeasuringSize),
                };

            private static int LinesIn(string text)
            {
                int lines = 1;
                for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lines++;
                return lines;
            }
        }
    }
}
