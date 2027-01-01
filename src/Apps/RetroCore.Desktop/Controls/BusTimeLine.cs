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
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The transfers of a bus against time, a row for each device: how long each took, which went wrong, and
    /// where the quiet times are. The strip on top is the whole recording, with a frame around the part that
    /// stands large below it. The view goes along with the machine until the user moves it.
    /// </summary>
    public sealed class BusTimeLine : Control
    {
        private const double NamesWidth = 104;
        private const double StripHeight = 20;
        private const double AxisHeight = 18;
        private const double LaneHeight = 24;
        private const int MostLanes = 8;
        private const double Narrowest = 1e-6;

        private readonly BusMemberColours _colours;
        private readonly List<BusTransferRow> _rows = new List<BusTransferRow>();
        private readonly List<BusTraceMark> _marks = new List<BusTraceMark>();
        private readonly List<int> _lanes = new List<int>();
        private readonly List<string> _names = new List<string>();
        private double _clockHz = 1;
        private double _now;
        private int _chosen;
        private double _from;
        private double _span;
        private double _dragFrom = double.NaN;
        private double _dragView;
        private bool _dragged;

        /// <summary>A transfer was clicked.</summary>
        /// <param name="id">Its number.</param>
        public delegate void TransferAsked(int id);

        /// <summary>Raised when the user clicks a transfer.</summary>
        public event TransferAsked? TransferClicked;

        /// <summary>The part in sight changed.</summary>
        public delegate void ViewMoved();

        /// <summary>Raised when the part in sight changed.</summary>
        public event ViewMoved? Moved;

        /// <summary>Makes an empty time line.</summary>
        /// <param name="colours">The colours of the devices.</param>
        public BusTimeLine(BusMemberColours colours)
        {
            _colours = colours;
            ClipToBounds = true;
            Focusable = true;
            AutomationProperties.SetName(this, "Time line of the transfers");
        }

        /// <summary>Gets whether the view goes along with the machine.</summary>
        public bool IsLive { get; private set; } = true;

        /// <summary>Gets whether the whole recording is in sight.</summary>
        public bool ShowsWhole { get; private set; } = true;

        /// <summary>Gets the part in sight, in words.</summary>
        public string ViewText => _rows.Count == 0 ? string.Empty : Length(_span) + " in sight, from " + _from.ToString("0.000", CultureInfo.InvariantCulture) + " s";

        /// <summary>Gets how many rows of devices there are.</summary>
        public int LaneCount => _lanes.Count;

        private double First => _rows.Count == 0 ? 0 : _rows[0].Start / _clockHz;

        private double Whole => Math.Max(Narrowest, _now - First);

        private double Room => Math.Max(1, Bounds.Width - NamesWidth - 4);

        /// <summary>Shows transfers.</summary>
        /// <param name="rows">The transfers, oldest first.</param>
        /// <param name="marks">The marks, oldest first.</param>
        /// <param name="cards">What is on the bus.</param>
        /// <param name="source">Names the devices that are no longer there.</param>
        /// <param name="clockHz">The clock of the times.</param>
        /// <param name="now">The moment it is for the machine.</param>
        /// <param name="chosen">The chosen transfer; 0 for none.</param>
        public void Show(IReadOnlyList<BusTransferRow> rows, IReadOnlyList<BusTraceMark> marks, IReadOnlyList<BusMemberCard> cards, IBusTransferSource source, double clockHz, ulong now, int chosen)
        {
            _rows.Clear();
            for (int i = 0; i < rows.Count; i++) _rows.Add(rows[i]);
            _marks.Clear();
            for (int i = 0; i < marks.Count; i++) _marks.Add(marks[i]);
            _clockHz = clockHz > 0 ? clockHz : 1;
            _now = now / _clockHz;
            _chosen = chosen;

            int lanes = _lanes.Count;
            _lanes.Clear();
            _names.Clear();
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Number >= 0) AddLane(cards[i].Number, ShortName(cards[i].Title));
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_lanes.Contains(_rows[i].Member)) AddLane(_rows[i].Member, source.MemberName(_rows[i].Member));
            }
            if (lanes != _lanes.Count) InvalidateMeasure();
            if (ShowsWhole)
            {
                _from = First;
                _span = Whole;
            }
            else if (IsLive)
            {
                _from = Math.Max(First, _now - _span);
            }
            InvalidateVisual();
        }

        /// <summary>Shows the whole recording, and goes along with the machine.</summary>
        public void ShowWhole()
        {
            ShowsWhole = true;
            IsLive = true;
            _from = First;
            _span = Whole;
            OnMoved();
        }

        /// <summary>Goes back to what happens now, as near as it was.</summary>
        public void GoLive()
        {
            IsLive = true;
            _from = Math.Max(First, _now - _span);
            OnMoved();
        }

        /// <summary>Puts one transfer across most of the width.</summary>
        /// <param name="id">Its number.</param>
        public void ShowTransfer(int id)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Id != id) continue;
                double start = _rows[i].Start / _clockHz;
                double length = Math.Max(Narrowest, (_rows[i].End - _rows[i].Start) / _clockHz);
                See(start - (length * 0.1), length * 1.2);
                return;
            }
        }

        /// <summary>Zooms in or out.</summary>
        /// <param name="factor">2 shows half of the time, twice as large.</param>
        /// <param name="part">Where the picture stays, 0 for the left end and 1 for the right.</param>
        public void Zoom(double factor, double part)
        {
            double span = Math.Clamp(_span / factor, Narrowest, Whole);
            if (span >= Whole)
            {
                ShowWhole();
                return;
            }
            bool live = IsLive && part >= 1;
            See(_from + ((_span - span) * part), span);
            IsLive = live;
        }

        /// <summary>Gives the transfer at a place.</summary>
        /// <param name="place">The place.</param>
        /// <returns>The transfer; null for none.</returns>
        public BusTransferRow? At(Point place)
        {
            int lane = (int)Math.Floor((place.Y - StripHeight - AxisHeight) / LaneHeight);
            if (lane < 0 || lane >= Math.Min(MostLanes, _lanes.Count) || place.X < NamesWidth) return null;
            BusTransferRow? best = null;
            double nearest = 4;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Member != _lanes[lane]) continue;
                double from = X(_rows[i].Start / _clockHz);
                double to = Math.Max(from + 2, X(EndOf(_rows[i])));
                double away = place.X < from ? from - place.X : place.X > to ? place.X - to : 0;
                if (away < nearest || (away == 0 && nearest == 0))
                {
                    nearest = away;
                    best = _rows[i];
                }
            }
            return best;
        }

        /// <summary>Gives the middle of a transfer's box, for a test that clicks it.</summary>
        /// <param name="id">The transfer.</param>
        /// <returns>The place.</returns>
        public Point PlaceOf(int id)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Id != id) continue;
                double x = (X(_rows[i].Start / _clockHz) + X(EndOf(_rows[i]))) / 2;
                return new Point(x, StripHeight + AxisHeight + ((_lanes.IndexOf(_rows[i].Member) + 0.5) * LaneHeight));
            }
            return default;
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            // A see-through ground, so the pointer is seen between the boxes too.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (_rows.Count == 0) return;
            IBrush second = Themes.ThemeBrushes.SecondaryText;
            context.DrawText(Words("Whole recording", second, NamesWidth - 8), new Point(0, 3));
            int lanes = Math.Min(MostLanes, _lanes.Count);
            double bottom = StripHeight + AxisHeight + (lanes * LaneHeight);
            for (int i = 0; i < lanes; i++)
            {
                double top = StripHeight + AxisHeight + (i * LaneHeight);
                context.DrawRectangle(BrushOf(_lanes[i]), null, new Rect(0, top + 8, 8, 8), 2, 2);
                context.DrawText(Words(_names[i], Themes.ThemeBrushes.PrimaryText, NamesWidth - 20), new Point(14, top + 5));
                context.DrawLine(new Pen(Themes.ThemeBrushes.Border, 1), new Point(NamesWidth, top + LaneHeight - 0.5), new Point(Bounds.Width, top + LaneHeight - 0.5));
            }
            using (context.PushClip(new Rect(NamesWidth, 0, Room + 4, Bounds.Height)))
            {
                DrawStrip(context);
                DrawAxis(context, bottom);
                for (int i = 0; i < _rows.Count; i++)
                {
                    int lane = _lanes.IndexOf(_rows[i].Member);
                    if (lane < lanes) DrawBox(context, _rows[i], StripHeight + AxisHeight + (lane * LaneHeight));
                }
                Pen mark = new Pen(Themes.ThemeBrushes.Warning, 1.5);
                for (int i = 0; i < _marks.Count; i++)
                {
                    double x = X(_marks[i].Time / _clockHz);
                    if (x < NamesWidth || x > Bounds.Width) continue;
                    context.DrawLine(mark, new Point(x, StripHeight), new Point(x, bottom));
                    context.DrawText(Words(_marks[i].Text, Themes.ThemeBrushes.PrimaryText, 120), new Point(x + 4, StripHeight + 2));
                }
                double now = X(_now);
                if (now <= Bounds.Width) context.DrawLine(new Pen(Themes.ThemeBrushes.PrimaryText, 1.5), new Point(now - 1, StripHeight + AxisHeight), new Point(now - 1, bottom));
            }
        }

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
            return new Size(width, StripHeight + AxisHeight + (Math.Clamp(_lanes.Count, 1, MostLanes) * LaneHeight));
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
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Point place = e.GetPosition(this);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || place.X < NamesWidth) return;
            _dragFrom = place.X;
            _dragView = _from;
            _dragged = false;
            if (place.Y < StripHeight)
            {
                // A click in the strip goes there.
                _dragFrom = double.NaN;
                if (!ShowsWhole) See(First + ((place.X - NamesWidth) / Room * Whole) - (_span / 2), _span);
            }
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Point place = e.GetPosition(this);
            if (!double.IsNaN(_dragFrom))
            {
                if (Math.Abs(place.X - _dragFrom) > 4) _dragged = true;
                if (_dragged && !ShowsWhole) See(_dragView - ((place.X - _dragFrom) / Room * _span), _span);
                return;
            }
            BusTransferRow? row = At(place);
            string? tip = row == null ? null : row.What + "\n" + row.Time + " s, " + (row.IsFinished ? row.Took : "going on") + (row.Cause.Length > 0 ? "\n" + row.Cause : string.Empty);
            if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
        }

        /// <inheritdoc/>
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Pointer.Capture(null);
            bool click = !double.IsNaN(_dragFrom) && !_dragged;
            _dragFrom = double.NaN;
            BusTransferRow? row = click ? At(e.GetPosition(this)) : null;
            if (row != null) TransferClicked?.Invoke(row.Id);
        }

        /// <inheritdoc/>
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            Zoom(e.Delta.Y > 0 ? 1.5 : 1 / 1.5, Math.Clamp((e.GetPosition(this).X - NamesWidth) / Room, 0, 1));
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.Key)
            {
                case Key.Left: See(_from - (_span / 8), _span); break;
                case Key.Right: See(_from + (_span / 8), _span); break;
                case Key.Add: case Key.OemPlus: Zoom(2, 0.5); break;
                case Key.Subtract: case Key.OemMinus: Zoom(0.5, 0.5); break;
                case Key.End: GoLive(); break;
                default: return;
            }
            e.Handled = true;
        }

        // "Drive 8: Commodore 1541" is "Drive 8" here: the drawing above has the whole name.
        private static string ShortName(string title)
        {
            int colon = title.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 ? title.Substring(0, colon) : title;
        }

        private void AddLane(int member, string name)
        {
            _lanes.Add(member);
            _names.Add(name);
        }

        private void See(double from, double span)
        {
            ShowsWhole = span >= Whole;
            _span = Math.Clamp(span, Narrowest, Whole);
            _from = Math.Clamp(from, First - (_span * 0.1), Math.Max(First, _now - (_span * 0.9)));
            IsLive = ShowsWhole;
            OnMoved();
        }

        private void OnMoved()
        {
            InvalidateVisual();
            Moved?.Invoke();
        }

        private double X(double seconds) => NamesWidth + ((seconds - _from) / Math.Max(Narrowest, _span) * Room);

        private double EndOf(BusTransferRow row) => row.IsFinished ? row.End / _clockHz : _now;

        private IBrush BrushOf(int member) => Themes.ThemeBrushes.Get(_colours.KeyOf(member), Colors.Gray);

        private IBrush BrushOf(BusTransferRow row)
        {
            return row.IsFailed ? Themes.ThemeBrushes.Error : row.IsNote ? Themes.ThemeBrushes.Warning : BrushOf(row.Member);
        }

        private void DrawStrip(DrawingContext context)
        {
            double scale = Room / Whole;
            double first = First;
            double drawnTo = -1;
            context.DrawRectangle(Themes.ThemeBrushes.SectionBackground, null, new Rect(NamesWidth, 2, Room, StripHeight - 5), 3, 3);
            for (int i = 0; i < _rows.Count; i++)
            {
                double x = NamesWidth + ((_rows[i].Start / _clockHz - first) * scale);
                double end = NamesWidth + ((EndOf(_rows[i]) - first) * scale);
                bool odd = _rows[i].IsFailed || _rows[i].IsNote;
                if (end < drawnTo && !odd) continue;
                context.DrawRectangle(BrushOf(_rows[i]), null, new Rect(x, odd ? 2 : 6, Math.Max(1, end - x), odd ? StripHeight - 5 : StripHeight - 13));
                drawnTo = Math.Max(drawnTo, Math.Max(end, x + 1));
            }
            for (int i = 0; i < _marks.Count; i++)
            {
                double x = NamesWidth + ((_marks[i].Time / _clockHz - first) * scale);
                context.DrawLine(new Pen(Themes.ThemeBrushes.Warning, 1.5), new Point(x, 2), new Point(x, StripHeight - 3));
            }
            if (!ShowsWhole)
            {
                double from = NamesWidth + ((_from - first) * scale);
                context.DrawRectangle(null, new Pen(Themes.ThemeBrushes.Accent, 1.5), new Rect(from, 1, Math.Max(4, _span * scale), StripHeight - 3), 2, 2);
            }
        }

        private void DrawAxis(DrawingContext context, double bottom)
        {
            double step = NiceStep(_span * 110 / Room);
            double at = Math.Ceiling(_from / step) * step;
            string form = step >= 1 ? "0" : "0." + new string('0', Math.Min(6, (int)Math.Ceiling(-Math.Log10(step) - 1e-9)));
            Pen grid = new Pen(Themes.ThemeBrushes.Border, 1);
            for (; X(at) < Bounds.Width; at += step)
            {
                double x = X(at);
                context.DrawLine(grid, new Point(x, StripHeight), new Point(x, bottom));
                context.DrawText(Words(at.ToString(form, CultureInfo.InvariantCulture) + " s", Themes.ThemeBrushes.SecondaryText, 100), new Point(x + 3, StripHeight + 2));
            }
        }

        private static double NiceStep(double least)
        {
            double unit = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-9, least))));
            double times = least / unit;
            return (times <= 1 ? 1 : times <= 2 ? 2 : times <= 5 ? 5 : 10) * unit;
        }

        private void DrawBox(DrawingContext context, BusTransferRow row, double top)
        {
            double from = X(row.Start / _clockHz);
            double to = X(EndOf(row));
            if (to < NamesWidth || from > Bounds.Width) return;
            from = Math.Max(from, NamesWidth - 2);
            double width = Math.Max(2, Math.Min(to, Bounds.Width + 2) - from);
            IBrush brush = BrushOf(row);
            Rect box = new Rect(from, top + 3, width, LaneHeight - 7);
            using (context.PushOpacity(width < 24 ? 0.85 : 0.35))
            {
                context.DrawRectangle(brush, null, box, width < 6 ? 0 : 3, width < 6 ? 0 : 3);
            }
            if (width >= 24) context.DrawRectangle(null, new Pen(brush, 1), box, 3, 3);
            if (width >= 60)
            {
                int colon = row.What.IndexOf(": ", StringComparison.Ordinal);
                context.DrawText(Words(colon > 0 ? row.What.Substring(colon + 2) : row.What, Themes.ThemeBrushes.PrimaryText, width - 10), new Point(box.X + 5, box.Y + 1));
            }
            if (row.Id == _chosen) context.DrawRectangle(null, new Pen(Themes.ThemeBrushes.Accent, 2), box.Inflate(1.5), 4, 4);
        }

        private static string Length(double seconds)
        {
            return seconds >= 1 ? seconds.ToString("0.##", CultureInfo.InvariantCulture) + " s"
                : seconds >= 0.001 ? (seconds * 1000).ToString("0.##", CultureInfo.InvariantCulture) + " ms"
                : (seconds * 1000000).ToString("0.#", CultureInfo.InvariantCulture) + " us";
        }

        private static FormattedText Words(string words, IBrush brush, double most)
        {
            return new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 11, brush)
            {
                MaxTextWidth = Math.Max(10, most),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
        }
    }
}
