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
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws a bus as it is built: the computer at the left, the cable across, and the devices that hang on it.
    /// A bus whose lines are known by name (the serial bus) shows each line, and who pulls it low. The newest
    /// bytes stand on the cable in the colour of who sent them. A click on a device shows only its transfers.
    /// </summary>
    public sealed class BusDrawing : Panel
    {
        /// <summary>How many of the newest bytes are drawn at most.</summary>
        public const int MostBytes = 6;

        private const double ComputerWidth = 184;
        private const double BytesWidth = 196;
        private const double CardHeight = 64;
        private const double LowCardHeight = 28;
        private const double LineStep = 14;
        private const double Gap = 8;
        private const double NarrowestCard = 148;
        private const double WidestCard = 280;

        private readonly BusMemberColours _colours;
        private readonly Ground _ground;
        private readonly List<Card> _cards = new List<Card>();
        private readonly List<BusLineState> _lines = new List<BusLineState>();
        private readonly byte[] _bytes = new byte[MostBytes];
        private int _byteCount;
        private int _sender = -1;
        private int _device = -1;
        private bool _isActive;
        private int _perRow = 1;
        private bool _isLow;

        /// <summary>A device was clicked.</summary>
        /// <param name="member">Its number.</param>
        public delegate void DeviceAsked(int member);

        /// <summary>Raised when a device is clicked.</summary>
        public event DeviceAsked? DeviceClicked;

        /// <summary>Makes an empty drawing.</summary>
        /// <param name="colours">The colours of the devices.</param>
        public BusDrawing(BusMemberColours colours)
        {
            _colours = colours;
            _ground = new Ground(this);
            Children.Add(_ground);
            AutomationProperties.SetName(this, "The bus and what is on it");
        }

        /// <summary>Gets every device in words.</summary>
        public IReadOnlyList<string> Texts
        {
            get
            {
                string[] texts = new string[_cards.Count];
                for (int i = 0; i < texts.Length; i++) texts[i] = _cards[i].Words;
                return texts;
            }
        }

        /// <summary>
        /// Gets or sets whether there is little height: devices that need more than one row are then one line high
        /// each, and the rest of their words is in the tip.
        /// </summary>
        public bool IsLow
        {
            get => _isLow;
            set
            {
                if (_isLow == value) return;
                _isLow = value;
                InvalidateMeasure();
            }
        }

        /// <summary>Gets the newest bytes that are drawn, in hex; empty for none.</summary>
        public string BytesText => _byteCount == 0 ? string.Empty : Convert.ToHexString(_bytes, 0, _byteCount);

        private bool HasLowCards => _isLow && _cards.Count - 1 > _perRow;

        private double DeviceHeight => HasLowCards ? LowCardHeight : CardHeight;

        private double CableHeight => _lines.Count > 0 ? (_lines.Count * LineStep) + 12 : 34;

        /// <summary>Shows a bus.</summary>
        /// <param name="kind">What kind of bus.</param>
        /// <param name="cards">What is on it, the computer first.</param>
        /// <param name="lines">Its lines when they are known by name; empty otherwise.</param>
        /// <param name="chosen">The device whose transfers are shown alone; -1 for all.</param>
        public void Show(BusKind kind, IReadOnlyList<BusMemberCard> cards, IReadOnlyList<BusLineState> lines, int chosen)
        {
            bool same = cards.Count == _cards.Count;
            for (int i = 0; same && i < cards.Count; i++) same = _cards[i].Number == cards[i].Number && _cards[i].Kind == cards[i].Kind;
            if (!same)
            {
                _cards.Clear();
                Children.Clear();
                Children.Add(_ground);
                for (int i = 0; i < cards.Count; i++)
                {
                    Card card = new Card(cards[i], IconOf(kind, cards[i].Kind), _colours.KeyOf(cards[i].Number));
                    int number = cards[i].Number;
                    card.Click += (_, _) => DeviceClicked?.Invoke(number);
                    _cards.Add(card);
                    Children.Add(card);
                }
            }
            for (int i = 0; i < cards.Count; i++) _cards[i].Show(cards[i], chosen >= 0 && cards[i].Number == chosen);
            if (lines.Count != _lines.Count) InvalidateMeasure();
            _lines.Clear();
            for (int i = 0; i < lines.Count; i++) _lines.Add(lines[i]);
            _ground.InvalidateVisual();
        }

        /// <summary>Shows what goes over the cable.</summary>
        /// <param name="bytes">The newest bytes, oldest first.</param>
        /// <param name="device">The device they go to or come from; -1 for none.</param>
        /// <param name="toDevice">Whether the computer sent them.</param>
        /// <param name="isActive">Whether it goes on now; what is over is drawn faint.</param>
        public void ShowBytes(ReadOnlySpan<byte> bytes, int device, bool toDevice, bool isActive)
        {
            _byteCount = Math.Min(bytes.Length, MostBytes);
            bytes.Slice(bytes.Length - _byteCount).CopyTo(_bytes);
            _device = device;
            _sender = toDevice ? -1 : device;
            _isActive = isActive;
            _ground.InvalidateVisual();
        }

        /// <summary>Gives the line icon of a device.</summary>
        /// <param name="bus">The kind of bus it is on.</param>
        /// <param name="member">What kind of device.</param>
        /// <returns>The icon.</returns>
        public static string IconOf(BusKind bus, BusMemberKind member)
        {
            switch (member)
            {
                case BusMemberKind.Computer: return bus == BusKind.Scsi ? LineIcons.Workstation : bus == BusKind.Iec || bus == BusKind.Econet ? LineIcons.HomeComputer : LineIcons.PersonalComputer;
                case BusMemberKind.Disk: return bus == BusKind.Iec ? LineIcons.Floppy : LineIcons.HardDisk;
                case BusMemberKind.Tape: return LineIcons.Drive;
                case BusMemberKind.CdRom: return LineIcons.DiskPack;
                case BusMemberKind.Printer: return LineIcons.TextPage;
                case BusMemberKind.Card: return LineIcons.Modules;
                default: return bus == BusKind.Econet ? LineIcons.HomeComputer : LineIcons.Box;
            }
        }

        private void DrawGround(DrawingContext context)
        {
            if (_cards.Count == 0) return;
            double right = Bounds.Width;
            double left = ComputerWidth;
            if (_lines.Count > 0) DrawLines(context, left, right);
            else DrawCable(context, left, right);
            DrawBytes(context, left + (_lines.Count > 0 ? 40 : 8));
        }

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? 1000 : availableSize.Width;
            Columns(width, out _, out double each);
            _ground.Measure(availableSize);
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].IsLow = i > 0 && HasLowCards;
                _cards[i].Measure(i == 0 ? new Size(ComputerWidth, double.PositiveInfinity) : new Size(each, DeviceHeight));
            }
            int rows = Math.Max(1, (Math.Max(0, _cards.Count - 1) + _perRow - 1) / _perRow);
            return new Size(width, CableHeight + (rows * (DeviceHeight + Gap)) - Gap + 10);
        }

        /// <inheritdoc/>
        protected override Size ArrangeOverride(Size finalSize)
        {
            Columns(finalSize.Width, out double from, out double each);
            _ground.Arrange(new Rect(finalSize));
            _ground.InvalidateVisual();
            for (int i = 0; i < _cards.Count; i++)
            {
                if (i == 0)
                {
                    _cards[0].Arrange(new Rect(0, 0, ComputerWidth, Math.Max(CardHeight, _cards[0].DesiredSize.Height)));
                    continue;
                }
                int at = i - 1;
                _cards[i].Arrange(new Rect(from + ((at % _perRow) * (each + Gap)), CableHeight + 10 + ((at / _perRow) * (DeviceHeight + Gap)), each, DeviceHeight));
            }
            return finalSize;
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            // It draws with the theme's colours itself, so it must draw again when they change.
            Themes.ThemeManager.Instance.ThemeChanged += _ground.InvalidateVisual;
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            Themes.ThemeManager.Instance.ThemeChanged -= _ground.InvalidateVisual;
            base.OnDetachedFromVisualTree(e);
        }

        // Where the devices begin and how wide each is. In a wide window there is room for the bytes first.
        private void Columns(double width, out double from, out double each)
        {
            int devices = Math.Max(1, _cards.Count - 1);
            from = ComputerWidth + Gap + (HasRoomForBytes(width) ? BytesWidth : 0);
            double room = Math.Max(NarrowestCard, width - from);
            _perRow = Math.Clamp((int)((room + Gap) / (NarrowestCard + Gap)), 1, devices);
            each = Math.Min(WidestCard, ((room + Gap) / _perRow) - Gap);
        }

        private bool HasRoomForBytes(double width) => width - ComputerWidth - BytesWidth >= Math.Min(3, _cards.Count - 1) * (NarrowestCard + Gap);

        private IBrush BrushOf(int member) => Themes.ThemeBrushes.Get(_colours.KeyOf(member), Colors.Gray);

        // One thick cable: how its many lines stand is under Records.
        private void DrawCable(DrawingContext context, double left, double right)
        {
            double y = CableHeight / 2;
            IBrush brush = _isActive ? BrushOf(_sender) : Themes.ThemeBrushes.Border;
            context.DrawLine(new Pen(brush, 6, lineCap: PenLineCap.Round), new Point(left + 2, y), new Point(right - 3, y));
            for (int i = 1; i < _cards.Count && i <= _perRow; i++)
            {
                bool talks = _isActive && _cards[i].Number == _device;
                double x = _cards[i].Bounds.X + 20;
                context.DrawLine(new Pen(talks ? BrushOf(_device) : Themes.ThemeBrushes.Border, talks ? 4 : 3), new Point(x, y), new Point(x, _cards[i].Bounds.Y));
            }
        }

        // Every line by name: thin and high, or thick in the colour of who pulls it low.
        private void DrawLines(DrawingContext context, double left, double right)
        {
            for (int i = 1; i < _cards.Count && i <= _perRow; i++)
            {
                double x = _cards[i].Bounds.X + 20;
                context.DrawLine(new Pen(Themes.ThemeBrushes.Border, 3), new Point(x, 8), new Point(x, _cards[i].Bounds.Y));
            }
            for (int i = 0; i < _lines.Count; i++)
            {
                BusLineState line = _lines[i];
                double y = 8 + (i * LineStep);
                int holder = line.Holders.Length > 0 ? line.Holders[0] : -2;
                IBrush brush = line.IsLow ? BrushOf(holder) : Themes.ThemeBrushes.SecondaryText;
                FormattedText name = Words(line.Name, line.IsLow ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText, false);
                context.DrawText(name, new Point(left + 2, y - (name.Height / 2)));
                context.DrawLine(new Pen(brush, line.IsLow ? 4 : 1.2), new Point(left + 40, y), new Point(right - 3, y));
                for (int h = 0; h < line.Holders.Length; h++)
                {
                    Card? card = CardOf(line.Holders[h]);
                    if (card == null || !line.IsLow) continue;
                    double x = line.Holders[h] < 0 ? left + 40 : card.Bounds.X + 20;
                    context.DrawEllipse(BrushOf(line.Holders[h]), null, new Point(x, y), 4, 4);
                }
            }
        }

        private Card? CardOf(int member)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].Number == member) return _cards[i];
            }
            return null;
        }

        // The newest byte stands nearest to who sent it, and the arrow shows the way it goes.
        private void DrawBytes(DrawingContext context, double left)
        {
            if (_byteCount == 0 || !HasRoomForBytes(Bounds.Width)) return;
            double y = _lines.Count > 0 ? 8 + (DataLine() * LineStep) : CableHeight / 2;
            bool toDevice = _sender < 0;
            IBrush brush = BrushOf(_sender);
            const double Each = 24;
            using (context.PushOpacity(_isActive ? 1 : 0.55))
            {
                double start = left + 14;
                for (int i = 0; i < _byteCount; i++)
                {
                    int place = toDevice ? _byteCount - 1 - i : i;
                    Rect box = new Rect(start + (place * Each), y - 8, Each - 2, 16);
                    context.DrawRectangle(Themes.ThemeBrushes.PanelBackground, new Pen(brush, 1.5), box, 8, 8);
                    FormattedText words = Words(_bytes[i].ToString("X2", CultureInfo.InvariantCulture), Themes.ThemeBrushes.PrimaryText, true);
                    context.DrawText(words, new Point(box.X + ((box.Width - words.Width) / 2), y - (words.Height / 2)));
                }
                double tip = toDevice ? start + (_byteCount * Each) + 9 : left + 2;
                double back = toDevice ? tip - 8 : tip + 8;
                Pen arrow = new Pen(brush, 2.5, lineCap: PenLineCap.Round);
                context.DrawLine(arrow, new Point(back, y - 6), new Point(tip, y));
                context.DrawLine(arrow, new Point(back, y + 6), new Point(tip, y));
            }
        }

        private int DataLine()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].Name.Contains("DATA", StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        private static FormattedText Words(string words, IBrush brush, bool mono)
        {
            return new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(mono ? UiParts.MonoFont : FontFamily.Default), 11, brush);
        }

        /// <summary>The cable, the lines and the bytes, behind the cards: a panel cannot draw for itself.</summary>
        private sealed class Ground : Control
        {
            private readonly BusDrawing _owner;

            public Ground(BusDrawing owner)
            {
                _owner = owner;
                IsHitTestVisible = false;
            }

            public override void Render(DrawingContext context) => _owner.DrawGround(context);
        }

        /// <summary>One thing on the bus.</summary>
        private sealed class Card : Button
        {
            private readonly TextBlock _title;
            private readonly TextBlock _detail;
            private readonly TextBlock _state;
            private readonly string _colour;
            private string _stateBrush = string.Empty;
            private string _name = string.Empty;
            private bool _isLow;

            public Card(BusMemberCard card, string icon, string colour)
            {
                Number = card.Number;
                Kind = card.Kind;
                _colour = colour;
                Classes.Add("list-choice");
                Padding = new Thickness(10, 4);
                HorizontalAlignment = HorizontalAlignment.Stretch;
                VerticalAlignment = VerticalAlignment.Stretch;
                HorizontalContentAlignment = HorizontalAlignment.Stretch;
                VerticalContentAlignment = VerticalAlignment.Center;
                _title = UiParts.Text(string.Empty, bold: true);
                _detail = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
                // The card of the computer is narrow and has room below.
                if (card.Kind == BusMemberKind.Computer)
                {
                    _detail.TextWrapping = TextWrapping.Wrap;
                    _detail.TextTrimming = TextTrimming.None;
                }
                _state = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
                StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(_title);
                words.Children.Add(_detail);
                words.Children.Add(_state);
                Control sign = UiParts.Icon(icon, colour);
                sign.VerticalAlignment = VerticalAlignment.Top;
                sign.Margin = new Thickness(0, 2, 0, 0);
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                Grid.SetColumn(words, 1);
                grid.Children.Add(sign);
                grid.Children.Add(words);
                Content = grid;
            }

            public int Number { get; }

            public BusMemberKind Kind { get; }

            public string Words { get; private set; } = string.Empty;

            /// <summary>Gets or sets whether it is one line high.</summary>
            public bool IsLow
            {
                get => _isLow;
                set
                {
                    if (_isLow == value) return;
                    _isLow = value;
                    ShowRows();
                }
            }

            protected override Type StyleKeyOverride => typeof(Button);

            public void Show(BusMemberCard card, bool chosen)
            {
                Words = card.ToString();
                // What its mechanism does, e.g. the track the head is on, stands behind the name of its disk.
                _detail.Text = card.Detail.Length > 0 && card.Mechanism.Length > 0 ? card.Detail + ", " + card.Mechanism : card.Detail + card.Mechanism;
                _state.Text = card.Error.Length > 0 ? "Error: " + card.Error : card.State;
                _name = card.Title;
                ShowRows();
                string brush = card.Error.Length > 0 ? "ErrorPanelTextBrush" : card.IsBusy ? _colour : "SecondaryTextBrush";
                if (brush != _stateBrush)
                {
                    _stateBrush = brush;
                    UiParts.Themed(_state, TextBlock.ForegroundProperty, brush);
                }
                Classes.Set("chosen", chosen);
                AutomationProperties.SetName(this, Words);
                ToolTip.SetTip(this, Words + (Number < 0 ? string.Empty : chosen ? "\nClick to show the transfers of every device" : "\nClick to show only its transfers"));
            }

            private void ShowRows()
            {
                string detail = _detail.Text ?? string.Empty;
                _title.Text = _isLow && detail.Length > 0 ? _name + ", " + detail : _name;
                _detail.IsVisible = !_isLow && detail.Length > 0;
                _state.IsVisible = !_isLow && (_state.Text ?? string.Empty).Length > 0;
            }
        }
    }
}
