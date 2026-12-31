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
using Avalonia.Controls.Primitives;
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
        /// Column widths of the register table: toggle, offset, name, hex, dec, binary, access,
        /// description. A string, not a shared <see cref="ColumnDefinitions"/> instance: a
        /// definitions collection belongs to exactly one grid, and handing the same one to a second
        /// grid (or a second window) makes layout fail with a null reference. Each grid parses its
        /// own copy.
        /// </summary>
        private const string RegisterColumnSpec = "26,90,170,90,84,240,110,*";

        private readonly EmulationEngine _engine;

        // The value column's header: Hex, or Octal on a machine whose processor counts in octal.
        private readonly TextBlock _valueHeader;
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

        private readonly Border _displaySection;
        private readonly TextBlock _displayModeText;
        private readonly TextBlock _displaySizeText;
        private readonly TextBlock _displayRefreshText;
        private readonly TextBlock _displayColoursText;
        private readonly TextBlock _displayRenderingText;
        private readonly TextBlock _displayTypeText;
        private readonly TextBlock _displayStatsText;

        private readonly StackPanel _registersPanel;
        private readonly TextBlock _registersEmptyText;

        /// <summary>
        /// Rows of the chip list. Replaced wholesale on every rescan.
        /// </summary>
        private ObservableCollection<ChipRow> _chips = new ObservableCollection<ChipRow>();

        /// <summary>
        /// The machine the chip list was built from, so a machine swap triggers a rescan.
        /// </summary>
        private MachineBase? _scannedMachine;

        private ChipRow? _selected;
        private RegisterRow[] _registerRows = Array.Empty<RegisterRow>();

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
            Background = Themes.ThemeBrushes.WindowBackground;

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
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };
            _showPlumbing.IsCheckedChanged += (s, e) => RescanChips();

            _autoRefresh = new CheckBox
            {
                Content = "Auto refresh",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.PrimaryText,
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

            _status = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                Margin = new Thickness(12, 0, 0, 0),
            };

            StackPanel toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(10, 8, 10, 8),
            };
            toolbar.Children.Add(refresh);
            toolbar.Children.Add(resetTracking);
            toolbar.Children.Add(_showPlumbing);
            toolbar.Children.Add(_autoRefresh);
            toolbar.Children.Add(UiParts.Caption("every"));
            toolbar.Children.Add(_rate);
            toolbar.Children.Add(UiParts.Caption("ms"));
            toolbar.Children.Add(export);
            toolbar.Children.Add(_status);

            // ── Chip list (left) ──
            _chipList = new ListBox
            {
                ItemsSource = _chips,
                Background = Themes.ThemeBrushes.PanelBackground,
                ItemTemplate = BuildChipTemplate(),
            };
            _chipList.SelectionChanged += OnChipSelected;

            Border listBorder = new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 0, 0, 0),
                Child = _chipList,
            };

            // ── Chip header (right, top) ──
            _nameText = new TextBlock { FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent };
            _summaryText = new TextBlock { Foreground = Themes.ThemeBrushes.PrimaryText };
            _descriptionText = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap };
            _windowText = UiParts.Mono(string.Empty);
            _frequencyText = UiParts.Mono(string.Empty);
            _registerCountText = UiParts.Mono(string.Empty);
            _typeText = UiParts.Mono(string.Empty);

            Grid facts = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 2,
            };
            UiParts.AddFact(facts, 0, "Address window", _windowText);
            UiParts.AddFact(facts, 1, "Frequency", _frequencyText);
            UiParts.AddFact(facts, 2, "Registers", _registerCountText);
            UiParts.AddFact(facts, 3, "Class", _typeText);

            StackPanel headerLeft = new StackPanel { Spacing = 4 };
            headerLeft.Children.Add(_nameText);
            headerLeft.Children.Add(_summaryText);
            headerLeft.Children.Add(_descriptionText);

            Grid headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 20 };
            Grid.SetColumn(headerLeft, 0);
            Grid.SetColumn(facts, 1);
            headerGrid.Children.Add(headerLeft);
            headerGrid.Children.Add(facts);

            // ── Display chip section (only for IDisplayChip) ──
            _displayModeText = UiParts.Mono(string.Empty);
            _displaySizeText = UiParts.Mono(string.Empty);
            _displayRefreshText = UiParts.Mono(string.Empty);
            _displayColoursText = UiParts.Mono(string.Empty);
            _displayRenderingText = UiParts.Mono(string.Empty);
            _displayTypeText = UiParts.Mono(string.Empty);
            _displayStatsText = UiParts.Mono(string.Empty);

            Grid displayGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 2,
            };
            UiParts.AddFact(displayGrid, 0, "Video mode", _displayModeText, 0);
            UiParts.AddFact(displayGrid, 0, "Colours", _displayColoursText, 2);
            UiParts.AddFact(displayGrid, 1, "Frame buffer", _displaySizeText, 0);
            UiParts.AddFact(displayGrid, 1, "Refresh", _displayRefreshText, 2);
            UiParts.AddFact(displayGrid, 2, "Rendering", _displayRenderingText, 0);
            UiParts.AddFact(displayGrid, 2, "Type", _displayTypeText, 2);
            UiParts.AddFact(displayGrid, 3, "Live", _displayStatsText, 0);
            Grid.SetColumnSpan(_displayStatsText, 3);

            StackPanel displayPanel = new StackPanel { Spacing = 4 };
            displayPanel.Children.Add(new TextBlock { Text = "Display", FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent });
            displayPanel.Children.Add(displayGrid);

            _displaySection = new Border
            {
                IsVisible = false,
                Background = Themes.ThemeBrushes.PanelBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Child = displayPanel,
            };

            StackPanel headerStack = new StackPanel();
            headerStack.Children.Add(headerGrid);
            headerStack.Children.Add(_displaySection);

            Border header = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 10),
                Child = headerStack,
            };

            // ── Register table (right, bottom) ──
            Grid columnHeader = new Grid { ColumnDefinitions = new ColumnDefinitions(RegisterColumnSpec) };
            AddHeaderCell(columnHeader, 1, "Offset");
            AddHeaderCell(columnHeader, 2, "Register");
            _valueHeader = AddHeaderCell(columnHeader, 3, ChipNumberText.Caption(octal: false));
            AddHeaderCell(columnHeader, 4, "Dec");
            AddHeaderCell(columnHeader, 5, "Binary");
            AddHeaderCell(columnHeader, 6, "Access");
            AddHeaderCell(columnHeader, 7, "Description");
            Border columnHeaderBorder = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6),
                Child = columnHeader,
            };

            _registersPanel = new StackPanel();
            _registersEmptyText = new TextBlock
            {
                Text = "Select a chip to see its registers.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                Margin = new Thickness(12),
            };
            StackPanel registersHost = new StackPanel();
            registersHost.Children.Add(_registersEmptyText);
            registersHost.Children.Add(_registersPanel);

            ScrollViewer registersScroll = new ScrollViewer
            {
                Content = registersHost,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Themes.ThemeBrushes.PanelBackground,
            };

            Grid right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            Grid.SetRow(header, 0);
            Grid.SetRow(columnHeaderBorder, 1);
            Grid.SetRow(registersScroll, 2);
            right.Children.Add(header);
            right.Children.Add(columnHeaderBorder);
            right.Children.Add(registersScroll);

            Border rightBorder = new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                Child = right,
            };

            Grid body = new Grid { ColumnDefinitions = new ColumnDefinitions("340,6,*") };
            GridSplitter splitter = new GridSplitter { Background = Themes.ThemeBrushes.Border, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(listBorder, 0);
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(rightBorder, 2);
            body.Children.Add(listBorder);
            body.Children.Add(splitter);
            body.Children.Add(rightBorder);

            // ── Status bar ──
            _chipCount = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, VerticalAlignment = VerticalAlignment.Center };
            _lastUpdate = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, VerticalAlignment = VerticalAlignment.Center };
            Grid statusBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 16, Margin = new Thickness(10, 6, 10, 8) };
            TextBlock hint = UiParts.Caption("Values are debug-safe peeks. Click ▸ to decode bits, Edit… to write a register.");
            Grid.SetColumn(hint, 0);
            Grid.SetColumn(_chipCount, 1);
            Grid.SetColumn(_lastUpdate, 2);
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
            get { return _registerRows.Length; }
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
            if (row < 0 || row >= _registerRows.Length) return string.Empty;
            return _registerRows[row].Hex.Text ?? string.Empty;
        }

        /// <summary>
        /// Re-reads every register of the selected chip now. Exposed for tests; the timer calls it too.
        /// </summary>
        public void RefreshSelected()
        {
            if (_selected == null) return;
            if (_registerRows.Length == 0 && !(_selected.Chip is IDisplayChip)) return;

            object chip = _selected.Chip;
            RegisterRow[] rows = _registerRows;
            ulong[] values = _readBuffer;
            string?[] reasons = _reasonBuffer;
            DisplayCapabilities caps = default;
            DisplayStatistics stats = default;
            bool isDisplay = chip is IDisplayChip;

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
            }, ReadTimeoutMilliseconds);

            if (!read)
            {
                // The machine held the lock for the whole wait. Nothing is wrong; the next tick
                // tries again. Shown so a window that never updates says why.
                SetStatus("Machine busy — waiting for the next refresh");
                return;
            }

            for (int i = 0; i < rows.Length; i++)
            {
                if (reasons[i] != null) rows[i].ApplyNotKnown(reasons[i]!);
                else rows[i].Apply(values[i]);
            }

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
            if (!ReferenceEquals(_engine.CurrentMachine, _scannedMachine))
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
            _valueHeader.Text = ChipNumberText.Caption(_octal);
            object? keep = _selected?.Chip;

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
                    SetStatus("Machine busy — could not scan the bus; press Refresh");
                    return;
                }

                for (int i = 0; i < found.Count; i++)
                {
                    fresh.Add(new ChipRow(found[i], _octal));
                }

                SetStatus(fresh.Count == 0
                    ? (all ? "No chips on this machine" : "No chips declare metadata; tick 'Show bus plumbing' to see everything on the bus")
                    : "Found " + fresh.Count.ToString(CultureInfo.InvariantCulture) + " chips");
            }

            // One swap, one change notification, instead of a clear plus one add per chip.
            _chips = new ObservableCollection<ChipRow>(fresh);
            _chipList.ItemsSource = _chips;
            _chipCount.Text = fresh.Count.ToString(CultureInfo.InvariantCulture) + (fresh.Count == 1 ? " chip" : " chips");

            int reselect = -1;
            if (keep != null)
            {
                for (int i = 0; i < fresh.Count; i++)
                {
                    if (ReferenceEquals(fresh[i].Chip, keep))
                    {
                        reselect = i;
                        break;
                    }
                }
            }

            if (reselect >= 0)
            {
                _chipList.SelectedIndex = reselect;
            }
            else
            {
                _selected = null;
                ShowChip(null);
            }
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
            _registersPanel.Children.Clear();
            _registerRows = Array.Empty<RegisterRow>();
            _readBuffer = Array.Empty<ulong>();
            _reasonBuffer = Array.Empty<string?>();

            if (row == null)
            {
                _nameText.Text = string.Empty;
                _summaryText.Text = string.Empty;
                _descriptionText.Text = string.Empty;
                _windowText.Text = string.Empty;
                _frequencyText.Text = string.Empty;
                _registerCountText.Text = string.Empty;
                _typeText.Text = string.Empty;
                _displaySection.IsVisible = false;
                _registersEmptyText.Text = "Select a chip to see its registers.";
                _registersEmptyText.IsVisible = true;
                return;
            }

            object chip = row.Chip;
            _nameText.Text = row.Name;
            _summaryText.Text = row.Summary;
            _descriptionText.Text = row.Description;
            _windowText.Text = row.Window + (row.SpaceName != null ? "  in " + row.SpaceName : string.Empty);
            _frequencyText.Text = row.Frequency;
            _typeText.Text = chip.GetType().FullName ?? chip.GetType().Name;

            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            List<RegisterRow> rows = new List<RegisterRow>(registers.Length);
            int offsetDigits = OffsetDigits(chip, registers);
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor r = registers[i];
                // A multi-channel indirect register (SCC channel A and B) gets one row per channel.
                for (int ch = 0; ch < r.ChannelCount; ch++)
                {
                    RegisterRow rr = new RegisterRow(this, chip, r, ch, offsetDigits);
                    rows.Add(rr);
                    _registersPanel.Children.Add(rr.Root);
                }
            }

            _registerRows = rows.ToArray();
            _readBuffer = new ulong[_registerRows.Length];
            _reasonBuffer = new string?[_registerRows.Length];
            _registerCountText.Text = registers.Length.ToString(CultureInfo.InvariantCulture)
                + (registers.Length == 1 ? " register" : " registers");

            if (_registerRows.Length == 0)
            {
                _registersEmptyText.Text = ChipRegisterInspection.CanAccessByOffset(chip)
                    ? "This chip declares no register map. Decorate it with [ChipRegisterMap] to see its registers here, or read it by offset with chip.read in the console."
                    : "This chip declares no register map and has no bus window.";
                _registersEmptyText.IsVisible = true;
            }
            else
            {
                _registersEmptyText.IsVisible = false;
            }

            _displaySection.IsVisible = chip is IDisplayChip;

            RefreshSelected();
            ResetTracking();
        }

        /// <summary>
        /// Makes every register's current value the baseline, so only changes from now on are highlighted.
        /// </summary>
        private void ResetTracking()
        {
            for (int i = 0; i < _registerRows.Length; i++)
            {
                _registerRows[i].ResetBaseline();
            }

            if (_registerRows.Length > 0) SetStatus("Change tracking reset");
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
                + (string.IsNullOrEmpty(stats.VideoMode) ? string.Empty : ", " + stats.VideoMode);
        }

        // ── Editing ─────────────────────────────────────────────────────────

        /// <summary>
        /// Opens the bit editor for <paramref name="row"/> and, on OK, writes the value under the emulation lock.
        /// </summary>
        /// <param name="row">
        /// The register row.
        /// </param>
        private async void EditRegister(RegisterRow row)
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
                for (int i = 0; i < _registerRows.Length; i++)
                {
                    RegisterRow r = _registerRows[i];
                    sb.Append(r.OffsetText).Append(',')
                      .Append(r.Register.Name).Append(',')
                      .Append(r.Channel.ToString(CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.Hex.Text).Append(',')
                      .Append(r.Dec.Text).Append(',')
                      .Append(r.Binary.Text).Append(',')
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
            for (int i = 0; i < _registerRows.Length; i++)
            {
                RegisterRow r = _registerRows[i];
                sb.Append(r.OffsetText.PadRight(8))
                  .Append(r.DisplayName.PadRight(20))
                  .Append((r.Hex.Text ?? string.Empty).PadRight(8))
                  .Append((r.Dec.Text ?? string.Empty).PadRight(7))
                  .Append((r.Binary.Text ?? string.Empty).PadRight(20))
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
                StackPanel panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 4) };
                panel.Children.Add(new TextBlock
                {
                    Text = row?.Name ?? string.Empty,
                    FontWeight = FontWeight.Bold,
                    Foreground = Themes.ThemeBrushes.Accent,
                });
                panel.Children.Add(new TextBlock
                {
                    Text = row?.Summary ?? string.Empty,
                    Foreground = Themes.ThemeBrushes.PrimaryText,
                    FontSize = 11,
                });
                panel.Children.Add(new TextBlock
                {
                    Text = row?.Detail ?? string.Empty,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    FontFamily = UiParts.MonoFont,
                    FontSize = 11,
                });
                return panel;
            });
        }

        /// <summary>
        /// Adds <paramref name="text"/> as a bold heading in column <paramref name="column"/> of the register header <paramref name="grid"/>.
        /// </summary>
        /// <param name="grid">
        /// The header grid.
        /// </param>
        /// <param name="column">
        /// Column index.
        /// </param>
        /// <param name="text">
        /// Heading text.
        /// </param>
        /// <returns>
        /// The cell.
        /// </returns>
        private static TextBlock AddHeaderCell(Grid grid, int column, string text)
        {
            TextBlock cell = new TextBlock
            {
                Text = text,
                FontWeight = FontWeight.Bold,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                FontSize = 11,
            };
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
            return cell;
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
                    if (attr.PartNumber.Length > 0) summary.Append(attr.PartNumber);
                    if (attr.Manufacturer.Length > 0) summary.Append(summary.Length > 0 ? " · " : string.Empty).Append(attr.Manufacturer);
                    if (attr.Year > 1970) summary.Append(summary.Length > 0 ? " · " : string.Empty).Append(attr.Year.ToString(CultureInfo.InvariantCulture));
                }

                if (summary.Length == 0) summary.Append(Chip.GetType().Name);
                Summary = summary.ToString();

                if (ChipRegisterInspection.TryGetAddressWindow(Chip, out uint start, out uint end))
                {
                    int bits = end > 0xFFFF ? 32 : 16;
                    Window = ChipNumberText.Format(start, bits, octal) + ".." + ChipNumberText.Format(end, bits, octal);
                }
                else
                {
                    Window = "no bus window";
                }

                if (found.ScheduledFrequency.HasValue)
                {
                    Frequency = FormatHz(found.ScheduledFrequency.Value) + " (scheduled)";
                }
                else if (attr != null && attr.Frequency > 0)
                {
                    Frequency = FormatHz(attr.Frequency) + " (nominal)";
                }
                else
                {
                    Frequency = "not scheduled";
                }

                Detail = Window + "   " + Frequency;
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
            /// Window and frequency on one line for the list.
            /// </summary>
            public string Detail { get; }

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

        /// <summary>
        /// One register line in the table, with its live value cells and an expandable bit decode.
        /// </summary>
        private sealed class RegisterRow
        {
            private readonly ChipInspectorWindow _owner;
            private readonly StackPanel? _bitsPanel;
            private readonly Button? _toggle;

            private ulong _baseline;
            private bool _hasBaseline;
            private bool _known = true;

            /// <summary>
            /// Builds the row and its controls.
            /// </summary>
            /// <param name="owner">
            /// The window, for the editor.
            /// </param>
            /// <param name="chip">
            /// The chip the register belongs to.
            /// </param>
            /// <param name="register">
            /// The register.
            /// </param>
            /// <param name="channel">
            /// Channel for indirect registers, else 0.
            /// </param>
            /// <param name="offsetDigits">
            /// Hex digits to pad the offset to.
            /// </param>
            public RegisterRow(ChipInspectorWindow owner, object chip, ChipRegisterDescriptor register, int channel, int offsetDigits)
            {
                _owner = owner;
                Register = register;
                Channel = channel;

                OffsetText = register.IsIndirect
                    ? "#" + register.Index.ToString(CultureInfo.InvariantCulture)
                    : ChipNumberText.Format(register.Offset, offsetDigits * 4, owner._octal);
                DisplayName = register.Name + (register.ChannelCount > 1 ? " ch" + channel.ToString(CultureInfo.InvariantCulture) : string.Empty)
                    + (register.Bank != null ? "  [" + register.Bank + "]" : string.Empty);

                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(RegisterColumnSpec) };

                if (register.BitsEnum != null && register.IsReadable)
                {
                    _toggle = new Button
                    {
                        Content = "▸",
                        Padding = new Thickness(4, 0),
                        MinWidth = 0,
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    _toggle.Click += (s, e) => ToggleBits();
                    Grid.SetColumn(_toggle, 0);
                    grid.Children.Add(_toggle);
                }

                TextBlock offset = Cell(OffsetText, mono: true);
                offset.FontWeight = FontWeight.Bold;
                Grid.SetColumn(offset, 1);
                grid.Children.Add(offset);

                TextBlock name = Cell(DisplayName, mono: false);
                name.FontWeight = FontWeight.Bold;
                name.Foreground = Themes.ThemeBrushes.Accent;
                Grid.SetColumn(name, 2);
                grid.Children.Add(name);

                Hex = Cell(string.Empty, mono: true);
                Grid.SetColumn(Hex, 3);
                grid.Children.Add(Hex);

                Dec = Cell(string.Empty, mono: true);
                Grid.SetColumn(Dec, 4);
                grid.Children.Add(Dec);

                Binary = Cell(string.Empty, mono: true);
                Grid.SetColumn(Binary, 5);
                grid.Children.Add(Binary);

                TextBlock access = Cell(register.Access == RegisterAccess.Unspecified ? "—" : register.Access.ToString(), mono: false);
                access.Foreground = Themes.ThemeBrushes.SecondaryText;
                access.FontSize = 11;
                Grid.SetColumn(access, 6);
                grid.Children.Add(access);

                StackPanel tail = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                TextBlock description = Cell(register.Description, mono: false);
                description.TextWrapping = TextWrapping.Wrap;
                description.FontSize = 11;
                tail.Children.Add(description);
                if (register.IsWritable && ChipRegisterInspection.CanAccessByOffset(chip))
                {
                    Button edit = new Button { Content = "Edit…", FontSize = 11, Padding = new Thickness(6, 1) };
                    edit.Click += (s, e) => _owner.EditRegister(this);
                    tail.Children.Add(edit);
                }

                Grid.SetColumn(tail, 7);
                grid.Children.Add(tail);

                StackPanel stack = new StackPanel();
                stack.Children.Add(grid);
                if (_toggle != null)
                {
                    _bitsPanel = new StackPanel { IsVisible = false, Margin = new Thickness(116, 2, 0, 4), Spacing = 1 };
                    stack.Children.Add(_bitsPanel);
                }

                Root = new Border
                {
                    BorderBrush = Themes.ThemeBrushes.Border,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 4),
                    Child = stack,
                };

                if (!register.IsReadable)
                {
                    Hex.Text = "—";
                    Dec.Text = "write-only";
                    Binary.Text = string.Empty;
                }
            }

            /// <summary>
            /// The whole row control.
            /// </summary>
            public Border Root { get; }

            /// <summary>
            /// The register.
            /// </summary>
            public ChipRegisterDescriptor Register { get; }

            /// <summary>
            /// Channel this row shows.
            /// </summary>
            public int Channel { get; }

            /// <summary>
            /// Offset column text.
            /// </summary>
            public string OffsetText { get; }

            /// <summary>
            /// Name column text (with channel and bank when relevant).
            /// </summary>
            public string DisplayName { get; }

            /// <summary>
            /// Hex value cell.
            /// </summary>
            public TextBlock Hex { get; }

            /// <summary>
            /// Decimal value cell.
            /// </summary>
            public TextBlock Dec { get; }

            /// <summary>
            /// Binary value cell.
            /// </summary>
            public TextBlock Binary { get; }

            /// <summary>
            /// False while the chip cannot say what the register holds.
            /// </summary>
            public bool IsKnown
            {
                get { return _known; }
            }

            /// <summary>
            /// Last value read.
            /// </summary>
            public ulong Value { get; private set; }

            /// <summary>
            /// Shows <paramref name="value"/>, freshly read, highlighting it when it differs from the baseline.
            /// </summary>
            /// <param name="value">
            /// The value.
            /// </param>
            public void Apply(ulong value)
            {
                Value = value;
                if (!Register.IsReadable) return;
                if (!_known)
                {
                    _known = true;
                    ToolTip.SetTip(Hex, null);
                }

                int bits = Register.WidthBytes * 8;
                Hex.Text = ChipNumberText.Format(value, bits, _owner._octal);
                Dec.Text = value.ToString(CultureInfo.InvariantCulture);
                Binary.Text = Convert.ToString((long)value, 2).PadLeft(bits, '0');

                bool changed = _hasBaseline && value != _baseline;
                // The changed colour is the theme's warning colour, resolved per use so a theme
                // switch while the window is open recolours the next refresh.
                IBrush valueBrush = changed ? Themes.ThemeBrushes.Warning : Themes.ThemeBrushes.PrimaryText;
                FontWeight weight = changed ? FontWeight.Bold : FontWeight.Normal;
                Hex.Foreground = valueBrush;
                Hex.FontWeight = weight;
                Dec.Foreground = valueBrush;
                Dec.FontWeight = weight;
                Binary.Foreground = valueBrush;
                Binary.FontWeight = weight;

                if (_bitsPanel != null && _bitsPanel.IsVisible)
                {
                    FillBits();
                }
            }

            /// <summary>
            /// Shows that the chip cannot say what the register holds right now, with its reason as the tooltip.
            /// </summary>
            /// <param name="reason">
            /// Why there is no value.
            /// </param>
            public void ApplyNotKnown(string reason)
            {
                _known = false;
                Value = 0;
                Hex.Text = "not known";
                Dec.Text = string.Empty;
                Binary.Text = string.Empty;
                Hex.Foreground = Themes.ThemeBrushes.SecondaryText;
                Hex.FontWeight = FontWeight.Normal;
                ToolTip.SetTip(Hex, reason);
                _bitsPanel?.Children.Clear();
            }

            /// <summary>
            /// Takes the current value as the baseline for change highlighting.
            /// </summary>
            public void ResetBaseline()
            {
                if (!_known) return;
                _baseline = Value;
                _hasBaseline = true;
                Apply(Value);
            }

            /// <summary>
            /// Shows or hides the bit decode under the row.
            /// </summary>
            private void ToggleBits()
            {
                if (_bitsPanel == null || _toggle == null) return;
                _bitsPanel.IsVisible = !_bitsPanel.IsVisible;
                _toggle.Content = _bitsPanel.IsVisible ? "▾" : "▸";
                if (_bitsPanel.IsVisible) FillBits();
            }

            /// <summary>
            /// Rebuilds the bit decode lines from the current value.
            /// </summary>
            private void FillBits()
            {
                if (_bitsPanel == null || Register.BitsEnum == null) return;
                _bitsPanel.Children.Clear();
                if (!_known) return;
                ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(Value, Register.BitsEnum);
                for (int i = 0; i < bits.Length; i++)
                {
                    ChipBitDecode bit = bits[i];
                    string label = bit.BitIndex >= 0
                        ? "bit " + bit.BitIndex.ToString(CultureInfo.InvariantCulture).PadRight(3)
                        : "mask " + ChipNumberText.FormatMask(bit.Mask, _owner._octal);
                    TextBlock line = new TextBlock
                    {
                        FontFamily = UiParts.MonoFont,
                        FontSize = 11,
                        Text = label.PadRight(10) + (bit.IsSet ? "1  " : "0  ") + bit.Name.PadRight(14) + bit.Description,
                        Foreground = bit.IsSet ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText,
                        FontWeight = bit.IsSet ? FontWeight.Bold : FontWeight.Normal,
                    };
                    _bitsPanel.Children.Add(line);
                }
            }

            /// <summary>
            /// A table cell.
            /// </summary>
            /// <param name="text">
            /// Initial text.
            /// </param>
            /// <param name="mono">
            /// Monospace or proportional.
            /// </param>
            /// <returns>
            /// The text block.
            /// </returns>
            private static TextBlock Cell(string text, bool mono)
            {
                TextBlock cell = new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Themes.ThemeBrushes.PrimaryText,
                    FontSize = 12,
                };
                if (mono) cell.FontFamily = UiParts.MonoFont;
                return cell;
            }
        }
    }
}
