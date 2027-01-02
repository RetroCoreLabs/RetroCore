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
using System.IO;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows every chip on the running machine and, for the selected one, its registers with live
    /// values, bit decode and an editor. Driven entirely by the chip metadata attributes
    /// (<c>[Chip]</c>, <c>[ChipRegisterMap]</c>, <c>[ChipIndirectRegisterMap]</c>,
    /// <c>[ChipRegisterBits]</c>), so a chip decorated for the Cli <c>chip.*</c> commands appears
    /// here with no further work.
    /// </summary>
    /// <remarks>
    /// <para>Ported from the chip inspector in the old <c>Emulated.UI.Avalon</c> front end. That
    /// window needed every chip to implement a debug interface and fell back to reflecting over
    /// private fields of the machine to find them. This one walks the bus through the shared
    /// <see cref="ChipDiscovery"/> and reads registers through
    /// <see cref="ChipRegisterInspection"/>, the same code the Cli uses, so the two surfaces show
    /// the same chips and the same values.</para>
    /// <para>Every read is a debug-safe peek and runs under the engine's lock through
    /// <see cref="EmulationEngine.TryInvoke"/>: a status register is never cleared by looking at
    /// it, and a value is never torn by the CPU mid-instruction. A refresh that cannot get the
    /// lock in time is skipped; the next one is a fraction of a second away. Writes from the
    /// editor use the blocking <see cref="EmulationEngine.Invoke"/>, because a dropped write would
    /// be silently lost.</para>
    /// <para>Change tracking is done here, not in the chips: the value each register had when the
    /// chip was selected (or tracking was last reset) is kept, and a register that has moved since
    /// is highlighted.</para>
    /// </remarks>
    public sealed class ChipInspectorWindow : Window
    {
        /// <summary>
        /// Default interval between live refreshes.
        /// </summary>
        private const int DefaultRefreshMilliseconds = 200;

        /// <summary>
        /// How long a refresh waits for the emulation lock before giving up and trying next tick.
        /// Short on purpose: the window observes, it must never stall the machine or itself.
        /// </summary>
        private const int ReadTimeoutMilliseconds = 40;

        /// <summary>
        /// How long the first look at a chip waits, and one look after <see cref="MissesBeforeLongWait"/> that got no answer.
        /// A machine that is slower than the real one hands over between two long pieces of work only, and the short wait
        /// can miss every one of them: the window then never showed a value.
        /// </summary>
        private const int LongReadTimeoutMilliseconds = 400;

        private const int MissesBeforeLongWait = 3;

        private const string HintText = "Looking never changes the machine. Click a register to see its bits.";

        private readonly EmulationEngine _engine;

        // True on a machine whose processor counts in octal: addresses and values are shown so.
        private bool _octal;
        private readonly DispatcherTimer _timer;

        private readonly ListBox _chipList;
        private readonly CheckBox _showPlumbing;
        private readonly CheckBox _autoRefresh;
        private readonly NumericUpDown _rate;
        private readonly TextBlock _status;
        private readonly TextBlock _chipCount;
        private readonly TextBlock _lastUpdate;

        private readonly TextBlock _nameText;
        private readonly TextBlock _summaryText;
        private readonly TextBlock _descriptionText;
        private readonly TextBlock _windowText;
        private readonly TextBlock _frequencyText;
        private readonly TextBlock _registerCountText;
        private readonly TextBlock _typeText;

        private readonly TextBlock _changedText;

        private readonly Border _header;
        private readonly WrapPanel _displaySection;
        private readonly TextBlock _displayModeText;
        private readonly TextBlock _displaySizeText;
        private readonly TextBlock _displayRefreshText;
        private readonly TextBlock _displayColoursText;
        private readonly TextBlock _displayRenderingText;
        private readonly TextBlock _displayTypeText;
        private readonly TextBlock _displayStatsText;

        private readonly ChipRegisterTable _table;

        /// <summary>
        /// Rows of the chip list. Replaced wholesale on every rescan.
        /// </summary>
        private ObservableCollection<ChipRow> _chips = new ObservableCollection<ChipRow>();

        /// <summary>
        /// The machine the chip list was built from, so a machine swap triggers a rescan.
        /// </summary>
        private MachineBase? _scannedMachine;

        private ChipRow? _selected;

        /// <summary>
        /// The registers the table was built from, to tell whether a rescan has to build it again.
        /// </summary>
        private ChipRegisterDescriptor[] _shownRegisters = Array.Empty<ChipRegisterDescriptor>();

        // Set while the list gets new rows: the list then drops its selection for a moment, which is not the user's doing.
        private bool _fillingList;

        // The machine did not answer when its bus was to be scanned; the next tick tries again.
        private bool _scanPending;

        // Looks in a row that got no answer from the machine.
        private int _misses;

        // The registers of the chip on screen have been read at least once.
        private bool _everRead;

        // The status text says that the machine is busy, and goes away with the next good read.
        private bool _busyShown;

        /// <summary>
        /// Scratch buffer the lock-held read fills, sized to the register rows.
        /// </summary>
        private ulong[] _readBuffer = Array.Empty<ulong>();
        private string?[] _reasonBuffer = Array.Empty<string?>();

        /// <summary>
        /// Builds the window against <paramref name="engine"/>, which owns the machine.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine; its current machine is inspected.
        /// </param>
        public ChipInspectorWindow(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));

            Title = "RetroCore — Chip Inspector";
            Width = 1240;
            Height = 720;
            MinWidth = 820;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");

            // ── Toolbar ──
            Button refresh = new Button { Content = "Refresh" };
            refresh.Click += (s, e) => { RescanChips(); RefreshSelected(); SetStatus("Refreshed"); };

            Button resetTracking = new Button { Content = "Reset tracking" };
            resetTracking.Click += (s, e) => ResetTracking();

            _showPlumbing = new CheckBox
            {
                Content = "Show bus plumbing",
                IsChecked = false,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _showPlumbing.IsCheckedChanged += (s, e) => RescanChips();

            _autoRefresh = new CheckBox
            {
                Content = "Auto refresh",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _autoRefresh.IsCheckedChanged += (s, e) => ApplyTimerSettings();

            _rate = new NumericUpDown
            {
                Value = DefaultRefreshMilliseconds,
                Minimum = 50,
                Maximum = 2000,
                Increment = 50,
                Width = 110,
                FormatString = "0",
                VerticalAlignment = VerticalAlignment.Center,
            };
            _rate.ValueChanged += (s, e) => ApplyTimerSettings();

            Button export = new Button { Content = "Export…" };
            export.Click += OnExportClicked;

            // Wraps in a narrow window, so that no button is cut off.
            WrapPanel toolbar = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 8,
                Margin = new Thickness(12, 8),
            };
            toolbar.Children.Add(refresh);
            toolbar.Children.Add(resetTracking);
            toolbar.Children.Add(export);
            toolbar.Children.Add(_autoRefresh);
            toolbar.Children.Add(UiParts.Text("every", "SecondaryTextBrush"));
            toolbar.Children.Add(_rate);
            toolbar.Children.Add(UiParts.Text("ms", "SecondaryTextBrush"));
            toolbar.Children.Add(_showPlumbing);

            // ── Chip list (left) ──
            _chipList = new ListBox
            {
                ItemsSource = _chips,
                ItemTemplate = BuildChipTemplate(),
            };
            UiParts.Themed(_chipList, BackgroundProperty, "PanelBackgroundBrush");
            _chipList.SelectionChanged += OnChipSelected;

            Border listBorder = new Border
            {
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12, 0, 0, 0),
                Child = _chipList,
            };
            UiParts.Themed(listBorder, Border.BorderBrushProperty, "BorderBrush");

            // ── Chip header (right, top) ──
            _nameText = UiParts.Text(string.Empty, "AccentBrush", size: 20, bold: true);
            _summaryText = UiParts.Text(string.Empty);
            _descriptionText = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _descriptionText.TextTrimming = TextTrimming.None;
            _descriptionText.TextWrapping = TextWrapping.Wrap;
            _windowText = UiParts.Text(string.Empty, mono: true);
            _frequencyText = UiParts.Text(string.Empty);
            _registerCountText = UiParts.Text(string.Empty);
            _changedText = UiParts.Text(string.Empty);
            _typeText = UiParts.Text(string.Empty, mono: true);

            // The facts wrap to the next line in a narrow window instead of pushing the name away.
            WrapPanel facts = FactLine();
            AddFact(facts, "Addresses", _windowText);
            AddFact(facts, "Clock", _frequencyText);
            AddFact(facts, "Registers", _registerCountText);
            AddFact(facts, "Changed", _changedText);
            AddFact(facts, "Class", _typeText);

            // ── Display chip section (only for IDisplayChip) ──
            _displayModeText = UiParts.Text(string.Empty);
            _displaySizeText = UiParts.Text(string.Empty);
            _displayRefreshText = UiParts.Text(string.Empty);
            _displayColoursText = UiParts.Text(string.Empty);
            _displayRenderingText = UiParts.Text(string.Empty);
            _displayTypeText = UiParts.Text(string.Empty);
            _displayStatsText = UiParts.Text(string.Empty);

            _displaySection = FactLine();
            _displaySection.IsVisible = false;
            AddFact(_displaySection, "Video mode", _displayModeText);
            AddFact(_displaySection, "Picture", _displaySizeText);
            AddFact(_displaySection, "Colours", _displayColoursText);
            AddFact(_displaySection, "Refresh", _displayRefreshText);
            AddFact(_displaySection, "Drawn by", _displayRenderingText);
            AddFact(_displaySection, "Screen", _displayTypeText);
            // Last on its line: its numbers grow while the machine runs, and nothing may move with them.
            AddFact(_displaySection, "Frames", _displayStatsText);

            StackPanel headerStack = new StackPanel { Spacing = 4 };
            headerStack.Children.Add(_nameText);
            headerStack.Children.Add(_summaryText);
            headerStack.Children.Add(_descriptionText);
            headerStack.Children.Add(facts);
            headerStack.Children.Add(_displaySection);

            _header = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 10),
                Child = headerStack,
            };
            UiParts.Themed(_header, BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(_header, Border.BorderBrushProperty, "BorderBrush");

            // ── Register table (right, bottom) ──
            _table = new ChipRegisterTable();

            Grid right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(_header, 0);
            Grid.SetRow(_table, 1);
            right.Children.Add(_header);
            right.Children.Add(_table);

            Border rightBorder = new Border
            {
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 12, 0),
                Child = right,
            };
            UiParts.Themed(rightBorder, Border.BorderBrushProperty, "BorderBrush");

            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition(22, GridUnitType.Star) { MinWidth = 160 });
            body.ColumnDefinitions.Add(new ColumnDefinition(6, GridUnitType.Pixel));
            body.ColumnDefinitions.Add(new ColumnDefinition(78, GridUnitType.Star) { MinWidth = 320 });
            GridSplitter splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(listBorder, 0);
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(rightBorder, 2);
            body.Children.Add(listBorder);
            body.Children.Add(splitter);
            body.Children.Add(rightBorder);

            // ── Status bar ──
            _status = UiParts.Text(string.Empty);
            _chipCount = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _lastUpdate = UiParts.Text(string.Empty, "SecondaryTextBrush");
            Grid statusBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(12, 6, 12, 8) };
            TextBlock hint = UiParts.Text(HintText, "SecondaryTextBrush");
            ToolTip.SetTip(hint, HintText);
            // A margin and not a column gap: without a status text the hint starts at the edge.
            _status.Margin = new Thickness(0, 0, 16, 0);
            _chipCount.Margin = new Thickness(16, 0, 0, 0);
            _lastUpdate.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(_status, 0);
            Grid.SetColumn(hint, 1);
            Grid.SetColumn(_chipCount, 2);
            Grid.SetColumn(_lastUpdate, 3);
            statusBar.Children.Add(_status);
            statusBar.Children.Add(hint);
            statusBar.Children.Add(_chipCount);
            statusBar.Children.Add(_lastUpdate);

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            Grid.SetRow(toolbar, 0);
            Grid.SetRow(body, 1);
            Grid.SetRow(statusBar, 2);
            root.Children.Add(toolbar);
            root.Children.Add(body);
            root.Children.Add(statusBar);
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DefaultRefreshMilliseconds) };
            _timer.Tick += OnTimerTick;

            Opened += OnOpened;
            Closed += OnClosed;
        }

        /// <summary>
        /// The chips currently listed. Exposed for tests.
        /// </summary>
        public IReadOnlyList<object> ListedChips
        {
            get
            {
                List<object> result = new List<object>(_chips.Count);
                for (int i = 0; i < _chips.Count; i++) result.Add(_chips[i].Chip);
                return result;
            }
        }

        /// <summary>
        /// Number of register rows shown for the selected chip. Exposed for tests.
        /// </summary>
        public int RegisterRowCount
        {
            get { return _table.Rows.Length; }
        }

        /// <summary>
        /// Selects a chip by its position in the list. Exposed for tests and for callers that want a chip pre-selected.
        /// </summary>
        /// <param name="index">
        /// Zero-based position.
        /// </param>
        public void SelectChip(int index)
        {
            if (index < 0 || index >= _chips.Count) return;
            _chipList.SelectedIndex = index;
        }

        /// <summary>
        /// The hex text shown for register row <paramref name="row"/>. Exposed for tests.
        /// </summary>
        /// <param name="row">
        /// Row index.
        /// </param>
        /// <returns>
        /// The hex cell text, or empty when out of range.
        /// </returns>
        public string RegisterHexText(int row)
        {
            if (row < 0 || row >= _table.Rows.Length) return string.Empty;
            return _table.Rows[row].Hex.Text ?? string.Empty;
        }

        /// <summary>
        /// The register table. Exposed for tests.
        /// </summary>
        public ChipRegisterTable Table
        {
            get { return _table; }
        }

        /// <summary>
        /// Opens or closes the bits of a register, as a click on its line does.
        /// </summary>
        /// <param name="row">
        /// Row index, in the order the chip names its registers.
        /// </param>
        /// <param name="show">
        /// True to open them.
        /// </param>
        public void ShowBits(int row, bool show)
        {
            if (row >= 0 && row < _table.Rows.Length) _table.Rows[row].ShowBits(show);
        }

        /// <summary>
        /// Re-reads every register of the selected chip now. Exposed for tests; the timer calls it too.
        /// </summary>
        public void RefreshSelected()
        {
            if (_selected == null) return;
            if (_table.Rows.Length == 0 && !(_selected.Chip is IDisplayChip)) return;

            object chip = _selected.Chip;
            ChipRegisterRow[] rows = _table.Rows;
            ulong[] values = _readBuffer;
            string?[] reasons = _reasonBuffer;
            DisplayCapabilities caps = default;
            DisplayStatistics stats = default;
            bool isDisplay = chip is IDisplayChip;

            bool longWait = _misses >= MissesBeforeLongWait;
            bool read = _engine.TryInvoke(() =>
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    // One register the chip cannot answer for right now must not stop the others.
                    ChipRegisterInspection.TryReadRegister(chip, rows[i].Register, rows[i].Channel, live: false, out values[i], out reasons[i]);
                }

                if (isDisplay)
                {
                    IDisplayChip display = (IDisplayChip)chip;
                    caps = display.Capabilities;
                    stats = display.GetDisplayStatistics();
                }
            }, longWait ? LongReadTimeoutMilliseconds : ReadTimeoutMilliseconds);

            // Until the first answer there is nothing to see at all, so every second look is a patient one.
            _misses = read ? 0 : !longWait ? _misses + 1 : _everRead ? 1 : MissesBeforeLongWait - 1;
            _everRead |= read;
            if (!read)
            {
                // The machine held the lock for the whole wait. Nothing is wrong; the next tick
                // tries again. Shown so a window that never updates says why, but only after the long
                // wait: one missed look in between is normal, and the text would come and go all the time.
                if (!longWait) return;
                SetStatus("Machine busy — waiting for the next refresh");
                _busyShown = true;
                return;
            }

            if (_busyShown) SetStatus(string.Empty);

            for (int i = 0; i < rows.Length; i++)
            {
                if (reasons[i] != null) rows[i].ApplyNotKnown(reasons[i]!);
                else rows[i].Apply(values[i]);
            }

            CountChanged();

            if (isDisplay)
            {
                ApplyDisplayInfo(caps, stats);
            }

            _lastUpdate.Text = "Updated " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        // ── Lifecycle ───────────────────────────────────────────────────────

        /// <summary>
        /// Scans the bus and starts following.
        /// </summary>
        /// <param name="sender">
        /// Event source.
        /// </param>
        /// <param name="e">
        /// Event args.
        /// </param>
        private void OnOpened(object? sender, EventArgs e)
        {
            RescanChips();
            ApplyTimerSettings();
        }

        /// <summary>
        /// Stops the timer so a closed window stops touching the machine.
        /// </summary>
        /// <param name="sender">
        /// Event source.
        /// </param>
        /// <param name="e">
        /// Event args.
        /// </param>
        private void OnClosed(object? sender, EventArgs e)
        {
            _timer.Stop();
        }

        /// <summary>
        /// One auto-refresh tick.
        /// </summary>
        /// <param name="sender">
        /// Event source.
        /// </param>
        /// <param name="e">
        /// Event args.
        /// </param>
        private void OnTimerTick(object? sender, EventArgs e)
        {
            // A machine swap or power-off while the window is open: the old chips are gone.
            if (_scanPending || !ReferenceEquals(_engine.CurrentMachine, _scannedMachine))
            {
                RescanChips();
                return;
            }

            RefreshSelected();
        }

        /// <summary>
        /// Starts or stops the timer and applies the chosen interval.
        /// </summary>
        private void ApplyTimerSettings()
        {
            decimal? value = _rate.Value;
            int ms = value.HasValue ? (int)value.Value : DefaultRefreshMilliseconds;
            if (ms < 50) ms = 50;
            _timer.Interval = TimeSpan.FromMilliseconds(ms);

            if (_autoRefresh.IsChecked == true)
            {
                if (!_timer.IsEnabled) _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }

        // ── Chip list ───────────────────────────────────────────────────────

        /// <summary>
        /// Walks the machine's bus and rebuilds the chip list, keeping the selection by reference when the chip is still there.
        /// </summary>
        private void RescanChips()
        {
            MachineBase? machine = _engine.CurrentMachine;
            _scannedMachine = machine;
            _octal = machine != null
                && MemoryDumpFormatter.FromDeclaredPresentation(machine.Cpu?.Description?.NumericPresentation) == NumberBase.Octal;
            _scanPending = false;

            List<ChipRow> fresh = new List<ChipRow>();
            if (machine == null)
            {
                SetStatus("No machine running");
            }
            else
            {
                bool all = _showPlumbing.IsChecked == true;
                List<DiscoveredChip>? found = null;
                ISystemBus bus = machine.Bus;
                bool ok = _engine.TryInvoke(() =>
                {
                    found = all ? ChipDiscovery.Collect(bus) : ChipDiscovery.CollectVisible(bus);
                }, ReadTimeoutMilliseconds * 5);

                if (!ok || found == null)
                {
                    // A slow machine is often in the middle of a piece of work when the window opens.
                    _scanPending = true;
                    SetStatus(_autoRefresh.IsChecked == true
                        ? "Machine busy — looking for its chips again"
                        : "Machine busy — could not scan the bus; press Refresh");
                    if (_selected == null) ShowChip(null);
                    return;
                }

                // The chips with registers first, each group in the order of the bus: address decoders and memory
                // have nothing to look at and must not hide the rest.
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < found.Count; i++)
                    {
                        if (ChipRegisterInspection.HasRegisterMap(found[i].Chip) == (pass == 0)) fresh.Add(new ChipRow(found[i], _octal));
                    }
                }

                SetStatus(fresh.Count == 0
                    ? (all ? "No chips on this machine" : "No chips declare metadata; tick 'Show bus plumbing' to see everything on the bus")
                    : "Found " + fresh.Count.ToString(CultureInfo.InvariantCulture) + " chips");
            }

            _chipCount.Text = fresh.Count.ToString(CultureInfo.InvariantCulture) + (fresh.Count == 1 ? " chip" : " chips");

            int reselect = _selected == null ? -1 : IndexOf(fresh, _selected.Chip);
            if (!IsSameList(fresh))
            {
                // One swap, one change notification, instead of a clear plus one add per chip.
                _fillingList = true;
                try
                {
                    _chips = new ObservableCollection<ChipRow>(fresh);
                    _chipList.ItemsSource = _chips;
                    _chipList.SelectedIndex = reselect;
                }
                finally
                {
                    _fillingList = false;
                }
            }

            if (reselect >= 0)
            {
                // The chip that was on screen: its rows, open bits and scroll position stay.
                _selected = _chips[reselect];
                if (!HasSameRegisters(_selected.Chip)) ShowChip(_selected);
                return;
            }

            _selected = null;
            ShowChip(null);
            // Start on a chip with something to see.
            if (_chips.Count > 0 && _chips[0].HasRegisters) _chipList.SelectedIndex = 0;
        }

        private static int IndexOf(List<ChipRow> rows, object chip)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (ReferenceEquals(rows[i].Chip, chip)) return i;
            }
            return -1;
        }

        private bool IsSameList(List<ChipRow> fresh)
        {
            if (fresh.Count != _chips.Count) return false;
            for (int i = 0; i < fresh.Count; i++)
            {
                if (!ReferenceEquals(fresh[i].Chip, _chips[i].Chip) || fresh[i].Detail != _chips[i].Detail) return false;
            }
            return true;
        }

        // A card can show more or fewer banks after a change of its set-up; then the table must be built again.
        private bool HasSameRegisters(object chip)
        {
            ChipRegisterDescriptor[] now = ChipRegisterInspection.DescribeRegisters(chip);
            if (now.Length != _shownRegisters.Length) return false;
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i].Name != _shownRegisters[i].Name || now[i].Bank != _shownRegisters[i].Bank || now[i].Offset != _shownRegisters[i].Offset) return false;
            }
            return true;
        }

        /// <summary>
        /// The user picked a chip.
        /// </summary>
        /// <param name="sender">
        /// The list.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnChipSelected(object? sender, SelectionChangedEventArgs e)
        {
            if (_fillingList) return;
            ChipRow? row = _chipList.SelectedItem as ChipRow;
            _selected = row;
            ShowChip(row);
            if (row != null)
            {
                SetStatus("Selected " + row.Name);
            }
        }

        /// <summary>
        /// Fills the header and rebuilds the register table for a chip (or clears both for null).
        /// </summary>
        /// <param name="row">
        /// The chip, or null.
        /// </param>
        private void ShowChip(ChipRow? row)
        {
            _shownRegisters = Array.Empty<ChipRegisterDescriptor>();
            _readBuffer = Array.Empty<ulong>();
            _reasonBuffer = Array.Empty<string?>();
            _header.IsVisible = row != null;

            if (row == null)
            {
                _nameText.Text = string.Empty;
                _summaryText.Text = string.Empty;
                _descriptionText.Text = string.Empty;
                _windowText.Text = string.Empty;
                _frequencyText.Text = string.Empty;
                _registerCountText.Text = string.Empty;
                _typeText.Text = string.Empty;
                _changedText.Text = string.Empty;
                _displaySection.IsVisible = false;
                if (_chips.Count > 0) _table.ShowEmpty("No chip chosen", "Choose a chip in the list to see its registers.");
                else if (_scanPending) _table.ShowEmpty("The machine is busy", "Its chips are shown as soon as it answers.");
                else _table.ShowEmpty("No chips to show", "Start a machine to see the chips in it.");
                return;
            }

            object chip = row.Chip;
            _nameText.Text = row.Name;
            _summaryText.Text = row.Summary;
            _summaryText.IsVisible = row.Summary.Length > 0;
            _descriptionText.Text = row.Description;
            _descriptionText.IsVisible = row.Description.Length > 0;
            _windowText.Text = row.Window + (row.SpaceName != null ? "  in " + row.SpaceName : string.Empty);
            _frequencyText.Text = row.Frequency;
            _typeText.Text = chip.GetType().FullName ?? chip.GetType().Name;

            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            _shownRegisters = registers;
            if (registers.Length == 0)
            {
                _table.ShowEmpty("No registers to show", ChipRegisterInspection.CanAccessByOffset(chip)
                    ? "No registers are described for this part of the machine. The bytes at its addresses can be read with the command chip.read in the console."
                    : "No registers are described for this part of the machine, and it has no addresses on the bus.");
            }
            else
            {
                _table.ShowRegisters(chip, registers, OffsetDigits(chip, registers), _octal, EditRegister);
            }

            _readBuffer = new ulong[_table.Rows.Length];
            _reasonBuffer = new string?[_table.Rows.Length];
            _registerCountText.Text = registers.Length == 0 ? "none" : registers.Length.ToString(CultureInfo.InvariantCulture);

            _displaySection.IsVisible = chip is IDisplayChip;

            // The user waits for this one.
            _misses = MissesBeforeLongWait;
            _everRead = false;
            _lastUpdate.Text = string.Empty;
            RefreshSelected();
            ResetTracking();
        }

        /// <summary>
        /// Makes every register's current value the baseline, so only changes from now on are highlighted.
        /// </summary>
        private void ResetTracking()
        {
            for (int i = 0; i < _table.Rows.Length; i++)
            {
                _table.Rows[i].ResetBaseline();
            }

            CountChanged();
            if (_table.Rows.Length > 0) SetStatus("Change tracking reset");
        }

        // How many registers hold something else than when the tracking began.
        private void CountChanged()
        {
            int changed = 0;
            for (int i = 0; i < _table.Rows.Length; i++)
            {
                if (_table.Rows[i].IsChanged) changed++;
            }
            _changedText.Text = _table.Rows.Length == 0 ? "—" : changed.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Fills the display section from a display chip's capabilities and counters.
        /// </summary>
        /// <param name="caps">
        /// Capabilities as read under the lock.
        /// </param>
        /// <param name="stats">
        /// Statistics as read under the lock.
        /// </param>
        private void ApplyDisplayInfo(DisplayCapabilities caps, DisplayStatistics stats)
        {
            _displayModeText.Text = string.IsNullOrEmpty(caps.VideoMode) ? "—" : caps.VideoMode;
            _displaySizeText.Text = caps.Width.ToString(CultureInfo.InvariantCulture) + " × " + caps.Height.ToString(CultureInfo.InvariantCulture) + " px";
            _displayRefreshText.Text = caps.RefreshRate.ToString("0.##", CultureInfo.InvariantCulture) + " Hz";
            _displayColoursText.Text = caps.ColorDepth.ToString(CultureInfo.InvariantCulture);
            _displayRenderingText.Text = caps.RenderingMode.ToString();
            _displayTypeText.Text = caps.Type.ToString() + (caps.IsActive ? ", active" : ", inactive");
            _displayStatsText.Text = stats.CurrentFPS.ToString("0.0", CultureInfo.InvariantCulture) + " fps, "
                + stats.FrameCount.ToString(CultureInfo.InvariantCulture) + " frames, "
                + stats.DroppedFrames.ToString(CultureInfo.InvariantCulture) + " dropped"
                + (string.IsNullOrEmpty(stats.VideoMode) || stats.VideoMode == caps.VideoMode || stats.VideoMode == "Unknown" ? string.Empty : ", " + stats.VideoMode);
        }

        // ── Editing ─────────────────────────────────────────────────────────

        /// <summary>
        /// Opens the bit editor for <paramref name="row"/> and, on OK, writes the value under the emulation lock.
        /// </summary>
        /// <param name="row">
        /// The register row.
        /// </param>
        private async void EditRegister(ChipRegisterRow row)
        {
            if (_selected == null) return;
            if (!row.Register.IsWritable) return;

            object chip = _selected.Chip;
            ChipRegisterEditWindow dialog = new ChipRegisterEditWindow(_selected.Name, row.Register, row.Value, _octal);
            bool ok = await dialog.ShowDialog<bool>(this);
            if (!ok) return;

            ulong value = dialog.Value;
            ChipRegisterDescriptor register = row.Register;
            // Blocking Invoke, not TryInvoke: a write that is quietly dropped would be worse than a short wait.
            _engine.Invoke(() => ChipRegisterInspection.WriteRegister(chip, register, value));
            SetStatus("Wrote " + ChipNumberText.Format(value, register.WidthBytes * 8, _octal)
                + " to " + register.Name);
            RefreshSelected();
        }

        // ── Export ──────────────────────────────────────────────────────────

        /// <summary>
        /// Saves the selected chip's registers as text or CSV.
        /// </summary>
        /// <param name="sender">
        /// The button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private async void OnExportClicked(object? sender, RoutedEventArgs e)
        {
            if (_selected == null)
            {
                SetStatus("Select a chip to export");
                return;
            }

            FilePickerSaveOptions options = new FilePickerSaveOptions
            {
                Title = "Export register snapshot",
                SuggestedFileName = SafeFileName(_selected.Name) + "-registers",
                DefaultExtension = "txt",
                FileTypeChoices = new List<FilePickerFileType>
                {
                    new FilePickerFileType("Text") { Patterns = new[] { "*.txt" } },
                    new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } },
                },
            };

            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(options);
            if (file == null) return;

            bool csv = file.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
            string text = BuildExport(csv);
            using (Stream stream = await file.OpenWriteAsync())
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(text);
            }

            SetStatus("Exported to " + file.Name);
        }

        /// <summary>
        /// Renders the selected chip and its current register values as text or CSV.
        /// </summary>
        /// <param name="csv">
        /// True for CSV, false for a readable text report.
        /// </param>
        /// <returns>
        /// The file contents.
        /// </returns>
        private string BuildExport(bool csv)
        {
            StringBuilder sb = new StringBuilder();
            if (_selected == null) return string.Empty;

            if (csv)
            {
                sb.AppendLine("Offset,Name,Channel,Hex,Dec,Binary,Access,Description");
                for (int i = 0; i < _table.Rows.Length; i++)
                {
                    ChipRegisterRow r = _table.Rows[i];
                    sb.Append(r.OffsetText).Append(',')
                      .Append(r.Register.Name).Append(',')
                      .Append(r.Channel.ToString(CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.Hex.Text).Append(',')
                      .Append(r.Dec.Text).Append(',')
                      .Append(r.BinaryText).Append(',')
                      .Append(r.Register.Access).Append(',')
                      .Append('"').Append(r.Register.Description.Replace("\"", "\"\"")).Append('"')
                      .AppendLine();
                }

                return sb.ToString();
            }

            sb.AppendLine("Chip Inspector export — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine(new string('=', 70));
            sb.AppendLine("Chip:           " + _selected.Name);
            sb.AppendLine("Summary:        " + _selected.Summary);
            sb.AppendLine("Description:    " + _selected.Description);
            sb.AppendLine("Address window: " + _selected.Window);
            sb.AppendLine("Frequency:      " + _selected.Frequency);
            sb.AppendLine("Class:          " + _selected.Chip.GetType().FullName);
            sb.AppendLine();
            sb.AppendLine("REGISTERS");
            sb.AppendLine(new string('-', 70));
            for (int i = 0; i < _table.Rows.Length; i++)
            {
                ChipRegisterRow r = _table.Rows[i];
                sb.Append(r.OffsetText.PadRight(8))
                  .Append(r.DisplayName.PadRight(20))
                  .Append((r.Hex.Text ?? string.Empty).PadRight(8))
                  .Append((r.Dec.Text ?? string.Empty).PadRight(7))
                  .Append((r.BinaryText).PadRight(20))
                  .Append(r.Register.Access.ToString().PadRight(20))
                  .AppendLine(r.Register.Description);

                if (r.Register.BitsEnum != null && r.Register.IsReadable && r.IsKnown)
                {
                    ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(r.Value, r.Register.BitsEnum);
                    for (int b = 0; b < bits.Length; b++)
                    {
                        sb.Append("        bit ")
                          .Append((bits[b].BitIndex >= 0 ? bits[b].BitIndex.ToString(CultureInfo.InvariantCulture) : ChipNumberText.FormatMask(bits[b].Mask, _octal)).PadRight(6))
                          .Append(bits[b].Name.PadRight(16))
                          .Append("= ").Append(bits[b].FieldValue.ToString(CultureInfo.InvariantCulture)).Append("  ")
                          .AppendLine(bits[b].Description);
                    }
                }
            }

            return sb.ToString();
        }

        // ── Small helpers ───────────────────────────────────────────────────

        /// <summary>
        /// Puts <paramref name="message"/> in the status text at the bottom.
        /// </summary>
        /// <param name="message">
        /// The message.
        /// </param>
        private void SetStatus(string message)
        {
            _status.Text = message;
            _status.IsVisible = message.Length > 0;
            _busyShown = false;
        }

        /// <summary>
        /// How many hex digits an offset needs for <paramref name="chip"/>: enough for its highest register offset, at least two.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="registers">
        /// Its registers.
        /// </param>
        /// <returns>
        /// Digit count.
        /// </returns>
        private static int OffsetDigits(object chip, ChipRegisterDescriptor[] registers)
        {
            ulong max = 0;
            for (int i = 0; i < registers.Length; i++)
            {
                if (!registers[i].IsIndirect && registers[i].Offset > max) max = registers[i].Offset;
            }

            if (ChipRegisterInspection.TryGetAddressWindow(chip, out uint start, out uint end) && end >= start)
            {
                ulong span = (ulong)end - start;
                if (span > max) max = span;
            }

            int digits = 2;
            while (digits < 8 && max >= (1UL << (digits * 4))) digits += 2;
            return digits;
        }

        /// <summary>
        /// Makes <paramref name="name"/> safe to use in a file name.
        /// </summary>
        /// <param name="name">
        /// Chip name.
        /// </param>
        /// <returns>
        /// The cleaned name.
        /// </returns>
        private static string SafeFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = c == ' ';
                for (int j = 0; j < invalid.Length && !bad; j++) bad = invalid[j] == c;
                sb.Append(bad ? '-' : c);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Row template for the chip list: name, part summary, window and frequency.
        /// </summary>
        /// <returns>
        /// The template.
        /// </returns>
        private static FuncDataTemplate<ChipRow> BuildChipTemplate()
        {
            return new FuncDataTemplate<ChipRow>((row, _) =>
            {
                StackPanel panel = new StackPanel { Spacing = 2 };
                panel.Children.Add(UiParts.Text(row?.Name ?? string.Empty, row != null && row.HasRegisters ? "PrimaryTextBrush" : "SecondaryTextBrush", bold: true));
                if (row != null && row.Summary.Length > 0) panel.Children.Add(UiParts.Text(row.Summary, "SecondaryTextBrush", size: 11));
                panel.Children.Add(UiParts.Text(row?.Detail ?? string.Empty, "SecondaryTextBrush", size: 11, mono: true));
                return panel;
            });
        }

        private static WrapPanel FactLine()
        {
            return new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 28, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        }

        /// <summary>
        /// Adds a value with a small caption over it.
        /// </summary>
        /// <param name="line">
        /// The line of facts.
        /// </param>
        /// <param name="caption">
        /// What the value is.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        private static void AddFact(WrapPanel line, string caption, TextBlock value)
        {
            StackPanel fact = new StackPanel { Spacing = 1 };
            fact.Children.Add(UiParts.Text(caption, "SecondaryTextBrush", size: 11));
            // The letters of the two fonts do not stand on the same line by themselves.
            if (ReferenceEquals(value.FontFamily, UiParts.MonoFont)) value.Margin = new Thickness(0, 2, 0, 0);
            fact.Children.Add(value);
            line.Children.Add(fact);
        }

        // ── Nested types ────────────────────────────────────────────────────

        /// <summary>
        /// One chip in the left-hand list.
        /// </summary>
        private sealed class ChipRow
        {
            /// <summary>
            /// Builds a row from a discovered chip.
            /// </summary>
            /// <param name="found">
            /// The chip and where the bus put it.
            /// </param>
            /// <param name="octal">
            /// True to show the addresses in octal.
            /// </param>
            public ChipRow(DiscoveredChip found, bool octal)
            {
                Chip = found.Chip;
                SpaceName = found.SpaceName;
                ChipAttribute? attr = ChipRegisterInspection.Metadata(Chip);
                Name = ChipRegisterInspection.DisplayName(Chip);
                Description = attr?.Description ?? string.Empty;

                StringBuilder summary = new StringBuilder();
                if (attr != null)
                {
                    if (attr.PartNumber.Length > 0 && attr.PartNumber != "N/A") summary.Append(attr.PartNumber);
                    if (attr.Manufacturer.Length > 0) summary.Append(summary.Length > 0 ? " · " : string.Empty).Append(attr.Manufacturer);
                    if (attr.YearIsStated) summary.Append(summary.Length > 0 ? " · " : string.Empty).Append(attr.Year.ToString(CultureInfo.InvariantCulture));
                }

                // A class without data about the part is named after the class; saying it twice helps nobody.
                if (summary.Length == 0 && Name != Chip.GetType().Name) summary.Append(Chip.GetType().Name);
                Summary = summary.ToString();

                if (ChipRegisterInspection.TryGetAddressWindow(Chip, out uint start, out uint end))
                {
                    int bits = end > 0xFFFF ? 32 : 16;
                    Window = start == 0 && end == uint.MaxValue
                        ? "all addresses"
                        : ChipNumberText.Format(start, bits, octal) + ".." + ChipNumberText.Format(end, bits, octal);
                }
                else
                {
                    Window = "no addresses";
                }

                if (found.ScheduledFrequency > 0)
                {
                    Frequency = FormatHz(found.ScheduledFrequency.Value) + " (scheduled)";
                }
                else if (attr != null && attr.Frequency > 0)
                {
                    Frequency = FormatHz(attr.Frequency) + " (nominal)";
                }
                else
                {
                    Frequency = "not stated";
                }

                Detail = Window;
                HasRegisters = ChipRegisterInspection.HasRegisterMap(Chip);
            }

            /// <summary>
            /// The chip instance.
            /// </summary>
            public object Chip { get; }

            /// <summary>
            /// Display name.
            /// </summary>
            public string Name { get; }

            /// <summary>
            /// Part, manufacturer and year on one line.
            /// </summary>
            public string Summary { get; }

            /// <summary>
            /// The chip attribute's description.
            /// </summary>
            public string Description { get; }

            /// <summary>
            /// Bus window as hex range.
            /// </summary>
            public string Window { get; }

            /// <summary>
            /// Frequency text.
            /// </summary>
            public string Frequency { get; }

            /// <summary>
            /// The addresses, which tell two chips of the same kind apart in the list.
            /// </summary>
            public string Detail { get; }

            /// <summary>
            /// True when the registers of the chip are described.
            /// </summary>
            public bool HasRegisters { get; }

            /// <summary>
            /// Memory space name, or null.
            /// </summary>
            public string? SpaceName { get; }

            /// <summary>
            /// Hertz as a short human string.
            /// </summary>
            /// <param name="hz">
            /// Frequency.
            /// </param>
            /// <returns>
            /// e.g. "1.77 MHz".
            /// </returns>
            private static string FormatHz(double hz)
            {
                if (hz >= 1_000_000) return (hz / 1_000_000).ToString("0.###", CultureInfo.InvariantCulture) + " MHz";
                if (hz >= 1_000) return (hz / 1_000).ToString("0.###", CultureInfo.InvariantCulture) + " kHz";
                return hz.ToString("0.##", CultureInfo.InvariantCulture) + " Hz";
            }
        }
    }
}
