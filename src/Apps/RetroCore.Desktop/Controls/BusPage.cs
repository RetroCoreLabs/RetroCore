//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The page of one bus: what happens now in one sentence, the bus drawn with what hangs on it, the transfers
    /// against time, and the story with the details of the chosen line.
    /// </summary>
    public sealed class BusPage : UserControl, IBusPage
    {
        // In a lower page the time line is folded, or the story would have no room.
        private const double TimeLineHeight = 560;

        // A bus where nothing moved for so long is quiet.
        private const double QuietSeconds = 0.5;

        private readonly BusActivityWindow _window;
        private readonly BusReading _reading;
        private readonly BusReading[] _readings;
        private readonly BusToolRow _tools;
        private readonly TextBlock _now;
        private readonly TextBlock _nowMore;
        private readonly TextBlock _pill;
        private readonly Border _pillBox;
        private readonly BusDrawing _drawing;
        private readonly BusTimeLine _time;
        private readonly Border _timeCard;
        private readonly Button _fold;
        private readonly StackPanel _timeButtons;
        private readonly TextBlock _timeWords;
        private readonly Button _wholeButton;
        private readonly Button _liveButton;
        private readonly Button _transferButton;
        private readonly List<BusStoryLine> _newest = new List<BusStoryLine>();
        private readonly List<BusTransferRow> _newestRows = new List<BusTransferRow>();
        private bool _folded;
        private bool _foldChosen;
        private bool _isRunning;

        /// <summary>Makes the page.</summary>
        /// <param name="window">The window.</param>
        /// <param name="engine">The engine with the machine.</param>
        /// <param name="entry">The bus.</param>
        public BusPage(BusActivityWindow window, EmulationEngine engine, DebugBusEntry entry)
        {
            _window = window;
            _reading = new BusReading(entry);
            _readings = new[] { _reading };
            _tools = new BusToolRow(window, engine, entry.Id, entry.Kind);

            _now = UiParts.Text(string.Empty, size: 20, bold: true);
            _nowMore = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _pill = UiParts.Text(string.Empty, size: 11);
            _pillBox = new Border { Child = _pill, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Top };
            UiParts.Themed(_pillBox, Border.BorderBrushProperty, "BorderBrush");
            StackPanel sentence = new StackPanel();
            sentence.Children.Add(_now);
            sentence.Children.Add(_nowMore);
            Grid nowRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(_pillBox, 1);
            nowRow.Children.Add(sentence);
            nowRow.Children.Add(_pillBox);
            _drawing = new BusDrawing(_reading.Colours);
            _drawing.DeviceClicked += OnDeviceClicked;
            StackPanel nowPanel = new StackPanel { Spacing = 8 };
            nowPanel.Children.Add(nowRow);
            nowPanel.Children.Add(_drawing);
            Border nowCard = UiParts.Panel(nowPanel);
            nowCard.Padding = new Thickness(12, 8);

            _time = new BusTimeLine(_reading.Colours);
            _time.TransferClicked += id => Area.Choose(_reading.Entry.Id, id);
            _time.Moved += DrawTimeHead;
            _fold = UiParts.IconOnlyButton(LineIcons.ChevronDown, "Fold the time line");
            _fold.Click += (_, _) => { _foldChosen = true; Folded = !_folded; };
            _timeWords = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
            _wholeButton = Choice("Whole", "Show the whole recording");
            _wholeButton.Click += (_, _) => _time.ShowWhole();
            _transferButton = Choice("Transfer", "Put the chosen transfer across the width");
            _transferButton.Click += (_, _) => _time.ShowTransfer(Area.Chosen);
            _liveButton = Choice("Now", "Go along with the machine (End)");
            _liveButton.Click += (_, _) => _time.GoLive();
            Button narrower = UiParts.IconOnlyButton("M3,8 L13,8", "Zoom out (mouse wheel)");
            narrower.Click += (_, _) => Zoom(false);
            Button wider = UiParts.IconOnlyButton(LineIcons.Plus, "Zoom in (mouse wheel)");
            wider.Click += (_, _) => Zoom(true);
            _timeButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            Control[] buttons = { _wholeButton, _transferButton, _liveButton, narrower, wider };
            for (int i = 0; i < buttons.Length; i++) _timeButtons.Children.Add(buttons[i]);
            Grid timeHead = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8 };
            Control[] head = { _fold, UiParts.Text("Time line", bold: true), _timeWords, _timeButtons };
            for (int i = 0; i < head.Length; i++)
            {
                Grid.SetColumn(head[i], i);
                timeHead.Children.Add(head[i]);
            }
            StackPanel timePanel = new StackPanel { Spacing = 4 };
            timePanel.Children.Add(timeHead);
            timePanel.Children.Add(_time);
            _timeCard = UiParts.Panel(timePanel);
            _timeCard.Padding = new Thickness(8, 4, 8, 8);

            Area = new BusStoryArea(false, _reading.Colours);
            Area.ReadWanted += window.RefreshNow;
            Area.RecordOnlyWanted += text => window.Do("bus.filter " + entry.Id + " " + text);

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 8 };
            Control[] parts = { _tools, nowCard, _timeCard, Area };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], i);
                root.Children.Add(parts[i]);
            }
            Content = root;
            SizeChanged += (_, _) =>
            {
                if (Bounds.Height <= 0) return;
                _drawing.IsLow = Bounds.Height < TimeLineHeight;
                if (!_foldChosen) Folded = _drawing.IsLow;
            };
        }

        /// <summary>Gets the lists and the details.</summary>
        public BusStoryArea Area { get; }

        /// <inheritdoc/>
        public BusStoryArea? Lists => Area;

        /// <inheritdoc/>
        public BusToolRow Tools => _tools;

        /// <summary>Gets the drawing of the bus.</summary>
        public BusDrawing Drawing => _drawing;

        /// <summary>Gets the time line.</summary>
        public BusTimeLine TimeLine => _time;

        /// <summary>Gets the sentence about what happens now.</summary>
        public string NowText => _now.Text ?? string.Empty;

        /// <summary>Gets the row under that sentence.</summary>
        public string NowMoreText => _nowMore.Text ?? string.Empty;

        /// <summary>Gets or sets whether the time line is folded away.</summary>
        public bool Folded
        {
            get => _folded;
            set
            {
                _folded = value;
                string tip = value ? "Show the time line" : "Fold the time line";
                _fold.Content = UiParts.Icon(value ? LineIcons.ChevronRight : LineIcons.ChevronDown);
                ToolTip.SetTip(_fold, tip);
                AutomationProperties.SetName(_fold, tip);
                DrawTimeHead();
            }
        }

        /// <summary>Zooms the time line.</summary>
        /// <param name="wider">True for a shorter time, drawn larger.</param>
        public void Zoom(bool wider) => _time.Zoom(wider ? 2 : 0.5, _time.IsLive ? 1 : 0.5);

        /// <summary>Moves the time line.</summary>
        /// <param name="how">whole, transfer, now, in or out.</param>
        public void MoveTime(string how)
        {
            Folded = false;
            switch (how)
            {
                case "whole": _time.ShowWhole(); break;
                case "transfer": _time.ShowTransfer(Area.Chosen); break;
                case "now": _time.GoLive(); break;
                case "in": Zoom(true); break;
                case "out": Zoom(false); break;
            }
        }

        /// <inheritdoc/>
        public void Read(MachineBase machine, IReadOnlyList<DebugBusEntry> buses, bool isRunning)
        {
            _isRunning = isRunning;
            bool frozen = _window.IsFrozen;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id != _reading.Entry.Id) continue;
                if (frozen) _reading.ReadCounts(buses[i]);
                else _reading.Read(machine, buses[i]);
            }
            _tools.Read(machine, _reading.Trace);
            Area.Read(_readings, null, frozen, WhyEmpty());
        }

        /// <inheritdoc/>
        public void Draw()
        {
            _tools.Draw();
            Area.Draw();
            if (!_window.IsFrozen)
            {
                DrawNow();
                _time.Show(_reading.Rows, _reading.Marks, _reading.Cards, _reading.Source!, _reading.ClockHz, _reading.Now, Area.Chosen);
            }
            _drawing.Show(_reading.Entry.Kind, _reading.Cards, _reading.Lines, Area.Filter.Device);
            DrawTimeHead();
        }

        /// <inheritdoc/>
        public string StatusText()
        {
            string counts = Number(_reading.Rows.Count) + (_reading.Rows.Count == 1 ? " transfer, " : " transfers, ") + Number(_reading.Problems) + (_reading.Problems == 1 ? " problem" : " problems");
            return (_reading.IsTracing ? "Recording, " : "Recording is off, ") + counts;
        }

        /// <inheritdoc/>
        public string KeptText()
        {
            return Number(_reading.Kept) + " records kept" + _reading.LostText;
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static Button Choice(string words, string tip)
        {
            Button button = new Button { Content = words, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            button.Classes.Add("list-choice");
            ToolTip.SetTip(button, tip);
            return button;
        }

        private string WhyEmpty()
        {
            return _reading.IsTracing
                ? "Nothing has gone over the bus yet. What the computer asks, and what comes of it, shows here."
                : "Recording is off. Press Record, and what goes over the bus shows here.";
        }

        // A click on a device shows only its transfers, a second click shows all again.
        private void OnDeviceClicked(int member)
        {
            BusTransferFilter was = Area.Filter;
            Area.Filter = new BusTransferFilter(member < 0 || was.Device == member ? BusTransferFilter.Every : member, was.Channel, was.ErrorsOnly);
        }

        // The sentence is the newest line of the story, so the two never tell different things.
        private void DrawNow()
        {
            string moment = _reading.ClockHz > 0 ? (_reading.Now / _reading.ClockHz).ToString("0.0", CultureInfo.InvariantCulture) + " s" : string.Empty;
            _pill.Text = (_isRunning ? "Now " : "Stands still at ") + moment;
            BusStoryLine? line = Newest();
            if (line == null)
            {
                _now.Text = _reading.IsTracing ? "Nothing has gone over the bus yet" : "Recording is off";
                _nowMore.Text = _reading.IsTracing ? "Everything that goes over it from now on is recorded." : "Press Record to see what goes over the bus.";
                _drawing.ShowBytes(default, -1, false, false);
                return;
            }
            BusTransferRow last = line.Last!;
            double quiet = _reading.Now > last.End && _reading.ClockHz > 0 ? (_reading.Now - last.End) / _reading.ClockHz : 0;
            bool active = line.IsGoingOn || quiet < QuietSeconds;
            _now.Text = line.Text;
            string bytes = line.Bytes.Length > 0 ? line.Bytes : "no data";
            _nowMore.Text = line.IsGoingOn ? bytes + " so far"
                : line.Cause.Length > 0 ? line.Cause
                : bytes + (last.Result.Length > 0 ? ", " + last.Result : string.Empty)
                    + (active ? string.Empty : ". Quiet since " + (last.End / _reading.ClockHz).ToString("0.000", CultureInfo.InvariantCulture) + " s");
            _drawing.ShowBytes(_reading.NewestBytes, last.Member, _reading.BytesGoToDevice, active);
        }

        private BusStoryLine? Newest()
        {
            // So many that the newest line is the same as in the list, as long as it stands for no more.
            const int Enough = 1000;
            _newestRows.Clear();
            for (int i = System.Math.Max(0, _reading.Rows.Count - Enough); i < _reading.Rows.Count; i++) _newestRows.Add(_reading.Rows[i]);
            _newest.Clear();
            BusStoryLine.Tell(_reading.Entry.Id, _newestRows, _reading.Marks, BusTransferFilter.None, string.Empty, _reading.ClockHz, _newest);
            for (int i = _newest.Count - 1; i >= 0; i--)
            {
                if (!_newest[i].IsMark) return _newest[i];
            }
            return null;
        }

        private void DrawTimeHead()
        {
            _timeCard.IsVisible = _reading.Rows.Count > 0;
            _time.IsVisible = !_folded;
            _timeButtons.IsVisible = !_folded;
            _timeWords.Text = _folded ? string.Empty : _time.ViewText;
            _wholeButton.Classes.Set("chosen", _time.ShowsWhole);
            _liveButton.Classes.Set("chosen", _time.IsLive && !_time.ShowsWhole);
            _transferButton.IsEnabled = Area.Chosen != 0;
        }
    }
}
