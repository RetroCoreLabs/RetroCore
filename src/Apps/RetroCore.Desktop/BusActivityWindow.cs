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
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Live activity on any bus the running machine registers: memory, IEC, SCSI, ATA, Econet.
    /// Pick a bus, watch its positions light up as the machine touches them, filter by what kind of
    /// access, hover for the position and its counts, and read the last events as text.
    /// </summary>
    /// <remarks>
    /// <para>Replaces the memory-only activity heat map of the old <c>Emulated.UI.Avalon</c> front
    /// end. All the knowledge lives in the shared layer: <see cref="BusActivitySources"/> maps the
    /// machine's registered buses to <see cref="IBusActivitySource"/>s, each bus package knows its
    /// own events and names, and <see cref="BusActivityMap"/> does the folding and counting. This
    /// window only owns a timer, a picker and the painting.</para>
    /// <para>Bus events arrive on the emulation thread and are queued by the source; this window
    /// pumps them into the map on its own timer, on the UI thread, so the map and the bitmap are
    /// never touched from two threads.</para>
    /// </remarks>
    public sealed class BusActivityWindow : Window
    {
        /// <summary>
        /// Pump and repaint interval.
        /// </summary>
        private const int RefreshMilliseconds = 100;

        /// <summary>
        /// Heat subtracted per repaint: a touched cell fades over about three seconds.
        /// </summary>
        private const int DecayPerTick = 8;

        /// <summary>
        /// Most recent events kept in the list.
        /// </summary>
        private const int RecentCapacity = 200;

        /// <summary>
        /// Newest merged records the Timeline tab shows.
        /// </summary>
        private const int TimelineCapacity = 500;

        private readonly EmulationEngine _engine;
        private readonly DispatcherTimer _timer;
        private readonly RecentSink _recent = new RecentSink(RecentCapacity);

        private readonly ComboBox _picker;
        private readonly StackPanel _filters;
        private readonly CheckBox _pause;
        private readonly CheckBox _record;
        private readonly Button _transfers;
        private volatile string _state = "open";
        private readonly TextBlock _status;
        private readonly TextBlock _axisText;
        private readonly TextBlock _hoverText;
        private readonly TextBlock _totalsText;
        private readonly BusActivityHeatmapControl _heatmap;
        private readonly ListBox _recentList;
        private readonly ObservableCollection<string> _recentRows = new ObservableCollection<string>();
        private readonly TabControl _tabs;
        private readonly TabItem _timelineTab;
        private readonly ListBox _timelineList;
        private readonly TextBlock _timelineStatus;
        private readonly ObservableCollection<Control> _timelineItems = new ObservableCollection<Control>();
        private readonly List<string> _timelineRows = new List<string>();
        private readonly List<BusTraceTimelineEntry> _timelineEntries = new List<BusTraceTimelineEntry>();
        private readonly List<string> _timelineBusIds = new List<string>();   // bus ids in colour order
        private readonly StackPanel _treeRows;
        private readonly TextBlock _treeError;
        private readonly List<BusTraceTreeRow> _treeData = new List<BusTraceTreeRow>();
        private readonly List<TreeRowControls> _treeControls = new List<TreeRowControls>();
        private readonly List<string> _treeTexts = new List<string>();
        private bool _syncingTree;               // true while the window itself sets a tree box or field
        private long _timelineLastNumber = -1;   // newest record number shown, to skip a rebuild when nothing changed
        private int _timelineLastTotal = -1;

        private MachineBase? _scannedMachine;
        private List<IBusActivitySource> _sources = new List<IBusActivitySource>();
        private IBusActivitySource? _source;
        private IBusTraceSource? _trace;        // the selected bus's recorder switch, when it has one
        private BusActivityMap? _map;
        private int _kindMask;
        private bool _syncingRecord;            // true while the window itself sets the Record box

        /// <summary>
        /// The user asks for the window with the transfers of the selected bus.
        /// </summary>
        public delegate void TransfersAsked();

        /// <summary>
        /// Raised by the Transfers button.
        /// </summary>
        public event TransfersAsked? TransfersWanted;

        /// <summary>
        /// Builds the window against <paramref name="engine"/>, which owns the machine.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine; its current machine's buses are offered.
        /// </param>
        public BusActivityWindow(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));

            Title = "RetroCore — Bus Activity";
            Width = 1100;
            Height = 720;
            MinWidth = 760;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

            _picker = new ComboBox { MinWidth = 160, VerticalAlignment = VerticalAlignment.Center };
            _picker.SelectionChanged += OnPickerChanged;

            _pause = new CheckBox
            {
                Content = "Pause",
                IsChecked = false,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };

            // The bus's own recording switch, for a bus that has one (the ISA bus): the same switch
            // bus.trace and the MCP's bus_trace_on/off use, so the three always agree.
            _record = new CheckBox
            {
                Content = "Record",
                IsChecked = false,
                IsVisible = false,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };
            ToolTip.SetTip(_record, "Switch this bus's trace on or off. The same switch as the bus.trace command and the MCP bus_trace_on tool.");
            _record.IsCheckedChanged += OnRecordChanged;

            Button clear = new Button { Content = "Clear" };
            clear.Click += (s, e) => { _map?.Clear(); _recent.Clear(); _recentRows.Clear(); Repaint(); };

            Button rescan = new Button { Content = "Rescan buses" };
            rescan.Click += (s, e) => RescanBuses();

            _transfers = new Button { Content = "Transfers\u2026", IsVisible = false };
            ToolTip.SetTip(_transfers, "Open the window with the transfers, lines and bytes of this bus");
            _transfers.Click += (s, e) => TransfersWanted?.Invoke();

            _filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

            // On a line of its own under the controls, and both break into more lines in a narrow
            // window: beside the controls the text ran out of the window at its smallest size.
            _status = UiParts.Caption(string.Empty);
            _status.TextWrapping = TextWrapping.Wrap;
            _status.Margin = new Thickness(10, 0, 10, 6);

            WrapPanel toolbar = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 4, Margin = new Thickness(10, 8, 10, 4) };
            toolbar.Children.Add(UiParts.Caption("Bus"));
            toolbar.Children.Add(_picker);
            toolbar.Children.Add(rescan);
            toolbar.Children.Add(_record);
            toolbar.Children.Add(_pause);
            toolbar.Children.Add(clear);
            toolbar.Children.Add(_transfers);
            toolbar.Children.Add(UiParts.Caption("Show"));
            toolbar.Children.Add(_filters);
            StackPanel top = new StackPanel();
            top.Children.Add(toolbar);
            top.Children.Add(_status);

            // Created before the heatmap so its PointerExited handler never sees an unset field.
            _hoverText = UiParts.Mono(string.Empty);

            _heatmap = new BusActivityHeatmapControl();
            _heatmap.PointerMoved += OnHeatmapPointerMoved;
            _heatmap.PointerExited += (s, e) => _hoverText.Text = string.Empty;

            Border heatBorder = new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Background = Themes.ThemeBrushes.PanelBackground,
                Margin = new Thickness(10, 0, 0, 0),
                Child = _heatmap,
            };

            _axisText = UiParts.Caption(string.Empty);
            _totalsText = UiParts.Mono(string.Empty);
            _totalsText.TextWrapping = TextWrapping.Wrap;

            _recentList = new ListBox
            {
                ItemsSource = _recentRows,
                Background = Themes.ThemeBrushes.PanelBackground,
                FontFamily = UiParts.MonoFont,
                FontSize = 11,
            };

            StackPanel sideTop = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sideTop.Children.Add(BuildLegend());
            sideTop.Children.Add(_axisText);
            sideTop.Children.Add(_hoverText);
            sideTop.Children.Add(_totalsText);
            sideTop.Children.Add(new TextBlock { Text = "Recent events", FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent });

            Grid side = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetRow(sideTop, 0);
            Grid.SetRow(_recentList, 1);
            side.Children.Add(sideTop);
            side.Children.Add(_recentList);

            Grid body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,360") };
            GridSplitter splitter = new GridSplitter { Background = Themes.ThemeBrushes.Border, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(heatBorder, 0);
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(side, 2);
            body.Children.Add(heatBorder);
            body.Children.Add(splitter);
            body.Children.Add(side);

            // Timeline: every bus that records, and the CPU trace, merged by record number
            // (BusTraceTimeline, shared with bus.dump all), one line per record coloured by bus.
            _timelineStatus = UiParts.Caption(string.Empty);
            _timelineStatus.Margin = new Thickness(10, 6, 10, 6);
            _timelineList = new ListBox
            {
                ItemsSource = _timelineItems,
                Background = Themes.ThemeBrushes.PanelBackground,
                FontFamily = UiParts.MonoFont,
                FontSize = 11,
                Margin = new Thickness(10, 0, 10, 0),
            };
            Grid timeline = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(_timelineStatus, 0);
            Grid.SetRow(_timelineList, 1);
            timeline.Children.Add(_timelineStatus);
            timeline.Children.Add(_timelineList);

            _tabs = new TabControl { Margin = new Thickness(0) };
            _timelineTab = new TabItem { Header = "Timeline", Content = timeline };
            _tabs.Items.Add(new TabItem { Header = "Selected bus", Content = body });
            _tabs.Items.Add(_timelineTab);
            _tabs.SelectionChanged += (s, e) => { if (ReferenceEquals(_tabs.SelectedItem, _timelineTab)) RefreshTimeline(); };

            // Left: the tree of the machine's buses (BusTraceTree, shared with bus.list), each with
            // its on/off box, filter field and counts; the same switch and filter as bus.trace and
            // bus.filter.
            _treeRows = new StackPanel { Spacing = 4, Margin = new Thickness(10, 6, 6, 6) };
            _treeError = UiParts.Caption(string.Empty);
            _treeError.Foreground = Themes.ThemeBrushes.Error;
            _treeError.TextWrapping = TextWrapping.Wrap;
            StackPanel treePanel = new StackPanel { Spacing = 6 };
            treePanel.Children.Add(new TextBlock { Text = "Buses", FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent, Margin = new Thickness(10, 6, 0, 0) });
            treePanel.Children.Add(_treeRows);
            treePanel.Children.Add(_treeError);
            ScrollViewer treeScroll = new ScrollViewer { Content = treePanel };

            Grid main = new Grid { ColumnDefinitions = new ColumnDefinitions("300,6,*") };
            GridSplitter treeSplitter = new GridSplitter { Background = Themes.ThemeBrushes.Border, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(treeScroll, 0);
            Grid.SetColumn(treeSplitter, 1);
            Grid.SetColumn(_tabs, 2);
            main.Children.Add(treeScroll);
            main.Children.Add(treeSplitter);
            main.Children.Add(_tabs);

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(top, 0);
            Grid.SetRow(main, 1);
            root.Children.Add(top);
            root.Children.Add(main);
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += OnTick;

            Opened += (s, e) => { RescanBuses(); _timer.Start(); };
            Closed += (s, e) => { _timer.Stop(); DetachSource(); };
        }

        /// <summary>
        /// Names of the buses offered in the picker. Exposed for tests.
        /// </summary>
        public IReadOnlyList<string> SourceNames
        {
            get
            {
                List<string> names = new List<string>(_sources.Count);
                for (int i = 0; i < _sources.Count; i++) names.Add(_sources[i].Name);
                return names;
            }
        }

        /// <summary>
        /// The map being painted, or null with no bus selected. Exposed for tests.
        /// </summary>
        public BusActivityMap? CurrentMap
        {
            get { return _map; }
        }

        /// <summary>
        /// Rows in the recent-events list. Exposed for tests.
        /// </summary>
        public int RecentCount
        {
            get { return _recentRows.Count; }
        }

        /// <summary>
        /// Whether the Record box is shown (the selected bus has a recorder). Exposed for tests.
        /// </summary>
        public bool RecordVisible
        {
            get { return _record.IsVisible; }
        }

        /// <summary>
        /// Whether the Record box is ticked. Exposed for tests.
        /// </summary>
        public bool RecordChecked
        {
            get { return _record.IsChecked == true; }
        }

        /// <summary>
        /// Ticks or clears the Record box as a user would. Exposed for tests.
        /// </summary>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetRecord(bool on)
        {
            _record.IsChecked = on;
        }

        /// <summary>
        /// The Timeline tab's lines, oldest first, as text. Exposed for tests.
        /// </summary>
        public IReadOnlyList<string> TimelineRows
        {
            get { return _timelineRows; }
        }

        /// <summary>
        /// The colour of the bar in front of a Timeline line, which tells the buses apart. Exposed for tests.
        /// </summary>
        /// <param name="index">
        /// Zero-based line.
        /// </param>
        /// <returns>
        /// The line's brush.
        /// </returns>
        public IBrush? TimelineRowBrush(int index)
        {
            return ((Border)((StackPanel)_timelineItems[index]).Children[0]).Background;
        }

        /// <summary>
        /// The left-hand tree's rows as text: the name moved in two spaces a step, then on or
        /// off and the counts. Exposed for tests.
        /// </summary>
        public IReadOnlyList<string> BusTreeRows
        {
            get { return _treeTexts; }
        }

        /// <summary>
        /// Whether a tree row's on/off box is ticked. Exposed for tests.
        /// </summary>
        /// <param name="row">
        /// Zero-based row.
        /// </param>
        /// <returns>
        /// True when ticked.
        /// </returns>
        public bool BusTreeChecked(int row)
        {
            return _treeControls[row].Box.IsChecked == true;
        }

        /// <summary>
        /// Ticks or clears a tree row's on/off box as a user would. Exposed for tests.
        /// </summary>
        /// <param name="row">
        /// Zero-based row.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetBusTreeTracing(int row, bool on)
        {
            _treeControls[row].Box.IsChecked = on;
        }

        /// <summary>
        /// The text in a tree row's filter field. Exposed for tests.
        /// </summary>
        /// <param name="row">
        /// Zero-based row.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public string BusTreeFilterField(int row)
        {
            return _treeControls[row].Filter.Text ?? string.Empty;
        }

        /// <summary>
        /// Types a filter into a tree row's field and applies it as Enter would. Exposed for tests.
        /// </summary>
        /// <param name="row">
        /// Zero-based row.
        /// </param>
        /// <param name="text">
        /// The filter terms.
        /// </param>
        /// <returns>
        /// The error shown under the tree; empty when the filter was taken.
        /// </returns>
        public string SetBusTreeFilter(int row, string text)
        {
            _treeControls[row].Filter.Text = text;
            ApplyTreeFilter(_treeControls[row]);
            return _treeError.Text ?? string.Empty;
        }

        /// <summary>
        /// Shows the Timeline tab and rebuilds it now, as the timer would. Exposed for tests.
        /// </summary>
        public void ShowTimelineNow()
        {
            _tabs.SelectedItem = _timelineTab;
            _timelineLastTotal = -1;
            RefreshTimeline();
        }

        /// <summary>
        /// Gets what the window shows, in words, for <c>ui.state</c>.
        /// </summary>
        public string StateText => _state;

        /// <summary>
        /// Runs one timer tick now. Exposed for tests.
        /// </summary>
        public void TickNow()
        {
            OnTick(null, EventArgs.Empty);
        }

        /// <summary>
        /// Selects a bus by its name, as the picker does. A name that is not in the picker changes nothing.
        /// </summary>
        /// <param name="name">
        /// The name shown in the picker, or the id <c>bus.list</c> prints.
        /// </param>
        public void SelectBus(string name)
        {
            for (int i = 0; i < _sources.Count; i++)
            {
                if (string.Equals(_sources[i].Name, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BusDebugRegistry.IdOf(_sources[i].Name), name, StringComparison.OrdinalIgnoreCase))
                {
                    SelectSource(i);
                    break;
                }
            }
            NoteState();
        }

        /// <summary>
        /// Shows the timeline of every bus, or the picture of the selected one, as the tabs do.
        /// </summary>
        /// <param name="timeline">
        /// True for the timeline.
        /// </param>
        public void ShowTimeline(bool timeline)
        {
            _tabs.SelectedIndex = timeline ? 1 : 0;
            NoteState();
        }

        /// <summary>
        /// Picks a bus by its position in the picker. Exposed for tests.
        /// </summary>
        /// <param name="index">
        /// Zero-based position.
        /// </param>
        public void SelectSource(int index)
        {
            if (index < 0 || index >= _sources.Count) return;
            _picker.SelectedIndex = index;
        }

        /// <summary>
        /// Drains the queued events and repaints now, as the timer would. Exposed for tests.
        /// </summary>
        /// <returns>
        /// Samples drained.
        /// </returns>
        public int PumpNow()
        {
            if (_source == null || _map == null) return 0;
            int drained = _source.Pump(_recent);
            if (drained > 0) AppendRecentRows();
            Repaint();
            return drained;
        }

        /// <summary>
        /// The pixel colour painted for <paramref name="cell"/>, for tests that check the map is drawn.
        /// </summary>
        /// <param name="cell">
        /// Cell index.
        /// </param>
        /// <returns>
        /// The ARGB pixel, 0 when nothing is painted.
        /// </returns>
        public uint PixelOfCell(int cell)
        {
            return _heatmap.PixelOfCell(cell);
        }

        // ── Buses ───────────────────────────────────────────────────────────

        /// <summary>
        /// Asks the shared layer which buses the current machine has and fills the picker.
        /// </summary>
        private void RescanBuses()
        {
            DetachSource();
            MachineBase? machine = _engine.CurrentMachine;
            _scannedMachine = machine;
            _sources = machine == null ? new List<IBusActivitySource>() : BusActivitySources.ForMachine(machine);

            List<string> names = new List<string>(_sources.Count);
            for (int i = 0; i < _sources.Count; i++) names.Add(_sources[i].Name);
            _picker.ItemsSource = names;

            if (_sources.Count == 0)
            {
                SetStatus(machine == null ? "No machine running" : "This machine registers no bus this host can watch");
                _axisText.Text = string.Empty;
                _totalsText.Text = string.Empty;
                _filters.Children.Clear();
                _heatmap.SetMap(null, 0);
                return;
            }

            _picker.SelectedIndex = 0;
        }

        /// <summary>
        /// The user picked another bus.
        /// </summary>
        /// <param name="sender">
        /// The picker.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnPickerChanged(object? sender, SelectionChangedEventArgs e)
        {
            int index = _picker.SelectedIndex;
            if (index < 0 || index >= _sources.Count) return;
            AttachSource(_sources[index]);
        }

        /// <summary>
        /// Starts watching a bus: builds its map, hooks it, builds its filters.
        /// </summary>
        /// <param name="source">
        /// The bus.
        /// </param>
        private void NoteState()
        {
            _state = "open, " + (ReferenceEquals(_tabs.SelectedItem, _timelineTab) ? "timeline" : "selected bus") + ", bus: " + (_source?.Name ?? "none");
        }

        private void AttachSource(IBusActivitySource source)
        {
            DetachSource();
            _source = source;
            _map = new BusActivityMap(source.Extent);
            _recent.Clear();
            _recentRows.Clear();

            BuildFilters(source.Kinds);
            _heatmap.SetMap(_map, _kindMask);
            _axisText.Text = source.PositionLabel + " axis: " + source.Extent.ToString("N0", CultureInfo.InvariantCulture)
                + " positions in " + _map.CellCount.ToString("N0", CultureInfo.InvariantCulture) + " cells"
                + (_map.Shift > 0 ? ", " + _map.PositionsPerCell.ToString("N0", CultureInfo.InvariantCulture) + " per cell" : string.Empty);

            source.Attach(_map);
            _trace = source as IBusTraceSource;
            _record.IsVisible = _trace != null;
            _transfers.IsVisible = _trace is IBusTransferSource;
            SyncRecordBox();
            Repaint();
        }

        /// <summary>
        /// Stops watching the current bus and hands its hooks back.
        /// </summary>
        private void DetachSource()
        {
            if (_source != null)
            {
                _source.Detach();
                _source = null;
            }

            // The bus's trace is left as it is: the CLI or the MCP may be using it.
            _trace = null;
            _record.IsVisible = false;
            _transfers.IsVisible = false;
            _map = null;
        }

        /// <summary>
        /// The user ticked or cleared Record: switch the bus's one trace, under the engine's lock
        /// so it never changes in the middle of a CPU slice.
        /// </summary>
        /// <param name="sender">
        /// The check box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnRecordChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_syncingRecord) return;
            IBusTraceSource? trace = _trace;
            if (trace == null) return;
            bool on = _record.IsChecked == true;
            _engine.Invoke(() => trace.SetTracing(on));
            SyncRecordBox();
        }

        /// <summary>
        /// Shows the selected bus's recording state in the Record box and the status text; the
        /// CLI or the MCP may have switched it since the last look.
        /// </summary>
        private void SyncRecordBox()
        {
            if (_source == null) return;
            if (_trace == null)
            {
                SetStatus("Watching " + _source.Name);
                return;
            }

            bool on = _trace.IsTracing;
            if ((_record.IsChecked == true) != on)
            {
                _syncingRecord = true;
                _record.IsChecked = on;
                _syncingRecord = false;
            }

            SetStatus(on
                ? "Watching " + _source.Name + ", recording"
                : "Watching " + _source.Name + ", not recording: tick Record (or run bus.trace on " + BusDebugRegistry.IdOf(_source.Name) + ")");
        }

        /// <summary>
        /// Rebuilds the Timeline tab: the newest merged records of every bus that records and of
        /// the CPU trace, read under the engine's lock, one line each, coloured by bus. Nothing is
        /// rebuilt when no record was added since the last look.
        /// </summary>
        private void RefreshTimeline()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null)
            {
                _timelineStatus.Text = "No machine running";
                ClearTimeline();
                return;
            }

            int total = 0;
            int streams = 0;
            _timelineEntries.Clear();
            _engine.Invoke(() =>
            {
                BusTraceTimeline merged = new BusTraceTimeline(machine.DebugBuses.Buses, machine.Cpu);
                streams = merged.StreamCount;
                total = merged.Count(0);
                int take = total < TimelineCapacity ? total : TimelineCapacity;
                merged.Read(0, false, total - take, take, _timelineEntries);
            });

            long newest = _timelineEntries.Count > 0 ? _timelineEntries[_timelineEntries.Count - 1].Number : 0;
            if (total == _timelineLastTotal && newest == _timelineLastNumber)
            {
                return;
            }
            _timelineLastTotal = total;
            _timelineLastNumber = newest;

            _timelineStatus.Text = streams == 0
                ? "No bus on this machine records yet."
                : total == 0
                    ? "Nothing recorded: tick Record on a bus (or run bus.trace on <bus>, trace.on for the CPU), then watch here."
                    : "Every bus that records, and the CPU trace, merged by record number: "
                        + total.ToString("N0", CultureInfo.InvariantCulture) + " records"
                        + (total > TimelineCapacity ? ", the newest " + TimelineCapacity.ToString(CultureInfo.InvariantCulture) + " shown." : ".");

            ClearTimeline();
            StringBuilder line = new StringBuilder(96);
            for (int i = 0; i < _timelineEntries.Count; i++)
            {
                BusTraceTimelineEntry e = _timelineEntries[i];
                line.Clear();
                line.Append('#').Append(e.Number.ToString(CultureInfo.InvariantCulture))
                    .Append("  t=").Append(e.Time.ToString(CultureInfo.InvariantCulture)).Append("  ");
                if (e.IsMarker)
                {
                    line.Append("mark: ").Append(e.Text).Append(" (on ").Append(e.MarkerBuses).Append(')');
                }
                else
                {
                    line.Append(e.BusId).Append("  ").Append(e.Text);
                }
                string text = line.ToString();
                _timelineRows.Add(text);
                _timelineItems.Add(TimelineRow(text, TimelineBrush(e), e.IsMarker));
            }
            if (_timelineItems.Count > 0)
            {
                _timelineList.ScrollIntoView(_timelineItems[_timelineItems.Count - 1]);
            }
        }

        /// <summary>
        /// Reads the tree of buses under the engine's lock and shows it: the rows are built again
        /// when the buses change, otherwise each row's box, field and counts are brought up to
        /// date (the CLI or the MCP may have switched or filtered a trace since the last look).
        /// </summary>
        private void RefreshTree()
        {
            MachineBase? machine = _engine.CurrentMachine;
            _treeData.Clear();
            if (machine != null)
            {
                _engine.Invoke(() => BusTraceTree.Read(machine.DebugBuses, _treeData));
            }

            bool same = _treeData.Count == _treeControls.Count;
            for (int i = 0; same && i < _treeData.Count; i++)
            {
                same = _treeControls[i].Id == _treeData[i].Id;
            }
            if (!same)
            {
                BuildTreeRows();
            }

            _syncingTree = true;
            _treeTexts.Clear();
            for (int i = 0; i < _treeData.Count; i++)
            {
                BusTraceTreeRow row = _treeData[i];
                TreeRowControls c = _treeControls[i];
                string counts = row.HasTrace
                    ? (row.IsTracing ? "on, " : "off, ") + row.Count.ToString(CultureInfo.InvariantCulture) + " kept, "
                        + row.Lost.ToString(CultureInfo.InvariantCulture) + " lost"
                    : "no recorder yet";
                c.Counts.Text = counts;
                if (row.HasTrace)
                {
                    if ((c.Box.IsChecked == true) != row.IsTracing)
                    {
                        c.Box.IsChecked = row.IsTracing;
                    }
                    // Leave a field alone while the user is typing in it, or while it shows a filter
                    // the bus refused, so the user can mend it.
                    if (!c.Filter.IsFocused && !c.ShowsRefused(row.FilterText) && (c.Filter.Text ?? string.Empty) != row.FilterText)
                    {
                        c.Filter.Text = row.FilterText;
                    }
                }
                _treeTexts.Add(new string(' ', 2 * row.Depth) + row.Entry.Name + ": " + counts);
            }
            _syncingTree = false;
        }

        // Builds one row of controls per bus: the on/off box named for the bus, moved in by its
        // depth, then the filter field and the counts under it.
        private void BuildTreeRows()
        {
            _treeRows.Children.Clear();
            _treeControls.Clear();
            for (int i = 0; i < _treeData.Count; i++)
            {
                BusTraceTreeRow row = _treeData[i];
                CheckBox box = new CheckBox
                {
                    Content = row.Entry.Name,
                    IsEnabled = row.HasTrace,
                    Foreground = Themes.ThemeBrushes.PrimaryText,
                };
                ToolTip.SetTip(box, row.HasTrace
                    ? "Switch the " + row.Entry.Name + " trace on or off (bus.trace on|off " + row.Id + ")."
                    : "The " + row.Entry.Name + " bus has no recorder yet.");
                TextBox filter = new TextBox
                {
                    PlaceholderText = row.HasTrace ? "filter (Enter to set)" : string.Empty,
                    IsEnabled = row.HasTrace,
                    FontFamily = UiParts.MonoFont,
                    FontSize = 11,
                };
                ToolTip.SetTip(filter, row.HasTrace ? "What the trace records: " + row.FilterHelp : string.Empty);
                TextBlock counts = UiParts.Caption(string.Empty);

                StackPanel panel = new StackPanel { Spacing = 2, Margin = new Thickness(16 * row.Depth, 0, 0, 0) };
                panel.Children.Add(box);
                panel.Children.Add(filter);
                panel.Children.Add(counts);
                _treeRows.Children.Add(panel);

                TreeRowControls controls = new TreeRowControls(row.Id, box, filter, counts);
                _treeControls.Add(controls);
                box.IsCheckedChanged += (s, e) => OnTreeBoxChanged(controls);
                filter.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        ApplyTreeFilter(controls);
                        e.Handled = true;
                    }
                };
                filter.LostFocus += (s, e) => ApplyTreeFilter(controls);
            }
        }

        // The user ticked or cleared a tree box: switch that bus's trace under the engine's lock.
        private void OnTreeBoxChanged(TreeRowControls controls)
        {
            if (_syncingTree) return;
            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null) return;
            bool on = controls.Box.IsChecked == true;
            string id = controls.Id;
            _engine.Invoke(() => BusTraceTree.SetTracing(machine.DebugBuses, id, on));
            SyncRecordBox();
        }

        // The user set a tree filter: hand it to the bus under the engine's lock. When the bus refuses
        // it, the field keeps what was typed so it can be mended, and the text under the tree says why
        // and what the trace goes on recording (the old filter stays).
        private void ApplyTreeFilter(TreeRowControls controls)
        {
            if (_syncingTree) return;
            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null) return;
            string text = controls.Filter.Text ?? string.Empty;
            string id = controls.Id;
            bool taken = false;
            string error = string.Empty;
            _engine.Invoke(() => taken = BusTraceTree.TrySetFilter(machine.DebugBuses, id, text, out error));
            controls.SetRefused(taken ? null : text, FilterInForce(id));
            _treeError.Text = taken
                ? string.Empty
                : id + ": " + error + " Not changed: it goes on recording "
                    + (controls.InForce.Length > 0 ? "only " + controls.InForce : "everything") + ".";
            RefreshTree();
        }

        // The filter the tree last read from this bus, which a refused filter leaves in force.
        private string FilterInForce(string id)
        {
            for (int i = 0; i < _treeData.Count; i++)
            {
                if (_treeData[i].Id == id) return _treeData[i].FilterText;
            }
            return string.Empty;
        }

        // Empties the Timeline lines.
        private void ClearTimeline()
        {
            _timelineRows.Clear();
            _timelineItems.Clear();
        }

        // One Timeline line: a bar in the bus's colour and the text in the theme's text colour. The
        // text itself was in the bus's colour before; the accent then had a contrast of 3.77 to 1 in the
        // dark theme and 4.22 in the light one, where text needs 4.5 (WCAG 2.1 AA). The line names its
        // bus, so the bar is never the only sign.
        private static Control TimelineRow(string text, IBrush colour, bool isMarker)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = colour });
            TextBlock words = UiParts.Mono(text);
            words.FontWeight = isMarker ? FontWeight.Bold : FontWeight.Normal;
            row.Children.Add(words);
            return row;
        }

        // The colour of a Timeline line's bar: markers in the warning colour, the CPU in the secondary
        // text colour, and each bus in its own colour from the theme, in the order the buses are
        // first seen.
        private IBrush TimelineBrush(in BusTraceTimelineEntry entry)
        {
            if (entry.IsMarker)
            {
                return Themes.ThemeBrushes.Warning;
            }
            if (entry.IsCpu)
            {
                return Themes.ThemeBrushes.SecondaryText;
            }
            int slot = _timelineBusIds.IndexOf(entry.BusId);
            if (slot < 0)
            {
                slot = _timelineBusIds.Count;
                _timelineBusIds.Add(entry.BusId);
            }
            switch (slot % 6)
            {
                case 0: return Themes.ThemeBrushes.Accent;
                case 1: return Themes.ThemeBrushes.Success;
                case 2: return Themes.ThemeBrushes.Get("SectionHeader1Brush", Color.FromRgb(0x56, 0x9C, 0xD6));
                case 3: return Themes.ThemeBrushes.Get("SectionHeader2Brush", Color.FromRgb(0xC5, 0x86, 0xC0));
                case 4: return Themes.ThemeBrushes.Get("SectionHeader3Brush", Color.FromRgb(0x4E, 0xC9, 0xB0));
                default: return Themes.ThemeBrushes.PrimaryText;
            }
        }

        /// <summary>
        /// One check box per kind the bus can record, all on by default.
        /// </summary>
        /// <param name="kinds">
        /// The bus's kinds.
        /// </param>
        private void BuildFilters(BusActivityKind kinds)
        {
            _filters.Children.Clear();
            _kindMask = (int)kinds;
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                if ((kinds & kind) == 0) continue;

                CheckBox box = new CheckBox
                {
                    Content = KindLabel(kind, Themes.ThemeBrushes.PrimaryText),
                    IsChecked = true,
                    Tag = kind,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                box.IsCheckedChanged += OnFilterChanged;
                _filters.Children.Add(box);
            }
        }

        /// <summary>
        /// A kind filter was ticked or cleared.
        /// </summary>
        /// <param name="sender">
        /// The check box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnFilterChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (!(sender is CheckBox box) || !(box.Tag is BusActivityKind kind)) return;
            if (box.IsChecked == true) _kindMask |= (int)kind;
            else _kindMask &= ~(int)kind;
            _heatmap.SetMap(_map, _kindMask);
            Repaint();
        }

        // ── Timer ───────────────────────────────────────────────────────────

        /// <summary>
        /// Pumps, fades and repaints.
        /// </summary>
        /// <param name="sender">
        /// The timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnTick(object? sender, EventArgs e)
        {
            NoteState();
            if (!ReferenceEquals(_engine.CurrentMachine, _scannedMachine))
            {
                RescanBuses();
                return;
            }

            RefreshTree();

            if (ReferenceEquals(_tabs.SelectedItem, _timelineTab) && _pause.IsChecked != true)
            {
                RefreshTimeline();
            }

            if (_source == null || _map == null) return;

            // The CLI or the MCP may have switched the bus's trace since the last tick.
            SyncRecordBox();

            if (_pause.IsChecked == true)
            {
                // Paused: throw away what the bus queued so the ring does not fill with stale events,
                // but leave the picture alone.
                _source.Pump(null);
                return;
            }

            int drained = _source.Pump(_recent);
            _map.Decay(DecayPerTick);
            if (drained > 0) AppendRecentRows();
            Repaint();
        }

        /// <summary>
        /// Repaints the heat map and the totals.
        /// </summary>
        private void Repaint()
        {
            _heatmap.Repaint();
            if (_map == null || _source == null) return;

            StringBuilder sb = new StringBuilder();
            sb.Append(_map.TotalRecords.ToString("N0", CultureInfo.InvariantCulture)).Append(" events");
            if (_source.Dropped > 0) sb.Append(", ").Append(_source.Dropped.ToString("N0", CultureInfo.InvariantCulture)).Append(" dropped");
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                if ((_source.Kinds & kind) == 0) continue;
                sb.Append("   ").Append(BusActivityKinds.NameOf(kind)).Append(' ').Append(_map.TotalOf(kind).ToString("N0", CultureInfo.InvariantCulture));
            }

            _totalsText.Text = sb.ToString();
        }

        /// <summary>
        /// Moves the newest samples from the sink into the visible list, newest at the bottom.
        /// </summary>
        private void AppendRecentRows()
        {
            if (_source == null) return;
            BusActivitySample[] fresh = _recent.TakeNew();
            for (int i = 0; i < fresh.Length; i++)
            {
                _recentRows.Add(_source.DescribeSample(fresh[i]));
            }

            while (_recentRows.Count > RecentCapacity) _recentRows.RemoveAt(0);
            if (_recentRows.Count > 0) _recentList.ScrollIntoView(_recentRows.Count - 1);
        }

        /// <summary>
        /// Shows the position and counts under the pointer.
        /// </summary>
        /// <param name="sender">
        /// The heat map.
        /// </param>
        /// <param name="e">
        /// Pointer data.
        /// </param>
        private void OnHeatmapPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_map == null || _source == null) return;
            Point p = e.GetPosition(_heatmap);
            int cell = _heatmap.CellAt(p);
            if (cell < 0)
            {
                _hoverText.Text = string.Empty;
                return;
            }

            ulong first = _map.FirstPositionOf(cell);
            StringBuilder sb = new StringBuilder();
            sb.Append(_source.DescribePosition(first));
            if (_map.Shift > 0)
            {
                ulong last = first + _map.PositionsPerCell - 1;
                sb.Append(" .. ").Append(_source.DescribePosition(last));
            }

            bool any = false;
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                uint hits = _map.HitsAt(cell, kind);
                if (hits == 0) continue;
                sb.Append(any ? ", " : ":  ").Append(hits.ToString("N0", CultureInfo.InvariantCulture)).Append(' ').Append(BusActivityKinds.NameOf(kind));
                any = true;
            }

            if (!any) sb.Append(":  untouched");
            _hoverText.Text = sb.ToString();
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>
        /// Puts <paramref name="message"/> in the toolbar status text.
        /// </summary>
        /// <param name="message">
        /// The message.
        /// </param>
        private void SetStatus(string message)
        {
            _status.Text = message;
        }

        /// <summary>
        /// The legend: one swatch per kind, in the heat map's colours.
        /// </summary>
        /// <returns>
        /// The legend panel.
        /// </returns>
        private static WrapPanel BuildLegend()
        {
            WrapPanel legend = new WrapPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                StackPanel item = KindLabel(BusActivityKinds.All[i], Themes.ThemeBrushes.SecondaryText);
                item.Margin = new Thickness(0, 0, 10, 2);
                legend.Children.Add(item);
            }

            return legend;
        }

        /// <summary>
        /// A kind's name beside a small square in the heat map's colour for it. The name is never
        /// written in that colour: the colours are made for the heat map's black ground, and "control"
        /// in cyan on the light theme had a contrast of 1.62 to 1 where text needs 4.5 (WCAG 2.1 AA).
        /// </summary>
        /// <param name="kind">
        /// The kind.
        /// </param>
        /// <param name="text">
        /// The theme's brush for the name.
        /// </param>
        /// <returns>
        /// The square and the name.
        /// </returns>
        private static StackPanel KindLabel(BusActivityKind kind, IBrush text)
        {
            StackPanel label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            label.Children.Add(new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(2),
                Background = BusActivityHeatmapControl.LegendBrush(kind),
                BorderBrush = Themes.ThemeBrushes.SecondaryText,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
            });
            TextBlock name = UiParts.Caption(BusActivityKinds.NameOf(kind));
            name.Foreground = text;
            label.Children.Add(name);
            return label;
        }

        /// <summary>
        /// Collects drained samples so the newest can be listed; bounded.
        /// </summary>
        /// <summary>
        /// The controls of one row of the bus tree, and the id of the bus they act on.
        /// </summary>
        private sealed class TreeRowControls
        {
            public TreeRowControls(string id, CheckBox box, TextBox filter, TextBlock counts)
            {
                Id = id;
                Box = box;
                Filter = filter;
                Counts = counts;
            }

            public string Id { get; }

            public CheckBox Box { get; }

            public TextBox Filter { get; }

            public TextBlock Counts { get; }

            // The typed filter the bus refused, null when it took the last one, and the filter that
            // was in force then.
            public string? Refused { get; private set; }

            public string InForce { get; private set; } = string.Empty;

            public void SetRefused(string? typed, string inForce)
            {
                Refused = typed;
                InForce = inForce;
            }

            // True while the field still shows the refused text and nobody has set another filter.
            public bool ShowsRefused(string filterNow)
            {
                return Refused != null && Filter.Text == Refused && filterNow == InForce;
            }
        }

        private sealed class RecentSink : IBusActivityRecentSink
        {
            private readonly BusActivitySample[] _ring;
            private int _count;
            private int _next;

            /// <summary>
            /// Builds the sink holding at most <paramref name="capacity"/> entries.
            /// </summary>
            /// <param name="capacity">
            /// Samples kept.
            /// </param>
            public RecentSink(int capacity)
            {
                _ring = new BusActivitySample[capacity];
            }

            /// <inheritdoc/>
            public void Add(BusActivitySample sample)
            {
                _ring[_next] = sample;
                _next = (_next + 1) % _ring.Length;
                if (_count < _ring.Length) _count++;
            }

            /// <summary>
            /// Hands over everything collected since the last call, oldest first, and starts again.
            /// </summary>
            /// <returns>
            /// The samples.
            /// </returns>
            public BusActivitySample[] TakeNew()
            {
                BusActivitySample[] result = new BusActivitySample[_count];
                int start = (_next - _count + _ring.Length) % _ring.Length;
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _ring[(start + i) % _ring.Length];
                }

                Clear();
                return result;
            }

            /// <summary>
            /// Forgets everything collected.
            /// </summary>
            public void Clear()
            {
                _count = 0;
                _next = 0;
            }
        }
    }
}
