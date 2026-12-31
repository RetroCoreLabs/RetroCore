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
        public const double GlyphSize = 11;

        private const double SingleCharacterSize = 15;
        private const double SmallSize = 9;
        private const double SmallestSize = 5;

        // The framed Commodore graphics on the front of a key.
        private const double GraphicSize = 13;

        // The two signs of a key such as "!" over "1" (RetroTerm's sizes).
        private const double UpperSignSize = 11;
        private const double LowerSignSize = 13;

        // A text of several words goes on two lines rather than get smaller than this.
        private const double TwoLineSize = 9;

        // Letters keep the width the font gives them, except that a word may lose a little to fit.
        private const double NarrowestLetters = 0.92;

        private const double SideMargin = 3;
        private const double Gap = 0.75;

        // Text is measured once at this size; its ink then grows and shrinks with the size.
        private const double MeasuringSize = 100;

        private readonly Rect _area;
        private readonly Rect _front;
        private readonly bool _atTopLeft;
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
        /// <param name="front">
        /// The front side of the key, for the print that stands there; an empty rectangle when the key has none.
        /// </param>
        /// <param name="lamp">
        /// The lamp in the key, which no print may touch; an empty rectangle when there is none.
        /// </param>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="plain">
        /// The font of the window.
        /// </param>
        public KeyPrintLayout(KeyDefinition key, Rect area, Rect front, Rect lamp, KeyboardLook? look, FontFamily plain)
        {
            _area = area;
            _front = front;
            _lamp = lamp;
            _atTopLeft = look != null && look.PrintAtTopLeft;
            for (int i = 0; i < key.Legends.Count; i++)
            {
                KeyLegend legend = key.Legends[i];
                // Print above and below the key is not on it.
                if (legend.Position == LegendPosition.AboveKey || legend.Position == LegendPosition.BelowKey) continue;
                if (legend.Glyph == null && string.IsNullOrWhiteSpace(legend.Text)) continue;
                bool onFront = front.Width > 0 && IsFrontPrint(legend);
                // The engraved font has a letter that looks like its zero with a stroke. In the others that
                // letter is as round as an O, so there the stroke is drawn over the zero.
                bool stroke = look != null && look.ZeroWithStroke;
                bool engraved = look != null && look.Lettering == KeyLettering.Engraved;
                string text = stroke && engraved ? legend.Text.Replace('0', '\u00D8') : legend.Text;
                if (text == "C=") text = KeyShapes.CommodoreSign.ToString();
                // The key font has the small f of the function keys as a sign of its own.
                if (look != null && look.Lettering == KeyLettering.Commodore64) text = text.Replace('f', '\uE001');
                bool atLeft = _atTopLeft && !onFront && !KeyShapes.IsSymbols(text);
                _prints.Add(new Print(legend, text, KeyLetteringFonts.For(look, legend, plain), onFront, atLeft)
                {
                    HasStroke = stroke && !engraved && text == "0",
                });
            }
            SetPair();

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
            Print print = new Print(new KeyLegend(text), text, face, false, false);
            return Math.Min(1, room / print.InkAt(size).Width);
        }

        /// <summary>
        /// Says whether a print stands on the front side of a moulded key.
        /// </summary>
        /// <param name="legend">
        /// The print.
        /// </param>
        /// <returns>
        /// True for print placed there, and for the character graphics of the Commodore keyboards.
        /// </returns>
        public static bool IsFrontPrint(KeyLegend legend) =>
            legend.Position == LegendPosition.Front || KeyLetteringFonts.IsCommodoreGraphic(legend.Text)
            || (legend.Glyph != null && (legend.Position == LegendPosition.BottomLeft || legend.Position == LegendPosition.BottomRight));

        private Rect AreaOf(Print print) => print.OnFront ? _front : _area;

        // "!" over "1": two signs of about the same size, the lower one a little larger.
        private void SetPair()
        {
            Print? upper = null;
            Print? lower = null;
            for (int i = 0; i < _prints.Count; i++)
            {
                if (_prints[i].OnFront) continue;
                if (_prints[i].Legend.Position == LegendPosition.Top && upper == null) upper = _prints[i];
                else if (_prints[i].Legend.Position == LegendPosition.Center && lower == null) lower = _prints[i];
                else return;
            }
            if (upper == null || lower == null) return;
            if (upper.IsGlyph || lower.IsGlyph || upper.Text.Length != 1 || lower.Text.Length != 1) return;
            upper.Size = UpperSignSize;
            lower.Size = LowerSignSize;
        }

        // Long words get a smaller size, the same for all words of about that length (RetroTerm's sizes).
        private static double SizeOf(string text)
        {
            int longest = 0;
            int length = 0;
            for (int i = 0; i < text.Length; i++)
            {
                length = text[i] == '\n' ? 0 : length + 1;
                longest = Math.Max(longest, length);
            }
            return longest <= 2 ? SingleCharacterSize : longest <= 5 ? 11 : 9;
        }

        private void FitWidth(Print print)
        {
            if (print.IsGlyph) return;
            double room = AreaOf(print).Width - (2 * SideMargin);
            double fits = room / print.InkAt(print.Size).Width;
            if (fits >= 1) return;
            if (fits * print.Size < TwoLineSize && print.BreakAtSpace())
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
                if (print.OnFront)
                {
                    print.MoveTo(HorizontalPlace(print), _front.Center.Y - (print.CapHeight / 2));
                    continue;
                }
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
                if (print.Legend.Position != LegendPosition.Center || print.OnFront) continue;
                double middle = ((top + bottom) / 2) - (print.CapHeight / 2);
                print.MoveTo(HorizontalPlace(print), print.AtLeft && top <= _area.Top ? Math.Min(middle, _area.Top + 4) : middle);
            }
        }

        private double HorizontalPlace(Print print)
        {
            Rect ink = print.InkAt(print.Size);
            Rect area = AreaOf(print);
            if (print.OnFront)
            {
                // Two graphics stand close together in the middle of the front, not at its ends.
                const double HalfGap = 1;
                if (print.Legend.Position == LegendPosition.BottomLeft && HasRightHalf()) return area.Center.X - HalfGap - ink.Right;
                if (print.Legend.Position == LegendPosition.BottomRight) return area.Center.X + HalfGap - ink.X;
                return area.Center.X - ink.Center.X;
            }
            if (print.AtLeft && (print.Legend.Position == LegendPosition.Center || print.Legend.Position == LegendPosition.Top))
            {
                return area.Left + SideMargin - ink.X;
            }
            switch (print.Legend.Position)
            {
                case LegendPosition.TopLeft:
                case LegendPosition.BottomLeft:
                    return area.Left + SideMargin - ink.X;
                case LegendPosition.TopRight:
                case LegendPosition.BottomRight:
                    return area.Right - SideMargin - ink.Right;
                default:
                    return area.Center.X - ink.Center.X;
            }
        }

        private bool HasRightHalf()
        {
            for (int i = 0; i < _prints.Count; i++)
            {
                if (_prints[i].OnFront && _prints[i].Legend.Position == LegendPosition.BottomRight) return true;
            }
            return false;
        }

        // Finds the first print that is off the key or touches something, and moves it or makes it smaller.
        private bool Improve()
        {
            for (int i = 0; i < _prints.Count; i++)
            {
                Print print = _prints[i];
                Rect inside = AreaOf(print).Deflate(print.OnFront ? 0 : 1);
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

            public Print(KeyLegend legend, string text, Typeface face, bool onFront, bool atLeft)
            {
                Legend = legend;
                Text = text;
                Face = face;
                OnFront = onFront;
                AtLeft = atLeft;
                // The key font has the Commodore graphics as smooth signs in a frame, as they are printed.
                IsGlyph = legend.Glyph != null && legend.Glyph.Length >= 8 && !KeyLetteringFonts.IsCommodoreGraphic(text);
                IsSymbols = !IsGlyph && KeyShapes.IsSymbols(Text);
                bool small = legend.Style != LegendStyle.Normal
                    || (legend.Position != LegendPosition.Center && (legend.Position != LegendPosition.TopLeft || legend.Modifier != KeyModifier.None));
                Size = small ? SmallSize : (IsSymbols ? SingleCharacterSize : SizeOf(Text));
                if (KeyLetteringFonts.IsCommodoreGraphic(text)) Size = GraphicSize;
                else if (onFront) Size = Text.Contains('\n') ? 6 : 8;
                // Print along the whole top or bottom moves the middle one away; so do the C64's graphics,
                // which are as high as half the key. Print in a corner does so only when it is in the way.
                PushesTheMiddle = IsGlyph || legend.Position == LegendPosition.Top || legend.Position == LegendPosition.Bottom
                    || legend.Position == LegendPosition.Front;
                Measure();
            }

            /// <summary>
            /// The font.
            /// </summary>
            public Typeface Face { get; }

            /// <summary>
            /// True when it stands on the front side of a moulded key.
            /// </summary>
            public bool OnFront { get; }

            /// <summary>
            /// True when it stands at the left side of the key, with its lines beginning below each other.
            /// </summary>
            public bool AtLeft { get; }

            /// <summary>
            /// True for a zero with a stroke through it.
            /// </summary>
            public bool HasStroke { get; init; }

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
            public bool BreakAtSpace()
            {
                if (Text.Contains('\n')) return false;
                int best = -1;
                for (int i = 1; i < Text.Length - 1; i++)
                {
                    if (Text[i] == ' ' && (best < 0 || Math.Abs((2 * i) - Text.Length) < Math.Abs((2 * best) - Text.Length))) best = i;
                }
                if (best < 0) return false;
                Text = Text.Substring(0, best) + "\n" + Text.Substring(best + 1);
                Measure();
                return true;
            }

            private void Measure()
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
                FormattedText text = Format(Text);
                FormattedText capital = Format("H");
                Rect capitalInk = capital.BuildGeometry(default)!.Bounds;
                _measured = text.BuildGeometry(default)?.Bounds ?? default;
                if (KeyLetteringFonts.IsCommodoreGraphic(Text))
                {
                    // A sign in a frame is placed by the frame.
                    _capTop = _measured.Y;
                    _capHeight = _measured.Height;
                    return;
                }
                _capTop = capitalInk.Top;
                _capHeight = capitalInk.Height + ((LinesIn(Text) - 1) * LineHeight(MeasuringSize));
            }

            private FormattedText Format(string text) =>
                new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, MeasuringSize, Brushes.Black)
                {
                    TextAlignment = AtLeft ? TextAlignment.Left : TextAlignment.Center,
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
