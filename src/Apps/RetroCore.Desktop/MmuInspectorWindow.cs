//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Common;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Cpu;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows the running machine's memory-management unit: its status lines, its current
    /// logical-to-physical mappings with changes highlighted, and a box that translates one address
    /// without side effects. Works for any <see cref="IMmuInspectable"/>, whether the CPU itself
    /// (RISC-V) or a chip on the bus (CoCo 3 GIME); a machine with several offers a picker.
    /// </summary>
    /// <remarks>
    /// <para>Replaces the ND-specific MMU viewer and page-table windows of the old
    /// <c>Emulated.UI.Avalon</c> front end with one generic window. The ND-100 and ND-500 CPUs
    /// will appear here the day they implement the interface; nothing in this window knows a CPU
    /// by name.</para>
    /// <para>Discovery, snapshots and change detection are the shared
    /// <see cref="MmuInspection"/> / <see cref="MmuSnapshot"/>; this window owns a timer and the
    /// drawing. Every read runs under the engine lock through
    /// <see cref="EmulationEngine.TryInvoke"/>.</para>
    /// </remarks>
    public sealed class MmuInspectorWindow : Window
    {
        /// <summary>
        /// Refresh interval. Mappings change on task switches, so a quarter second is plenty.
        /// </summary>
        private const int RefreshMilliseconds = 250;

        /// <summary>
        /// How long a refresh waits for the emulation lock before trying next tick.
        /// </summary>
        private const int ReadTimeoutMilliseconds = 40;

        /// <summary>
        /// Columns of the mappings table: logical range, physical, kind, detail.
        /// </summary>
        private const string MappingColumnSpec = "230,130,80,*";

        private readonly EmulationEngine _engine;
        private readonly DispatcherTimer _timer;

        private readonly ComboBox _picker;
        private readonly CheckBox _autoRefresh;
        private readonly TextBlock _status;
        private readonly TextBlock _nameText;
        private readonly TextBlock _enabledText;
        private readonly StackPanel _statusPanel;
        private readonly StackPanel _mappingsPanel;
        private readonly TextBox _translateBox;
        private readonly TextBlock _translateResult;

        private MachineBase? _scannedMachine;
        private List<IMmuInspectable> _mmus = new List<IMmuInspectable>();
        private IMmuInspectable? _mmu;
        private MmuSnapshot? _previous;
        private MmuSnapshot? _current;

        /// <summary>
        /// Builds the window against <paramref name="engine"/>, which owns the machine.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine; its current machine's MMUs are offered.
        /// </param>
        public MmuInspectorWindow(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));

            Title = "RetroCore — MMU Inspector";
            Width = 960;
            Height = 640;
            MinWidth = 640;
            MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

            _picker = new ComboBox { MinWidth = 200, VerticalAlignment = VerticalAlignment.Center };
            _picker.SelectionChanged += OnPickerChanged;

            Button refresh = new Button { Content = "Refresh" };
            refresh.Click += (s, e) => Refresh();

            _autoRefresh = new CheckBox
            {
                Content = "Auto refresh",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };
            _autoRefresh.IsCheckedChanged += (s, e) => ApplyTimer();

            _status = UiParts.Caption(string.Empty);
            _status.Margin = new Thickness(12, 0, 0, 0);

            StackPanel toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10, 8, 10, 6) };
            toolbar.Children.Add(UiParts.Caption("MMU"));
            toolbar.Children.Add(_picker);
            toolbar.Children.Add(refresh);
            toolbar.Children.Add(_autoRefresh);
            toolbar.Children.Add(_status);

            _nameText = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent };
            _enabledText = new TextBlock { FontFamily = UiParts.MonoFont, Foreground = Themes.ThemeBrushes.PrimaryText, VerticalAlignment = VerticalAlignment.Center };
            StackPanel headerLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            headerLine.Children.Add(_nameText);
            headerLine.Children.Add(_enabledText);

            _statusPanel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };

            // Translate box.
            _translateBox = new TextBox { Width = 160, FontFamily = UiParts.MonoFont, PlaceholderText = "0x0400" };
            _translateBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) Translate(); };
            Button translate = new Button { Content = "Translate" };
            translate.Click += (s, e) => Translate();
            _translateResult = new TextBlock { FontFamily = UiParts.MonoFont, Foreground = Themes.ThemeBrushes.PrimaryText, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            StackPanel translateLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            translateLine.Children.Add(UiParts.Caption("Translate logical"));
            translateLine.Children.Add(_translateBox);
            translateLine.Children.Add(translate);
            translateLine.Children.Add(_translateResult);

            StackPanel headerStack = new StackPanel();
            headerStack.Children.Add(headerLine);
            headerStack.Children.Add(_statusPanel);
            headerStack.Children.Add(translateLine);

            Border header = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(12, 8),
                Margin = new Thickness(10, 0, 10, 6),
                Child = headerStack,
            };

            // Mappings table.
            Grid columnHeader = new Grid { ColumnDefinitions = new ColumnDefinitions(MappingColumnSpec) };
            AddHeaderCell(columnHeader, 0, "Logical");
            AddHeaderCell(columnHeader, 1, "Physical");
            AddHeaderCell(columnHeader, 2, "Kind");
            AddHeaderCell(columnHeader, 3, "Detail");
            Border columnHeaderBorder = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6),
                Child = columnHeader,
            };

            _mappingsPanel = new StackPanel();
            ScrollViewer scroll = new ScrollViewer
            {
                Content = _mappingsPanel,
                Background = Themes.ThemeBrushes.PanelBackground,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };

            Grid table = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(columnHeaderBorder, 0);
            Grid.SetRow(scroll, 1);
            table.Children.Add(columnHeaderBorder);
            table.Children.Add(scroll);
            Border tableBorder = new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 0, 10, 10),
                Child = table,
            };

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            Grid.SetRow(toolbar, 0);
            Grid.SetRow(header, 1);
            Grid.SetRow(tableBorder, 2);
            root.Children.Add(toolbar);
            root.Children.Add(header);
            root.Children.Add(tableBorder);
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += OnTick;

            Opened += (s, e) => { RescanMmus(); ApplyTimer(); };
            Closed += (s, e) => _timer.Stop();
        }

        /// <summary>
        /// Names of the MMUs offered in the picker. Exposed for tests.
        /// </summary>
        public IReadOnlyList<string> MmuNames
        {
            get
            {
                List<string> names = new List<string>(_mmus.Count);
                for (int i = 0; i < _mmus.Count; i++) names.Add(_mmus[i].MmuName);
                return names;
            }
        }

        /// <summary>
        /// The snapshot being shown, or null. Exposed for tests.
        /// </summary>
        public MmuSnapshot? CurrentSnapshot
        {
            get { return _current; }
        }

        /// <summary>
        /// The translate result text. Exposed for tests.
        /// </summary>
        public string TranslateResultText
        {
            get { return _translateResult.Text ?? string.Empty; }
        }

        /// <summary>
        /// Translates <paramref name="text"/> as if typed into the box. Exposed for tests.
        /// </summary>
        /// <param name="text">
        /// An address.
        /// </param>
        public void TranslateText(string text)
        {
            _translateBox.Text = text;
            Translate();
        }

        /// <summary>
        /// Re-reads the selected MMU now, as the timer would. Exposed for tests.
        /// </summary>
        public void Refresh()
        {
            IMmuInspectable? mmu = _mmu;
            if (mmu == null) return;

            MmuSnapshot? snapshot = null;
            bool read = _engine.TryInvoke(() => { snapshot = new MmuSnapshot(mmu); }, ReadTimeoutMilliseconds);
            if (!read || snapshot == null)
            {
                SetStatus("Machine busy — waiting for the next refresh");
                return;
            }

            _previous = _current;
            _current = snapshot;
            Render(snapshot, _previous);
            SetStatus("Updated " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        }

        // ── MMUs ────────────────────────────────────────────────────────────

        /// <summary>
        /// Finds the machine's MMUs and fills the picker.
        /// </summary>
        private void RescanMmus()
        {
            MachineBase? machine = _engine.CurrentMachine;
            _scannedMachine = machine;
            _mmu = null;
            _previous = null;
            _current = null;

            List<IMmuInspectable>? found = null;
            if (machine != null)
            {
                bool ok = _engine.TryInvoke(() => { found = MmuInspection.FindAll(machine.Cpu, machine.Bus); }, ReadTimeoutMilliseconds * 5);
                if (!ok)
                {
                    SetStatus("Machine busy — could not scan for MMUs; press Refresh");
                    return;
                }
            }

            _mmus = found ?? new List<IMmuInspectable>();
            List<string> names = new List<string>(_mmus.Count);
            for (int i = 0; i < _mmus.Count; i++) names.Add(_mmus[i].MmuName);
            _picker.ItemsSource = names;

            if (_mmus.Count == 0)
            {
                _nameText.Text = machine == null ? "No machine running" : "This machine has no inspectable MMU";
                _enabledText.Text = string.Empty;
                _statusPanel.Children.Clear();
                _mappingsPanel.Children.Clear();
                _translateResult.Text = string.Empty;
                SetStatus(machine == null ? "No machine running" : "Nothing on this machine implements IMmuInspectable yet");
                return;
            }

            _picker.SelectedIndex = 0;
        }

        /// <summary>
        /// The user picked another MMU.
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
            if (index < 0 || index >= _mmus.Count) return;
            _mmu = _mmus[index];
            _previous = null;
            _current = null;
            _translateResult.Text = string.Empty;
            Refresh();
        }

        /// <summary>
        /// One timer tick.
        /// </summary>
        /// <param name="sender">
        /// The timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnTick(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(_engine.CurrentMachine, _scannedMachine))
            {
                RescanMmus();
                return;
            }

            Refresh();
        }

        /// <summary>
        /// Starts or stops the timer to match the check box.
        /// </summary>
        private void ApplyTimer()
        {
            if (_autoRefresh.IsChecked == true)
            {
                if (!_timer.IsEnabled) _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }

        // ── Rendering ───────────────────────────────────────────────────────

        /// <summary>
        /// Draws <paramref name="snapshot"/>, highlighting what moved since <paramref name="previous"/>.
        /// </summary>
        /// <param name="snapshot">
        /// The snapshot to show.
        /// </param>
        /// <param name="previous">
        /// The one before, or null.
        /// </param>
        private void Render(MmuSnapshot snapshot, MmuSnapshot? previous)
        {
            _nameText.Text = snapshot.Name;
            _enabledText.Text = snapshot.Enabled ? "translation ON" : "translation OFF (pass-through)";
            _enabledText.Foreground = snapshot.Enabled ? Themes.ThemeBrushes.Success : Themes.ThemeBrushes.SecondaryText;

            _statusPanel.Children.Clear();
            for (int i = 0; i < snapshot.Status.Count; i++)
            {
                MmuStatusEntry line = snapshot.Status[i];
                bool changed = snapshot.StatusChangedSince(previous, i);
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                TextBlock name = UiParts.Caption(line.Name);
                name.Width = 180;
                row.Children.Add(name);
                row.Children.Add(new TextBlock
                {
                    Text = line.Value,
                    FontFamily = UiParts.MonoFont,
                    Foreground = changed ? Themes.ThemeBrushes.Warning : Themes.ThemeBrushes.PrimaryText,
                    FontWeight = changed ? FontWeight.Bold : FontWeight.Normal,
                });
                _statusPanel.Children.Add(row);
            }

            _mappingsPanel.Children.Clear();
            if (snapshot.Mappings.Count == 0)
            {
                _mappingsPanel.Children.Add(UiParts.Caption("The MMU reports no mappings.", margin: 12));
                return;
            }

            for (int i = 0; i < snapshot.Mappings.Count; i++)
            {
                MmuMappingEntry m = snapshot.Mappings[i];
                bool changed = snapshot.MappingChangedSince(previous, i);
                IBrush valueBrush = changed ? Themes.ThemeBrushes.Warning : Themes.ThemeBrushes.PrimaryText;
                FontWeight weight = changed ? FontWeight.Bold : FontWeight.Normal;

                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(MappingColumnSpec) };
                AddCell(grid, 0, snapshot.FormatAddress(m.LogicalStart) + "..", mono: true, brush: valueBrush, weight: weight, suffix: snapshot.FormatAddress(m.LogicalEnd));
                AddCell(grid, 1, snapshot.FormatAddress(m.PhysicalStart), mono: true, brush: valueBrush, weight: weight);
                AddCell(grid, 2, m.Kind ?? string.Empty, mono: false, brush: Themes.ThemeBrushes.Accent, weight: FontWeight.Bold);
                AddCell(grid, 3, m.Detail ?? string.Empty, mono: false, brush: Themes.ThemeBrushes.SecondaryText, weight: FontWeight.Normal);

                _mappingsPanel.Children.Add(new Border
                {
                    BorderBrush = Themes.ThemeBrushes.Border,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 4),
                    Child = grid,
                });
            }
        }

        /// <summary>
        /// Translates the address in the box through the selected MMU, under the lock.
        /// </summary>
        private void Translate()
        {
            IMmuInspectable? mmu = _mmu;
            if (mmu == null)
            {
                _translateResult.Text = "No MMU selected.";
                return;
            }

            if (!NumberText.TryParseTyped(_translateBox.Text, out ulong logical))
            {
                _translateResult.Text = "Not an address: " + (_translateBox.Text ?? string.Empty);
                return;
            }

            bool mapped = false;
            MmuTranslationResult result = default;
            bool read = _engine.TryInvoke(() => { mapped = mmu.TryTranslateForDebug(logical, out result); }, ReadTimeoutMilliseconds * 5);
            if (!read)
            {
                _translateResult.Text = "Machine busy — try again.";
                return;
            }

            MmuSnapshot? snap = _current;
            string logicalText = snap != null ? snap.FormatAddress(logical) : "0x" + logical.ToString("X", CultureInfo.InvariantCulture);
            if (mapped)
            {
                string physicalText = snap != null ? snap.FormatAddress(result.PhysicalAddress) : "0x" + result.PhysicalAddress.ToString("X", CultureInfo.InvariantCulture);
                _translateResult.Text = logicalText + " → " + physicalText + "  " + (result.Kind ?? string.Empty)
                    + (string.IsNullOrEmpty(result.Detail) ? string.Empty : "  (" + result.Detail + ")");
                _translateResult.Foreground = Themes.ThemeBrushes.PrimaryText;
            }
            else
            {
                _translateResult.Text = logicalText + " → not mapped  " + (result.Kind ?? string.Empty)
                    + (string.IsNullOrEmpty(result.Detail) ? string.Empty : "  (" + result.Detail + ")");
                _translateResult.Foreground = Themes.ThemeBrushes.Warning;
            }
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
        /// Adds <paramref name="text"/> as a cell in column <paramref name="column"/> of <paramref name="grid"/>; an optional <paramref name="suffix"/> is drawn dimmer after it.
        /// </summary>
        /// <param name="grid">
        /// The row.
        /// </param>
        /// <param name="column">
        /// Column index.
        /// </param>
        /// <param name="text">
        /// Cell text.
        /// </param>
        /// <param name="mono">
        /// Monospace or proportional.
        /// </param>
        /// <param name="brush">
        /// Text brush.
        /// </param>
        /// <param name="weight">
        /// Font weight.
        /// </param>
        /// <param name="suffix">
        /// Optional trailing text in the secondary colour.
        /// </param>
        private static void AddCell(Grid grid, int column, string text, bool mono, IBrush brush, FontWeight weight, string? suffix = null)
        {
            StackPanel cell = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock main = new TextBlock { Text = text, Foreground = brush, FontWeight = weight, FontSize = 12 };
            if (mono) main.FontFamily = UiParts.MonoFont;
            cell.Children.Add(main);
            if (suffix != null)
            {
                TextBlock tail = new TextBlock { Text = suffix, Foreground = Themes.ThemeBrushes.SecondaryText, FontSize = 12, FontFamily = UiParts.MonoFont };
                cell.Children.Add(tail);
            }

            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }

        /// <summary>
        /// Adds <paramref name="text"/> as a bold heading in column <paramref name="column"/> of <paramref name="grid"/>.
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
        private static void AddHeaderCell(Grid grid, int column, string text)
        {
            TextBlock cell = new TextBlock { Text = text, FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.SecondaryText, FontSize = 11 };
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
    }
}
