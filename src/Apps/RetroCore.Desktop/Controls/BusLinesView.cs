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
using Avalonia.Input;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws a <see cref="BusLinePicture"/>: a lane for each line, low in the colour of whoever pulls it,
    /// with the bytes above. Long quiet times are folded. Lines that did not move because bytes were
    /// handed over whole are hatched and say so.
    /// </summary>
    public sealed class BusLinesView : Control
    {
        private const double NamesWidth = 56;
        private const double AxisHeight = 20;
        private const double BytesHeight = 28;
        private const double FoldWidth = 28;
        private const double TextSmall = 11;
        private const double TextNormal = 13;
        private const double LargestScale = 8;      // one cycle 8 wide: nothing on a bus is shorter

        private readonly BusMemberColours _colours;
        private BusLinePicture? _picture;
        private BusTimeScale? _scale;
        private double _perCycle = 0.15;            // a bit of the serial bus about 10 wide, a fast byte 34
        private double _offset;
        private double _clockHz;
        private double _pointer = -1;

        /// <summary>The part shown has changed, or the moment under the pointer.</summary>
        public delegate void ViewChanged();

        /// <summary>Raised when the part shown or the moment under the pointer changes.</summary>
        public event ViewChanged? Changed;

        /// <summary>Builds the view.</summary>
        /// <param name="colours">The colours of the members.</param>
        public BusLinesView(BusMemberColours colours)
        {
            _colours = colours;
            ClipToBounds = true;
            Focusable = true;
            MinHeight = 160;
        }

        /// <summary>Gets how far to the right the part shown starts.</summary>
        public double Offset => _offset;

        /// <summary>Gets how wide the whole picture is at the present scale.</summary>
        public double WholeWidth => _picture == null || _scale == null ? 0 : _scale.PlaceOf(_picture.End) + 24;

        /// <summary>Gets how wide the part shown is.</summary>
        public double ShownWidth => Math.Max(1, Bounds.Width - NamesWidth);

        /// <summary>Gets how the lines are at the moment under the pointer, in words; empty when it is not over them.</summary>
        public string UnderPointer
        {
            get
            {
                if (_picture == null || _scale == null || _pointer < NamesWidth)
                {
                    return string.Empty;
                }
                ulong moment = _scale.MomentAt(_pointer - NamesWidth + _offset, out _);
                return moment > _picture.End ? string.Empty : "At +" + BusTraceWriter.Length(moment - _picture.Start, _clockHz) + ": " + _picture.Describe(moment);
            }
        }

        /// <summary>Shows a picture.</summary>
        /// <param name="picture">The picture; null for none.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="keepPlace">True when it is the same transfer, only longer.</param>
        public void Show(BusLinePicture? picture, double clockHz, bool keepPlace)
        {
            _picture = picture;
            _clockHz = clockHz;
            if (!keepPlace)
            {
                _offset = 0;
            }
            Rescale();
        }

        /// <summary>Moves the part shown.</summary>
        /// <param name="offset">How far to the right it starts.</param>
        public void ScrollTo(double offset)
        {
            double last = Math.Max(0, WholeWidth - ShownWidth);
            double wanted = Math.Clamp(offset, 0, last);
            if (wanted != _offset)
            {
                _offset = wanted;
                InvalidateVisual();
                Changed?.Invoke();
            }
        }

        /// <summary>Makes the picture wider or narrower.</summary>
        /// <param name="factor">2 for twice as wide.</param>
        /// <param name="place">The place in the view that stays where it is.</param>
        public void Zoom(double factor, double place)
        {
            if (_picture == null || _scale == null)
            {
                return;
            }
            ulong stays = _scale.MomentAt(place + _offset, out _);
            double narrowest = ShownWidth / Math.Max(1, _picture.End - _picture.Start);
            _perCycle = Math.Clamp(_perCycle * factor, Math.Min(narrowest, 0.15), LargestScale);
            Rescale();
            ScrollTo(_scale.PlaceOf(stays) - place);
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            // A see-through ground, so the pointer is seen between the lines too.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (_picture == null || _scale == null)
            {
                return;
            }
            int lanes = LaneCount(_picture);
            double top = AxisHeight + BytesHeight;
            double laneHeight = Math.Min(44, (Bounds.Height - top) / lanes);
            IBrush text = Themes.ThemeBrushes.PrimaryText;
            for (int lane = 0; lane < lanes; lane++)
            {
                FormattedText name = Words(_picture.LineNames[lane], TextNormal, text, false);
                context.DrawText(name, new Point(0, top + (lane * laneHeight) + ((laneHeight - name.Height) / 2)));
            }
            context.DrawText(Words("Bytes", TextNormal, text, false), new Point(0, AxisHeight + 4));

            using (context.PushClip(new Rect(NamesWidth, 0, ShownWidth, Bounds.Height)))
            {
                DrawAxis(context, top + (lanes * laneHeight));
                DrawHandedOver(context, top, laneHeight, lanes);
                for (int lane = 0; lane < lanes; lane++)
                {
                    DrawLane(context, lane, top + (lane * laneHeight), laneHeight);
                }
                DrawFolds(context, top + (lanes * laneHeight));
                DrawBytes(context);
                DrawMarks(context, top + (lanes * laneHeight));
                if (_pointer >= NamesWidth)
                {
                    context.DrawLine(new Pen(Themes.ThemeBrushes.Accent, 1.5), new Point(_pointer, AxisHeight), new Point(_pointer, top + (lanes * laneHeight)));
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            // It draws with the theme's colours itself, so it must draw again when they change.
            Themes.ThemeManager.Instance.ThemeChanged += InvalidateVisual;
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            Themes.ThemeManager.Instance.ThemeChanged -= InvalidateVisual;
            base.OnDetachedFromVisualTree(e);
        }

        /// <inheritdoc/>
        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            ScrollTo(_offset);
            Changed?.Invoke();
        }

        /// <inheritdoc/>
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            PointAt(e.GetPosition(this).X);
        }

        /// <inheritdoc/>
        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            PointAt(-1);
        }

        /// <inheritdoc/>
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            // The wheel moves along the time, with Ctrl it zooms, as in a wide page.
            double turn = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
            if ((e.KeyModifiers & KeyModifiers.Control) != 0)
            {
                Zoom(turn > 0 ? 1.4 : 1 / 1.4, Math.Max(0, e.GetPosition(this).X - NamesWidth));
            }
            else
            {
                ScrollTo(_offset - (turn * 80));
            }
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.Key)
            {
                case Key.Left: ScrollTo(_offset - 80); break;
                case Key.Right: ScrollTo(_offset + 80); break;
                case Key.PageUp: ScrollTo(_offset - ShownWidth); break;
                case Key.PageDown: ScrollTo(_offset + ShownWidth); break;
                case Key.Home: ScrollTo(0); break;
                case Key.End: ScrollTo(WholeWidth); break;
                default: return;
            }
            e.Handled = true;
        }

        // RESET has a lane only when it moved: it hardly ever does.
        private static int LaneCount(BusLinePicture picture)
        {
            int count = picture.LineNames.Count;
            if (count < 5)
            {
                return Math.Max(1, count);
            }
            int lanes = 4;
            for (int i = 0; i < picture.Spans.Count; i++)
            {
                lanes = Math.Max(lanes, picture.Spans[i].Line + 1);
            }
            return lanes;
        }

        private static FormattedText Words(string words, double size, IBrush brush, bool mono)
        {
            Typeface face = new Typeface(mono ? UiParts.MonoFont : FontFamily.Default);
            return new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);
        }

        private static IBrush Faint(IBrush brush, double strength)
        {
            return brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, strength) : brush;
        }

        private void PointAt(double place)
        {
            if (place != _pointer)
            {
                _pointer = place;
                InvalidateVisual();
                Changed?.Invoke();
            }
        }

        private void Rescale()
        {
            _scale = _picture == null ? null : new BusTimeScale(_picture.Start, _picture.Moments, _perCycle, FoldWidth);
            _offset = Math.Clamp(_offset, 0, Math.Max(0, WholeWidth - ShownWidth));
            InvalidateVisual();
            Changed?.Invoke();
        }

        private double X(ulong moment) => NamesWidth + _scale!.PlaceOf(moment) - _offset;

        private IBrush BrushOf(int member) => Themes.ThemeBrushes.Get(_colours.KeyOf(member), Colors.Gray);

        // Times from the start of the transfer, at round numbers about 90 apart.
        private void DrawAxis(DrawingContext context, double bottom)
        {
            IBrush second = Themes.ThemeBrushes.SecondaryText;
            Pen grid = new Pen(Faint(second, 0.25), 1);
            double clock = _clockHz > 0 ? _clockHz : 1000;
            double step = NiceStep(90 / _perCycle / clock * 1000);
            double place = _offset;
            double end = _offset + ShownWidth;
            while (place < end)
            {
                ulong moment = _scale!.MomentAt(place, out _);
                double ms = Math.Ceiling(Math.Round((moment - _picture!.Start) / clock * 1000 / step, 6)) * step;
                ulong tick = _picture.Start + (ulong)(ms / 1000 * clock);
                double at = _scale.PlaceOf(tick);
                _scale.MomentAt(at, out bool folded);
                if (!folded && at >= place)
                {
                    double x = NamesWidth + at - _offset;
                    context.DrawLine(grid, new Point(x, AxisHeight), new Point(x, bottom));
                    string words = ms.ToString("0.###", CultureInfo.InvariantCulture) + (_clockHz > 0 ? " ms" : string.Empty);
                    context.DrawText(Words(words, TextSmall, second, false), new Point(x + 3, 2));
                    place = at + 60;
                }
                else
                {
                    place = Math.Max(place, at) + 4;
                }
            }
        }

        private static double NiceStep(double least)
        {
            double unit = Math.Pow(10, Math.Floor(Math.Log10(least)));
            double times = least / unit;
            return (times <= 1 ? 1 : times <= 2 ? 2 : times <= 5 ? 5 : 10) * unit;
        }

        private void DrawLane(DrawingContext context, int lane, double top, double height)
        {
            double high = top + 6;
            double low = top + height - 6;
            Pen edge = new Pen(Themes.ThemeBrushes.SecondaryText, 1.4);
            double at = NamesWidth;
            double right = Math.Min(Bounds.Width, X(_picture!.End));
            IReadOnlyList<BusLineSpan> spans = _picture.Spans;
            for (int i = 0; i < spans.Count; i++)
            {
                BusLineSpan span = spans[i];
                if (span.Line != lane)
                {
                    continue;
                }
                double from = X(span.Start);
                double to = Math.Max(X(span.End), from + 1);
                if (to < NamesWidth)
                {
                    continue;
                }
                if (from > Bounds.Width)
                {
                    break;
                }
                bool begins = from > at + 0.5 || (at <= NamesWidth && from > NamesWidth);
                if (begins)
                {
                    context.DrawLine(edge, new Point(at, high), new Point(from, high));
                    context.DrawLine(edge, new Point(from, high), new Point(from, low));
                }
                DrawLow(context, in span, from, to, high, low);
                bool goesOn = i + 1 < spans.Count && NextStartsAt(spans, i, span.End);
                if (!goesOn && span.End < _picture.End)
                {
                    context.DrawLine(edge, new Point(to, low), new Point(to, high));
                }
                at = Math.Max(at, to);
            }
            if (at < right)
            {
                context.DrawLine(edge, new Point(at, high), new Point(right, high));
            }
        }

        // True when the line stays low and only who pulls it changes.
        private static bool NextStartsAt(IReadOnlyList<BusLineSpan> spans, int index, ulong moment)
        {
            int line = spans[index].Line;
            for (int i = index + 1; i < spans.Count; i++)
            {
                if (spans[i].Line == line)
                {
                    return spans[i].Start == moment;
                }
            }
            return false;
        }

        // Low: a band in the colour of who pulls, cut in height when more than one does.
        private void DrawLow(DrawingContext context, in BusLineSpan span, double from, double to, double high, double low)
        {
            int holders = Math.Max(1, System.Numerics.BitOperations.PopCount(span.Holders));
            double each = (low - high) / holders;
            ulong left = span.Holders;
            for (int i = 0; i < holders; i++)
            {
                int member = left == 0 ? BusByteMark.UnknownMember : System.Numerics.BitOperations.TrailingZeroCount(left) - 1;
                left &= left - 1;
                IBrush brush = BrushOf(member);
                double top = high + (i * each);
                context.DrawRectangle(Faint(brush, 0.22), null, new Rect(from, top, to - from, each));
                context.DrawLine(new Pen(brush, 2), new Point(from, top + each), new Point(to, top + each));
            }
            double seen = Math.Max(from, NamesWidth);
            if (Math.Min(to, Bounds.Width) - seen > 30)
            {
                FormattedText who = Words(_picture!.NamesOf(in span), TextSmall, Themes.ThemeBrushes.PrimaryText, false);
                double place = PlaceBetweenFolds(seen, Math.Min(to, Bounds.Width), who.Width + 10);
                if (!double.IsNaN(place))
                {
                    context.DrawText(who, new Point(place + 5, ((high + low) / 2) - (who.Height / 2)));
                }
            }
        }

        // The first stretch of a band wide enough for its words that no fold covers; NaN for none, the
        // colour says who it is then.
        private double PlaceBetweenFolds(double from, double to, double width)
        {
            double start = from;
            for (int i = 0; i < _scale!.FoldCount; i++)
            {
                _scale.Fold(i, out double place, out _);
                double fold = NamesWidth + place - _offset;
                if (fold + FoldWidth <= start)
                {
                    continue;
                }
                if (fold >= to || fold - start >= width)
                {
                    break;
                }
                start = fold + FoldWidth;
            }
            return to - start >= width ? start : double.NaN;
        }

        private void DrawFolds(DrawingContext context, double bottom)
        {
            IBrush ground = Themes.ThemeBrushes.SectionBackground;
            Pen border = new Pen(Themes.ThemeBrushes.Border, 1);
            for (int i = 0; i < _scale!.FoldCount; i++)
            {
                _scale.Fold(i, out double place, out ulong cycles);
                double x = NamesWidth + place - _offset;
                if (x + FoldWidth < NamesWidth || x > Bounds.Width)
                {
                    continue;
                }
                context.DrawRectangle(ground, border, new Rect(x, AxisHeight, FoldWidth, bottom - AxisHeight));
                FormattedText words = Words("quiet " + BusTraceWriter.Length(cycles, _clockHz), TextSmall, Themes.ThemeBrushes.SecondaryText, false);
                Matrix turned = Matrix.CreateRotation(-Math.PI / 2)
                    * Matrix.CreateTranslation(x + ((FoldWidth - words.Height) / 2), ((AxisHeight + bottom) / 2) + (words.Width / 2));
                using (context.PushTransform(turned))
                {
                    context.DrawText(words, new Point(0, 0));
                }
            }
        }

        // A box ends where its byte was complete. One with no room for its words becomes a bar.
        private void DrawBytes(DrawingContext context)
        {
            IReadOnlyList<BusByteMark> bytes = _picture!.Bytes;
            double before = double.NegativeInfinity;
            for (int i = 0; i < bytes.Count; i++)
            {
                BusByteMark mark = bytes[i];
                double end = X(mark.Time);
                double start = before;
                before = end;
                if (end < NamesWidth)
                {
                    continue;
                }
                string words = mark.Value.ToString("X2", CultureInfo.InvariantCulture) + (mark.Name.Length > 0 ? " " + mark.Name : string.Empty);
                FormattedText text = Words(words, TextNormal, Themes.ThemeBrushes.PrimaryText, true);
                double room = end - start - 3;
                if (room < text.Width + 6 && mark.Name.Length > 0)
                {
                    text = Words(words.Substring(0, 2), TextNormal, Themes.ThemeBrushes.PrimaryText, true);
                }
                bool fits = room >= text.Width + 6;
                double width = fits ? text.Width + 10 : Math.Max(2, Math.Min(room, 6));
                if (fits && width > room)
                {
                    width = room;
                }
                if (end - width > Bounds.Width)
                {
                    return;
                }
                IBrush brush = BrushOf(mark.Member == BusByteMark.UnknownMember ? SenderOf(i) : mark.Member);
                context.DrawRectangle(Faint(brush, 0.16), new Pen(brush, 1), new Rect(end - width, AxisHeight + 2, width, BytesHeight - 6), 3, 3);
                if (fits)
                {
                    context.DrawText(text, new Point(end - width + ((width - text.Width) / 2), AxisHeight + 2 + ((BytesHeight - 6 - text.Height) / 2)));
                }
            }
        }

        // A data byte over the lines does not say which device sent it: the picture belongs to one
        // transfer, so it is the device that pulls lines in it.
        private int SenderOf(int index)
        {
            ulong moment = _picture!.Bytes[index].Time;
            IReadOnlyList<BusLineSpan> spans = _picture.Spans;
            for (int i = 0; i < spans.Count; i++)
            {
                // The sender holds CLK (line 1) after its last bit.
                if (spans[i].Line == 1 && spans[i].Start <= moment && moment <= spans[i].End && spans[i].Holders > 1)
                {
                    return System.Numerics.BitOperations.TrailingZeroCount(spans[i].Holders & ~1UL) - 1;
                }
            }
            return BusByteMark.UnknownMember;
        }

        private void DrawHandedOver(DrawingContext context, double top, double laneHeight, int lanes)
        {
            IReadOnlyList<BusByteMark> bytes = _picture!.Bytes;
            int i = 0;
            while (i < bytes.Count)
            {
                if (bytes[i].LinesNotMoved == 0)
                {
                    i++;
                    continue;
                }
                int first = i;
                while (i + 1 < bytes.Count && bytes[i + 1].LinesNotMoved == bytes[first].LinesNotMoved)
                {
                    i++;
                }
                double from = Math.Max(NamesWidth, X(bytes[first].Time) - 30);
                double to = Math.Min(Bounds.Width, X(bytes[i].Time) + 4);
                for (int lane = 0; lane < lanes && to > from; lane++)
                {
                    if ((bytes[first].LinesNotMoved & (1u << lane)) != 0)
                    {
                        DrawHatch(context, new Rect(from, top + (lane * laneHeight) + 8, to - from, laneHeight - 14), BrushOf(bytes[first].Member));
                    }
                }
                i++;
            }
        }

        private void DrawHatch(DrawingContext context, Rect area, IBrush brush)
        {
            using (context.PushClip(area))
            {
                Pen pen = new Pen(Faint(brush, 0.5), 1);
                for (double x = area.X - area.Height - (area.X % 9); x < area.Right; x += 9)
                {
                    context.DrawLine(pen, new Point(x, area.Bottom), new Point(x + area.Height, area.Y));
                }
                FormattedText words = Words("handed over as whole bytes, nothing on this line", TextSmall, Themes.ThemeBrushes.PrimaryText, false);
                if (words.Width + 12 <= area.Width)
                {
                    double y = area.Y + ((area.Height - words.Height) / 2);
                    context.DrawRectangle(Themes.ThemeBrushes.PanelBackground, null, new Rect(area.X + 6, y, words.Width + 8, words.Height));
                    context.DrawText(words, new Point(area.X + 10, y));
                }
            }
        }

        private void DrawMarks(DrawingContext context, double bottom)
        {
            Pen pen = new Pen(Themes.ThemeBrushes.PrimaryText, 1, new DashStyle(new double[] { 3, 3 }, 0));
            for (int i = 0; i < _picture!.MarkTimes.Count; i++)
            {
                double x = X(_picture.MarkTimes[i]);
                if (x >= NamesWidth && x <= Bounds.Width)
                {
                    context.DrawLine(pen, new Point(x, 0), new Point(x, bottom));
                    context.DrawText(Words(_picture.MarkTexts[i], TextSmall, Themes.ThemeBrushes.PrimaryText, false), new Point(x + 4, bottom - 16));
                }
            }
        }
    }
}
