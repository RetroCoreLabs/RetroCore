//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The page of the memory bus: a picture of the whole address space, a square for each piece of it, in the
    /// colour of what is done there and bright while it is done; and the newest accesses in words. It watches
    /// only while the page is open and the bus records: the processor is slower while every access is seen.
    /// </summary>
    public sealed class BusMemoryPage : UserControl, IBusPage
    {
        private const int DecayPerRefresh = 8;
        private const int MostRecent = 200;
        private const double TopEdge = 4;
        private const string HoverHelp = "Move the mouse over the picture to see what a square is.";

        private readonly BusActivityWindow _window;
        private readonly EmulationEngine _engine;
        private readonly string _busId;
        private readonly BusToolRow _tools;
        private readonly BusReading _reading;
        private readonly BusReading[] _readings;
        private readonly BusStoryArea _records;
        private readonly Button _clearPicture;
        private readonly WrapPanel _kinds;
        private readonly BusActivityHeatmapControl _heatmap;
        private readonly TextBlock _off;
        private readonly TextBlock _axis;
        private readonly TextBlock _hover;
        private readonly TextBlock _totals;
        private readonly ListBox _recentList;
        private readonly ObservableCollection<string> _recentRows = new ObservableCollection<string>();
        private readonly RecentSink _recent = new RecentSink(MostRecent);
        private readonly List<string> _fresh = new List<string>();
        private IBusActivitySource? _source;
        private BusActivityMap? _map;
        private BusActivityMap? _drawnMap;
        private MachineBase? _machine;
        private int _kindMask;
        private int _clears;
        private bool _isTracing;
        private int _kept;
        private string _lost = string.Empty;

        /// <summary>Makes the page.</summary>
        /// <param name="window">The window.</param>
        /// <param name="engine">The engine with the machine.</param>
        /// <param name="entry">The memory bus.</param>
        public BusMemoryPage(BusActivityWindow window, EmulationEngine engine, DebugBusEntry entry)
        {
            _window = window;
            _engine = engine;
            _busId = entry.Id;
            _tools = new BusToolRow(window, engine, entry.Id, entry.Kind);
            _reading = new BusReading(entry);
            _readings = new[] { _reading };
            // The memory tells no transfers, so its lists are the records only, with the filter row above them.
            _records = new BusStoryArea(false, _reading.Colours, true) { MinHeight = 120 };
            _records.ReadWanted += window.RefreshNow;
            _records.RecordOnlyWanted += text => window.Do("bus.filter " + entry.Id + " " + text);
            _kinds = new WrapPanel { ItemSpacing = 12, LineSpacing = 4 };
            _hover = UiParts.Text(HoverHelp, size: 11, mono: true);
            _hover.TextWrapping = TextWrapping.Wrap;
            _hover.MinHeight = 32;
            _hover.VerticalAlignment = VerticalAlignment.Top;
            _heatmap = new BusActivityHeatmapControl();
            AutomationProperties.SetName(_heatmap, "Picture of the memory");
            _heatmap.PointerMoved += OnPointerMovedOverMap;
            _heatmap.PointerExited += (_, _) => _hover.Text = HoverHelp;
            _off = UiParts.Text("Recording is off. Press Record, and every piece of the memory lights up here as it is used. The machine is slower while every access is recorded.", "SecondaryTextBrush");
            _off.TextWrapping = TextWrapping.Wrap;
            _off.TextTrimming = TextTrimming.None;
            _off.TextAlignment = TextAlignment.Center;
            _off.MaxWidth = 420;
            _off.HorizontalAlignment = HorizontalAlignment.Center;
            Grid picture = new Grid();
            picture.Children.Add(_heatmap);
            picture.Children.Add(_off);
            Border pictureCard = UiParts.Panel(picture);

            _axis = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
            _axis.TextWrapping = TextWrapping.Wrap;
            _totals = UiParts.Text(string.Empty, size: 11);
            _totals.TextWrapping = TextWrapping.Wrap;
            _totals.TextTrimming = TextTrimming.None;
            _recentList = new ListBox
            {
                ItemsSource = _recentRows,
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<string>((line, _) => UiParts.Text(line ?? string.Empty, size: 11, mono: true)),
            };
            AutomationProperties.SetName(_recentList, "Newest accesses");
            Style tight = new Style(x => x.OfType<ListBoxItem>());
            tight.Setters.Add(new Setter(PaddingProperty, new Thickness(0, 1)));
            tight.Setters.Add(new Setter(MinHeightProperty, 0.0));
            _recentList.Styles.Add(tight);
            StackPanel facts = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
            facts.Children.Add(_axis);
            facts.Children.Add(_totals);
            facts.Children.Add(UiParts.Text("Under the pointer", bold: true));
            facts.Children.Add(_hover);
            facts.Children.Add(UiParts.Text("Newest accesses", bold: true));
            Grid side = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(_recentList, 1);
            side.Children.Add(facts);
            side.Children.Add(_recentList);
            Border sideCard = UiParts.Panel(side);
            GridSplitter splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            Grid body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,340") };
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(sideCard, 2);
            body.Children.Add(pictureCard);
            body.Children.Add(splitter);
            body.Children.Add(sideCard);

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,3*,2*"), RowSpacing = 8 };
            // Only the picture starts afresh, e.g. just before the thing to look at; what was recorded stays.
            _clearPicture = new Button { Content = "Clear picture", MinWidth = 0, VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(_clearPicture, "Make every square black and count from zero. What was recorded stays");
            _clearPicture.Click += (_, _) => ClearPicture();
            Grid kindsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(_clearPicture, 1);
            kindsRow.Children.Add(_kinds);
            kindsRow.Children.Add(_clearPicture);
            Grid.SetRow(kindsRow, 1);
            Grid.SetRow(body, 2);
            Grid.SetRow(_records, 3);
            root.Children.Add(_tools);
            root.Children.Add(kindsRow);
            root.Children.Add(body);
            root.Children.Add(_records);
            Content = root;
        }

        /// <inheritdoc/>
        public BusToolRow Tools => _tools;

        /// <inheritdoc/>
        public BusStoryArea? Lists => _records;

        /// <summary>Gets what was counted in each piece of the memory; null while it does not watch.</summary>
        public BusActivityMap? Map => _map;

        /// <summary>Gets the picture.</summary>
        public BusActivityHeatmapControl Heatmap => _heatmap;

        /// <summary>Gets how many accesses are listed in words.</summary>
        public IReadOnlyList<string> RecentTexts => _recentRows;

        /// <summary>Gets the totals.</summary>
        public string TotalsText => _totals.Text ?? string.Empty;

        /// <summary>Gets what the axis is.</summary>
        public string AxisText => _axis.Text ?? string.Empty;

        /// <summary>Shows or hides a kind of access in the picture.</summary>
        /// <param name="kind">The kind.</param>
        /// <param name="on">Whether it is shown.</param>
        public void ShowKind(BusActivityKind kind, bool on)
        {
            _kindMask = on ? _kindMask | (int)kind : _kindMask & ~(int)kind;
            _heatmap.SetMap(_map, _kindMask);
        }

        /// <summary>Empties the picture, its counts and the list beside it. What was recorded stays.</summary>
        public void ClearPicture()
        {
            _map?.Clear();
            _recentRows.Clear();
            _heatmap.Repaint();
            _window.RefreshNow();
        }

        /// <summary>Gives the words for a piece of the memory: where it is, and how often it was used and how.</summary>
        /// <param name="cell">Which piece.</param>
        /// <returns>The words; empty when nothing is watched.</returns>
        public string Describe(int cell)
        {
            if (_map == null || _source == null || cell < 0) return string.Empty;
            ulong first = _map.FirstPositionOf(cell);
            StringBuilder words = new StringBuilder(_source.DescribePosition(first));
            if (_map.Shift > 0) words.Append(" to ").Append(_source.DescribePosition(first + _map.PositionsPerCell - 1));
            bool any = false;
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                uint hits = _map.HitsAt(cell, BusActivityKinds.All[i]);
                if (hits == 0) continue;
                words.Append(any ? ", " : ":  ").Append(hits.ToString("N0", CultureInfo.InvariantCulture)).Append(' ').Append(BusActivityKinds.NameOf(BusActivityKinds.All[i]));
                any = true;
            }
            return any ? words.ToString() : words.Append(":  not used").ToString();
        }

        /// <summary>Stops watching and gives the bus back, when the page is left or the window closes.</summary>
        public void Leave()
        {
            if (_source != null) _engine.Invoke(Detach);
        }

        /// <inheritdoc/>
        public void Read(MachineBase machine, IReadOnlyList<DebugBusEntry> buses, bool isRunning)
        {
            _fresh.Clear();
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id != _busId) continue;
                IBusTraceSource? trace = buses[i].Trace;
                _isTracing = trace != null && trace.IsTracing;
                _kept = trace?.Recorder.Count ?? 0;
                _lost = BusReading.LostWords(trace, trace?.Recorder.Lost ?? 0);
                if (!ReferenceEquals(machine, _machine) || !_isTracing) Detach();
                _machine = machine;
                if (_isTracing && _source == null) Attach(buses[i], machine);
                if (trace != null && trace.Recorder.ClearCount != _clears)
                {
                    _clears = trace.Recorder.ClearCount;
                    _map?.Clear();
                }
                _tools.Read(machine, trace);
                if (_window.IsFrozen) _reading.ReadCounts(buses[i]);
                else _reading.Read(machine, buses[i]);
                _records.Read(_readings, null, _window.IsFrozen, _isTracing
                    ? "Nothing is recorded yet. Every access of the memory comes here as a line."
                    : "Recording is off. Press Record, and every access of the memory comes here as a line.");
            }
            if (_source == null || _map == null) return;
            if (_window.IsFrozen)
            {
                // What came is thrown away so the store does not fill with old accesses; the picture stays.
                _source.Pump(null);
                return;
            }
            _source.Pump(_recent);
            _map.Decay(DecayPerRefresh);
            _recent.Take(_source, _fresh);
        }

        /// <inheritdoc/>
        public void Draw()
        {
            _tools.Draw();
            _records.Draw();
            if (!ReferenceEquals(_drawnMap, _map))
            {
                _drawnMap = _map;
                BuildKinds();
                _heatmap.SetMap(_map, _kindMask);
                _recentRows.Clear();
                _axis.Text = _map == null || _source == null ? string.Empty
                    : _source.PositionLabel + ": " + Number((long)_source.Extent) + " places in " + Number(_map.CellCount) + " squares"
                        + (_map.Shift > 0 ? ", " + Number((long)_map.PositionsPerCell) + " in each" : string.Empty);
            }
            _off.IsVisible = _map == null;
            _heatmap.IsVisible = _map != null;
            _kinds.IsVisible = _map != null;
            _clearPicture.IsVisible = _map != null;
            if (_map == null || _source == null)
            {
                _totals.Text = string.Empty;
                return;
            }
            if (_window.IsFrozen) return;
            _heatmap.Repaint();
            StringBuilder words = new StringBuilder(Number(_map.TotalRecords)).Append(" accesses");
            if (_source.Dropped > 0) words.Append(", ").Append(Number(_source.Dropped)).Append(" not seen");
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                if ((_source.Kinds & kind) != 0) words.Append(", ").Append(BusActivityKinds.NameOf(kind)).Append(' ').Append(Number(_map.TotalOf(kind)));
            }
            _totals.Text = words.ToString();

            // The list stands still while the user reads further down in it.
            if ((_recentList.Scroll?.Offset.Y ?? 0) > TopEdge) return;
            for (int i = 0; i < _fresh.Count; i++) _recentRows.Insert(0, _fresh[i]);
            while (_recentRows.Count > MostRecent) _recentRows.RemoveAt(_recentRows.Count - 1);
        }

        /// <inheritdoc/>
        public string StatusText() => _isTracing ? "Recording every access" : "Recording is off";

        /// <inheritdoc/>
        public string KeptText() => Number(_kept) + " records kept" + _lost;

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private void Attach(DebugBusEntry entry, MachineBase machine)
        {
            _source = BusActivitySources.TryCreate(entry, (ulong)machine.Cpu.AddressMask + 1);
            if (_source == null) return;
            _map = new BusActivityMap(_source.Extent);
            _recent.Clear();
            _source.Attach(_map);
        }

        // The recorder is left as it is: a command or a script may be using it.
        private void Detach()
        {
            _source?.Detach();
            _source = null;
            _map = null;
        }

        // The boxes are also the legend: each has its colour beside its name.
        private void BuildKinds()
        {
            if (_source == null || _kinds.Children.Count > 0) return;
            _kindMask = (int)_source.Kinds;
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                if ((_source.Kinds & kind) == 0) continue;
                StackPanel label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                Border colour = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = BusActivityHeatmapControl.LegendBrush(kind), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                UiParts.Themed(colour, Border.BorderBrushProperty, "SecondaryTextBrush");
                label.Children.Add(colour);
                label.Children.Add(UiParts.Text(BusActivityKinds.NameOf(kind)));
                CheckBox box = new CheckBox { Content = label, IsChecked = true };
                AutomationProperties.SetName(box, "Show " + BusActivityKinds.NameOf(kind));
                box.IsCheckedChanged += (_, _) => ShowKind(kind, box.IsChecked == true);
                _kinds.Children.Add(box);
            }
        }

        private void OnPointerMovedOverMap(object? sender, PointerEventArgs e) => _hover.Text = Describe(_heatmap.CellAt(e.GetPosition(_heatmap)));

        /// <summary>Keeps the newest accesses of one refresh.</summary>
        private sealed class RecentSink : IBusActivityRecentSink
        {
            private readonly BusActivitySample[] _ring;
            private int _count;
            private int _next;

            public RecentSink(int capacity) => _ring = new BusActivitySample[capacity];

            public void Add(BusActivitySample sample)
            {
                _ring[_next] = sample;
                _next = (_next + 1) % _ring.Length;
                if (_count < _ring.Length) _count++;
            }

            public void Take(IBusActivitySource source, List<string> into)
            {
                int start = (_next - _count + _ring.Length) % _ring.Length;
                for (int i = 0; i < _count; i++) into.Add(source.DescribeSample(_ring[(start + i) % _ring.Length]));
                Clear();
            }

            public void Clear()
            {
                _count = 0;
                _next = 0;
            }
        }
    }
}
