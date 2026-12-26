//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws a panel that follows its original (<see cref="OperatorPanelLayout.IsOriginal"/>): one
    /// flat face, the printing on it, and every element at its own place and size.
    /// </summary>
    public sealed partial class OperatorPanelControl
    {
        // Hardware colours, not themed (see the class remarks).
        private static readonly Color OriginalFace = Color.FromRgb(0xBD, 0xBF, 0xB8);
        private static readonly Color OriginalInk = Color.FromRgb(0x18, 0x18, 0x18);
        private static readonly Color KeyBlue = Color.FromRgb(0x1F, 0x6F, 0xA8);
        private static readonly Color PullRed = Color.FromRgb(0xD8, 0x2A, 0x22);
        private static readonly Color RollerKnob = Color.FromRgb(0x77, 0x78, 0x76);

        /// <summary>Draw the whole panel.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="layout">The layout.</param>
        private void DrawOriginal(DrawingContext ctx, OperatorPanelLayout layout)
        {
            ctx.FillRectangle(new SolidColorBrush(OriginalFace), new Rect(0, 0, layout.Width, layout.Height), 6);
            for (int i = 0; i < layout.Shapes.Length; i++) DrawShape(ctx, layout.Shapes[i]);
            for (int i = 0; i < _elements.Count; i++)
            {
                OperatorPanelElement e = _elements[i];
                if (e.X < 0 || e.Y < 0) continue;
                switch (e)
                {
                    case OperatorLampRow row: DrawOriginalLampRow(ctx, row); break;
                    case OperatorLamp lamp: DrawLens(ctx, lamp.X, lamp.Y, lamp.Width, LampBrush(lamp.Colour, LampBrightness(lamp))); break;
                    case OperatorKey key: DrawOriginalKey(ctx, key); break;
                    case OperatorToggleRow toggles: DrawOriginalToggleRow(ctx, toggles); break;
                    case OperatorToggle toggle: DrawOriginalToggle(ctx, toggle); break;
                    case OperatorRotary rotary: DrawOriginalRotary(ctx, rotary); break;
                }
            }
        }

        /// <summary>Draw a printed or inert part.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="s">The part.</param>
        private void DrawShape(DrawingContext ctx, in OperatorPanelShape s)
        {
            Rect r = new Rect(s.X, s.Y, s.Width, s.Height);
            IBrush ink = new SolidColorBrush(OriginalInk);
            switch (s.Kind)
            {
                case OperatorPanelShapeKind.WhiteBox: ctx.DrawRectangle(new Pen(Brushes.White, 2.5), r); break;
                case OperatorPanelShapeKind.BlackBox: ctx.DrawRectangle(new Pen(ink, 2), r); break;
                case OperatorPanelShapeKind.Line: ctx.DrawLine(new Pen(ink, s.Size), r.TopLeft, r.BottomRight); break;
                case OperatorPanelShapeKind.Strip:
                    ctx.FillRectangle(ink, r);
                    Lines(ctx, s.Text, s.X + (s.Width / 2), s.Y + ((s.Height - (s.Size * 1.3)) / 2), s.Size, Colors.White, 0);
                    break;
                case OperatorPanelShapeKind.Card:
                    ctx.FillRectangle(new SolidColorBrush(LegendPaper), r);
                    Lines(ctx, s.Text, s.X + (s.Width / 2), s.Y + 3, s.Size, OriginalInk, 0);
                    break;
                case OperatorPanelShapeKind.Text: Lines(ctx, s.Text, s.X + (s.Width / 2), s.Y, s.Size, OriginalInk, 0); break;
                case OperatorPanelShapeKind.Knob:
                    if (s.Text.Length > 0) Lines(ctx, s.Text, s.X + (s.Width / 2), s.Y - 20, s.Size, OriginalInk, 0);
                    Knob(ctx, r, 0, false);
                    break;
                case OperatorPanelShapeKind.Lever: Lever(ctx, s.X, s.Y, s.Width, s.Height, 0.5, false); break;
                case OperatorPanelShapeKind.Key:
                    Cap(ctx, r, s.Text == "cream" ? KeyCream : Colors.White);
                    break;
                case OperatorPanelShapeKind.Pull:
                    ctx.DrawEllipse(new SolidColorBrush(PullRed), new Pen(ink, 1), r);
                    Lines(ctx, s.Text, r.Center.X, r.Center.Y - s.Size, s.Size, Colors.White, 0);
                    break;
                case OperatorPanelShapeKind.DarkLamp: DrawLens(ctx, s.X, s.Y, s.Width, LampBrush(OperatorLampColour.WarmWhite, 0)); break;
                case OperatorPanelShapeKind.Meter:
                    ctx.FillRectangle(ink, r);
                    ctx.FillRectangle(new SolidColorBrush(LegendPaper), new Rect(s.X + (s.Width * 0.09), s.Y + (s.Height * 0.11), s.Width * 0.82, s.Height * 0.62));
                    for (int i = 0; i <= 10; i++)
                    {
                        // A scale without numbers: the instrument is not driven.
                        double a = (-140 + (i * 10)) * Math.PI / 180;
                        Point c = new Point(r.Center.X, s.Y + (s.Height * 1.0));
                        double far = s.Height * 0.78;
                        ctx.DrawLine(new Pen(ink, 1), new Point(c.X + (far * 0.9 * Math.Cos(a)), c.Y + (far * 0.9 * Math.Sin(a))), new Point(c.X + (far * Math.Cos(a)), c.Y + (far * Math.Sin(a))));
                    }

                    break;
                case OperatorPanelShapeKind.HourMeter:
                    double cell = s.Width / Math.Max(1, s.Text.Length);
                    for (int i = 0; i < s.Text.Length; i++)
                    {
                        bool tenths = i >= s.Text.Length - 2;
                        Rect one = new Rect(s.X + (i * cell), s.Y, cell - 1, s.Height);
                        ctx.FillRectangle(tenths ? Brushes.White : ink, one);
                        Lines(ctx, s.Text.Substring(i, 1), one.Center.X, s.Y + ((s.Height - (s.Size * 1.3)) / 2), s.Size, tenths ? OriginalInk : Colors.White, 0);
                    }

                    break;
                case OperatorPanelShapeKind.KeyLock:
                    ctx.DrawEllipse(new SolidColorBrush(ChromeColour), new Pen(ink, 1.5), r);
                    ctx.DrawLine(new Pen(ink, 4), new Point(r.Center.X - (s.Width * 0.2), r.Center.Y + (s.Height * 0.2)), new Point(r.Center.X + (s.Width * 0.2), r.Center.Y - (s.Height * 0.2)));
                    break;
            }
        }

        /// <summary>Draw text of one or more lines.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="text">The text; a line feed starts a new line.</param>
        /// <param name="x">The centre, or the edge it is set against.</param>
        /// <param name="y">Top.</param>
        /// <param name="size">Text size.</param>
        /// <param name="colour">Ink.</param>
        /// <param name="side">0 centred, 1 starts at x, -1 ends at x.</param>
        private void Lines(DrawingContext ctx, string text, double x, double y, double size, Color colour, int side)
        {
            if (text.Length == 0) return;
            int from = 0;
            while (from <= text.Length)
            {
                int end = text.IndexOf('\n', from);
                if (end < 0) end = text.Length;
                TextLayout line = LayoutOf(text.Substring(from, end - from), size, colour);
                line.Draw(ctx, new Point(side == 0 ? x - (line.Width / 2) : side > 0 ? x : x - line.Width, y));
                y += size * 1.15;
                from = end + 1;
            }
        }

        /// <summary>Draw a lamp with its ring.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="x">Left.</param>
        /// <param name="y">Top.</param>
        /// <param name="size">Diameter of the ring.</param>
        /// <param name="lens">The lens.</param>
        private static void DrawLens(DrawingContext ctx, double x, double y, double size, IBrush lens)
        {
            ctx.DrawEllipse(new SolidColorBrush(SlotColour), null, new Rect(x, y, size, size));
            ctx.DrawEllipse(lens, null, new Rect(x + (size * 0.16), y + (size * 0.16), size * 0.68, size * 0.68));
        }

        /// <summary>Draw a lamp row with the legend of the roller over it.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="row">The row.</param>
        private void DrawOriginalLampRow(DrawingContext ctx, OperatorLampRow row)
        {
            int[] at = row.Offsets!;
            for (int i = 0; i < row.LampCount; i++)
            {
                int bit = row.LampBits[i];
                int b = bit < 0 || _snapshot == null ? 0 : _snapshot.BrightnessOf(row.Source, bit);
                DrawLens(ctx, row.X + at[i], row.Y, row.Height, LampBrush(row.Colour, b));
            }

            OperatorSwitch? roller = FindSwitch(row.Roller);
            if (roller == null || row.RollerLegends == null) return;
            int pos = (int)roller.Value;
            if (pos >= row.RollerLegends.Length) return;
            OperatorRollerLegend legend = row.RollerLegends[pos];
            string number = (pos + 1).ToString(CultureInfo.InvariantCulture);

            // Two strips over the lamps, black with the headings on white, the position number in a
            // grey field at the outer ends (photographs, see the layout's sources).
            const double High = 46;
            double top = row.Y - High - 8;
            double half = at[18] - at[0];
            double pitch = (at[17] - at[0]) / 17.0;
            IBrush ink = new SolidColorBrush(OriginalInk);
            IBrush field = new SolidColorBrush(RollerKnob);
            double first = row.X + at[0] - 4;
            double second = first + half;
            double wide = (18 * pitch) + 2;
            ctx.FillRectangle(ink, new Rect(first - 28, top, wide + 30, High));
            ctx.FillRectangle(ink, new Rect(second - 2, top, wide + 30, High));
            ctx.FillRectangle(field, new Rect(first - 28, top, 24, High));
            ctx.FillRectangle(field, new Rect(second + wide + 4, top, 24, High));
            Lines(ctx, number, first - 16, top + 14, 13, Colors.White, 0);
            Lines(ctx, number, second + wide + 16, top + 14, 13, Colors.White, 0);
            for (int i = 0; i < legend.Headings.Length; i++)
            {
                string h = legend.Headings[i];
                int dash = h.IndexOf('-');
                int colon = h.IndexOf(':');
                int a = int.Parse(h.AsSpan(0, dash), CultureInfo.InvariantCulture);
                int z = int.Parse(h.AsSpan(dash + 1, colon - dash - 1), CultureInfo.InvariantCulture);
                double x0 = row.X + at[a] - 2;
                double x1 = row.X + at[z] + row.Height + 1;
                ctx.FillRectangle(new SolidColorBrush(LegendPaper), new Rect(x0, top + 1, x1 - x0, 11));
                Lines(ctx, h.Substring(colon + 1), (x0 + x1) / 2, top + 1.5, 8, OriginalInk, 0);
            }

            for (int i = 0; i < legend.Captions.Length && i < row.LampCount; i++)
            {
                if (legend.Captions[i].Length == 0) continue;
                string c = legend.Captions[i].Replace(' ', '\n');
                int rows = 1;
                for (int k = 0; k < c.Length; k++)
                {
                    if (c[k] == '\n') rows++;
                }

                double size = rows > 3 ? 6.5 : 7.5;
                Lines(ctx, c, row.X + at[i] + (row.Height / 2.0), top + High - 3 - (rows * size * 1.15), size, Colors.White, 0);
            }
        }

        /// <summary>Draw a key cap.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="r">Its area.</param>
        /// <param name="colour">Its colour.</param>
        private static void Cap(DrawingContext ctx, Rect r, Color colour)
        {
            ctx.FillRectangle(new SolidColorBrush(SlotColour), r.Inflate(1.5), 3);
            ctx.FillRectangle(new SolidColorBrush(colour), r, 2);
        }

        /// <summary>Draw a key.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="key">The key.</param>
        private void DrawOriginalKey(DrawingContext ctx, OperatorKey key)
        {
            Color c = KeyColour(key);
            bool dim = key.InactiveReason != null;
            bool light = c == KeyGrey || c == KeyCream || c == Colors.White;
            Color ink = OriginalDim(light ? Colors.Black : Colors.White, dim, 0.4);
            Rect r = new Rect(key.X, key.Y, key.Width, key.Height);
            Cap(ctx, r, OriginalDim(c, dim, 0.55));
            if (ReferenceEquals(_hovered, key) && !dim) ctx.DrawRectangle(new Pen(Brushes.White, 1.5), r.Inflate(3), 4);
            string label = key.Label.Replace(' ', '\n');
            int rows = 1;
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] == '\n') rows++;
            }

            // The legend in the upper part, so the lower part of the cap is plain.
            Lines(ctx, label, r.Center.X, r.Y + ((r.Height * 0.46) - (rows * 5.2)), 9, ink, 0);
            _hits.Add(new HitArea(r, key, -1));
        }

        /// <summary>Draw a row of lever switches with their numbers.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="row">The row.</param>
        private void DrawOriginalToggleRow(DrawingContext ctx, OperatorToggleRow row)
        {
            ulong v = row.Value;
            bool dim = row.InactiveReason != null;
            int[] at = row.Offsets!;
            for (int i = 0; i < row.Bits; i++)
            {
                double x = row.X + at[i];
                double y = row.Y + (row.OffsetsDown == null ? 0 : row.OffsetsDown[i]);
                Lines(ctx, (row.FirstNumber + i).ToString(CultureInfo.InvariantCulture), x + (row.Width / 2.0), y - 11, 9, OriginalInk, 0);
                bool on = ((v >> (row.Bits - 1 - i)) & 1) != 0;

                // Off in the middle, on down (A22-6908-0 "Compare-Stop Procedures": a data switch is
                // set in the down position).
                Lever(ctx, x, y, row.Width, row.Height, on ? 1 : 0.5, dim);
                _hits.Add(new HitArea(new Rect(x - 6, y - 2, row.Width + 12, row.Height + 4), row, i));
            }
        }

        /// <summary>Draw a lever switch with two positions: off in the middle, on down.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="toggle">The switch.</param>
        private void DrawOriginalToggle(DrawingContext ctx, OperatorToggle toggle)
        {
            Lever(ctx, toggle.X, toggle.Y, toggle.Width, toggle.Height, toggle.Value != 0 ? 1 : 0.5, toggle.InactiveReason != null);
            _hits.Add(new HitArea(new Rect(toggle.X - 12, toggle.Y - 2, toggle.Width + 24, toggle.Height + 4), toggle, -1));
        }

        /// <summary>Draw a lever.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="x">Slot left.</param>
        /// <param name="y">Slot top.</param>
        /// <param name="w">Slot width.</param>
        /// <param name="h">Slot height.</param>
        /// <param name="place">Where the lever is: 0 top, 0.5 middle, 1 bottom.</param>
        /// <param name="dim">Drawn dimmed.</param>
        private static void Lever(DrawingContext ctx, double x, double y, double w, double h, double place, bool dim)
        {
            IBrush slot = new SolidColorBrush(OriginalDim(SlotColour, dim, 0.55));
            ctx.FillRectangle(slot, new Rect(x + 2, y, w - 4, h), 1);
            double top = y + (place * (h - w - 2));
            ctx.DrawEllipse(new SolidColorBrush(OriginalDim(ChromeColour, dim, 0.55)), new Pen(slot, 1), new Rect(x - 1, top, w + 2, w + 2));
        }

        /// <summary>Draw a knob with a pointer.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="r">Its area.</param>
        /// <param name="angle">Degrees clockwise from the top.</param>
        /// <param name="dim">Drawn dimmed.</param>
        private static void Knob(DrawingContext ctx, Rect r, double angle, bool dim)
        {
            double a = (angle - 90) * Math.PI / 180;
            double far = r.Width * 0.62;
            ctx.DrawLine(new Pen(new SolidColorBrush(OriginalDim(OriginalInk, dim, 0.4)), 5), r.Center, new Point(r.Center.X + (far * Math.Cos(a)), r.Center.Y + (far * Math.Sin(a))));
            ctx.DrawEllipse(new SolidColorBrush(OriginalDim(ChromeColour, dim, 0.55)), null, r);
            ctx.DrawEllipse(new SolidColorBrush(OriginalDim(KnobColour, dim, 0.55)), null, r.Deflate(r.Width * 0.1));
        }

        /// <summary>Draw a rotary: a roller knob, a lever with three positions, a load-unit dial or a pointer knob.</summary>
        /// <param name="ctx">Where.</param>
        /// <param name="rot">The switch.</param>
        private void DrawOriginalRotary(DrawingContext ctx, OperatorRotary rot)
        {
            int pos = (int)Math.Min(rot.Value, (ulong)(rot.Positions.Length - 1));
            bool dim = rot.InactiveReason != null;
            Rect r = new Rect(rot.X, rot.Y, rot.Width, rot.Height);
            if (rot.CardX > 0)
            {
                for (int i = 0; i < rot.Positions.Length; i++)
                {
                    double y = rot.CardY + (i * 11.5) + (rot.CardBreak > 0 && i >= rot.CardBreak ? 13 : 0);
                    string line = rot.Positions[i].FaceText ?? rot.Positions[i].Label;
                    Rect area = new Rect(rot.CardX - 2, y - 1, rot.X - rot.CardX - 10, 11.5);
                    if (i == pos) ctx.FillRectangle(new SolidColorBrush(OriginalInk), area);
                    using (ctx.PushClip(area)) Lines(ctx, line, rot.CardX, y, 7, i == pos ? Colors.White : OriginalInk, 1);
                }

                ctx.FillRectangle(new SolidColorBrush(RollerKnob), r, 4);
                for (int i = 1; i < 6; i++) ctx.DrawLine(new Pen(new SolidColorBrush(KnobColour), 1), new Point(r.X, r.Y + (i * r.Height / 6)), new Point(r.Right, r.Y + (i * r.Height / 6)));
                _hits.Add(new HitArea(r, rot, -1));
                return;
            }

            if (rot.IsLever)
            {
                int[]? order = rot.LeverOrder;
                int at = pos;
                if (order != null)
                {
                    for (int i = 0; i < order.Length; i++)
                    {
                        if (order[i] == pos) at = i;
                    }
                }

                Lever(ctx, rot.X, rot.Y, rot.Width, rot.Height, at / (double)(rot.Positions.Length - 1), dim);
                _hits.Add(new HitArea(r.Inflate(10), rot, -1));
                return;
            }

            if (rot.IsDial)
            {
                // A clear ring with the digits, turning behind a black index at the top.
                Color paper = Color.FromRgb(0xD0, 0xD2, 0xCC);
                ctx.DrawEllipse(new SolidColorBrush(paper), new Pen(new SolidColorBrush(RollerKnob), 1), r);
                int n = rot.Positions.Length;
                ctx.FillRectangle(new SolidColorBrush(OriginalInk), new Rect(r.Center.X - 10, r.Y + 2, 20, 20), 3);
                for (int i = 0; i < n; i++)
                {
                    // The Model 65 figure: the digits run counterclockwise from the index.
                    double a = (-90 - ((i - pos) * 22.5)) * Math.PI / 180;
                    double far = (r.Width / 2) - 12;
                    Lines(ctx, rot.Positions[i].Label, r.Center.X + (far * Math.Cos(a)), r.Center.Y + (far * Math.Sin(a)) - 8, 12, i == pos ? Colors.White : OriginalInk, 0);
                }

                Knob(ctx, new Rect(r.Center.X - 21, r.Center.Y - 21, 42, 42), 0, dim);
                _hits.Add(new HitArea(r, rot, -1));
                return;
            }

            double radius = (rot.Width / 2.0) + 18;
            for (int i = 0; i < rot.Positions.Length; i++)
            {
                OperatorRotaryPosition p = rot.Positions[i];
                double a = (p.Angle - 90) * Math.PI / 180;
                Point inner = new Point(r.Center.X + (rot.Width * 0.55 * Math.Cos(a)), r.Center.Y + (rot.Width * 0.55 * Math.Sin(a)));
                Point outer = new Point(r.Center.X + (radius * Math.Cos(a)), r.Center.Y + (radius * Math.Sin(a)));
                Color ink = OriginalDim(OriginalInk, dim || p.Refusal != null, 0.4);
                ctx.DrawLine(new Pen(new SolidColorBrush(ink), 1.2), inner, outer);
                string text = p.FaceText ?? p.Label;
                int side = p.Angle == 0 ? 0 : p.Angle > 0 ? 1 : -1;
                Lines(ctx, text, outer.X + (side * 3), side == 0 ? outer.Y - 13 : outer.Y - 7, 9, ink, side);
            }

            Knob(ctx, r, rot.Positions[pos].Angle, dim);
            _hits.Add(new HitArea(r.Inflate(6), rot, -1));
        }

        /// <summary>A colour, or that colour nearer the face when the control has no effect now.</summary>
        /// <param name="colour">The colour.</param>
        /// <param name="dim">No effect now.</param>
        /// <param name="part">How near.</param>
        /// <returns>The colour to draw with.</returns>
        private static Color OriginalDim(Color colour, bool dim, double part) => dim ? Mix(colour, OriginalFace, part) : colour;
    }
}
