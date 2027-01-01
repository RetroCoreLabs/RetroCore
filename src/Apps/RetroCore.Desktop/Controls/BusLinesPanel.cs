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
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The lines of the chosen transfer, with who pulls them, a scroll bar along the time, and buttons
    /// for zooming and for the next part of a transfer too long for one picture.
    /// </summary>
    public sealed class BusLinesPanel : UserControl
    {
        private readonly BusMemberColours _colours;
        private readonly BusLinesView _view;
        private readonly ScrollBar _scroll;
        private readonly WrapPanel _legend;
        private readonly TextBlock _under;
        private readonly TextBlock _note;
        private readonly TextBlock _part;
        private readonly Button _earlier;
        private readonly Button _later;
        private BusLinePicture? _picture;
        private bool _syncing;

        /// <summary>The user asks for another part of the transfer.</summary>
        /// <param name="firstChange">The line change to start with.</param>
        public delegate void PartAsked(int firstChange);

        /// <summary>Raised when the user asks for an earlier or later part.</summary>
        public event PartAsked? PartWanted;

        /// <summary>Builds the panel.</summary>
        /// <param name="colours">The colours of the members.</param>
        public BusLinesPanel(BusMemberColours colours)
        {
            _colours = colours;
            _view = new BusLinesView(colours);
            _view.Changed += OnViewChanged;
            _scroll = new ScrollBar { Orientation = Orientation.Horizontal, Visibility = ScrollBarVisibility.Visible, AllowAutoHide = false };
            AutomationProperties.SetName(_scroll, "Time");
            _scroll.PropertyChanged += OnScrollChanged;

            // The names go on to a next row when the panel is narrow, rather than over the text at their right.
            _legend = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 12, LineSpacing = 2, VerticalAlignment = VerticalAlignment.Center };
            _part = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _earlier = UiParts.IconOnlyButton(LineIcons.ChevronLeft, "Earlier part of the transfer");
            _earlier.Click += (_, _) => Ask(-1);
            _later = UiParts.IconOnlyButton(LineIcons.ChevronRight, "Later part of the transfer");
            _later.Click += (_, _) => Ask(1);
            Button wider = UiParts.IconOnlyButton(LineIcons.Plus, "Zoom in (Ctrl and the mouse wheel)");
            wider.Click += (_, _) => _view.Zoom(2, 0);
            Button narrower = UiParts.IconOnlyButton("M3,8 L13,8", "Zoom out (Ctrl and the mouse wheel)");
            narrower.Click += (_, _) => _view.Zoom(0.5, 0);

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Top, Height = 28 };
            right.Children.Add(_part);
            right.Children.Add(_earlier);
            right.Children.Add(_later);
            right.Children.Add(narrower);
            right.Children.Add(wider);
            Grid head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 28 };
            Grid.SetColumn(right, 1);
            head.Children.Add(_legend);
            head.Children.Add(right);

            _note = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _note.TextWrapping = TextWrapping.Wrap;
            _note.VerticalAlignment = VerticalAlignment.Top;
            _under = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
            _under.Height = 16;

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"), RowSpacing = 4 };
            Control[] rows = { head, _note, _view, _scroll, _under };
            for (int i = 0; i < rows.Length; i++)
            {
                Grid.SetRow(rows[i], i);
                root.Children.Add(rows[i]);
            }
            // In a low window it scrolls, rather than drawing one part over another.
            Content = new ScrollViewer { Content = root };
            Show(null, 0, false, string.Empty);
        }

        /// <summary>Gets the picture shown, or null.</summary>
        public BusLinePicture? Picture => _picture;

        /// <summary>Gets what is said in place of a picture, or above one that lacks its start.</summary>
        public string Note => _note.Text ?? string.Empty;

        /// <summary>Gets the row of colours and names above the drawing (for tests).</summary>
        public Panel Legend => _legend;

        /// <summary>Gets the text that says which part is shown, at the right of that row (for tests).</summary>
        public Control PartText => _part;

        /// <summary>Gets the view, for scrolling and zooming by a command.</summary>
        public BusLinesView View => _view;

        /// <summary>Shows a picture.</summary>
        /// <param name="picture">The picture; null for none.</param>
        /// <param name="clockHz">The CPU's clock; 0 when it is not known.</param>
        /// <param name="keepPlace">True when it is the same part of the same transfer, only longer.</param>
        /// <param name="note">What to say; empty for nothing.</param>
        public void Show(BusLinePicture? picture, double clockHz, bool keepPlace, string note)
        {
            _picture = picture;
            _note.Text = note;
            _note.IsVisible = note.Length > 0;
            _view.IsVisible = picture != null;
            _scroll.IsVisible = picture != null;
            int count = picture == null ? 0 : picture.ChangesInAll;
            bool parts = count > BusLinePicture.MostChanges;
            _part.IsVisible = parts;
            _earlier.IsVisible = parts;
            _later.IsVisible = parts;
            if (parts)
            {
                int last = Math.Min(count, picture!.FirstChange + BusLinePicture.MostChanges);
                _part.Text = "changes " + Number(picture.FirstChange + 1) + " to " + Number(last) + " of " + Number(count);
                _earlier.IsEnabled = picture.FirstChange > 0;
                _later.IsEnabled = last < count;
            }
            BuildLegend();
            _view.Show(picture, clockHz, keepPlace);
        }

        /// <summary>Asks for the part before or after the one shown.</summary>
        /// <param name="way">-1 for earlier, 1 for later.</param>
        public void Ask(int way)
        {
            if (_picture == null)
            {
                return;
            }
            int first = Math.Max(0, _picture.FirstChange + (way * BusLinePicture.MostChanges));
            if (first < _picture.ChangesInAll && first != _picture.FirstChange)
            {
                PartWanted?.Invoke(first);
            }
        }

        private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

        // Only those that pull a line in this picture, each with its name beside its colour.
        private void BuildLegend()
        {
            _legend.Children.Clear();
            if (_picture == null)
            {
                return;
            }
            ulong seen = 0;
            bool unknown = false;
            for (int i = 0; i < _picture.Spans.Count; i++)
            {
                seen |= _picture.Spans[i].Holders;
                unknown |= _picture.Spans[i].Holders == 0;
            }
            _legend.Children.Add(UiParts.Text("Pulled low by", "SecondaryTextBrush"));
            for (; seen != 0; seen &= seen - 1)
            {
                int member = System.Numerics.BitOperations.TrailingZeroCount(seen) - 1;
                AddLegend(member, _picture.NameOf(member));
            }
            if (unknown)
            {
                AddLegend(-2, "not known");
            }
        }

        private void AddLegend(int member, string words)
        {
            Border colour = new Border { Width = 14, Height = 10, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
            UiParts.Themed(colour, Border.BackgroundProperty, _colours.KeyOf(member));
            StackPanel pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            pair.Children.Add(colour);
            pair.Children.Add(UiParts.Text(words, "SecondaryTextBrush"));
            _legend.Children.Add(pair);
        }

        private void OnViewChanged()
        {
            _syncing = true;
            double shown = _view.ShownWidth;
            _scroll.Maximum = Math.Max(0, _view.WholeWidth - shown);
            _scroll.ViewportSize = shown;
            _scroll.LargeChange = shown;
            _scroll.SmallChange = 40;
            _scroll.Value = _view.Offset;
            _syncing = false;
            _under.Text = _view.UnderPointer;
        }

        private void OnScrollChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (!_syncing && e.Property == RangeBase.ValueProperty)
            {
                _view.ScrollTo(_scroll.Value);
            }
        }
    }
}
