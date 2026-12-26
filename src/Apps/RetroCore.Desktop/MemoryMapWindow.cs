//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Text;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows how the running machine's address space is laid out: every RAM and ROM range, every
    /// overlay with its live enabled state, every memory-mapped chip, the I/O ports, the chips on
    /// the scheduler, and what does the banking.
    /// </summary>
    /// <remarks>
    /// <para>Ported from the memory map window in the old <c>Emulated.UI.Avalon</c> front end. That
    /// window read the bus's private mapper fields by reflection and broke whenever the bus changed
    /// shape. This one asks the bus through <see cref="ISystemBus.GetMemoryRegions"/>, the device
    /// lists and the shared <see cref="ChipDiscovery"/>, so it shows exactly what the bus consults
    /// when the CPU reads.</para>
    /// <para>Everything is read under the engine lock through <see cref="EmulationEngine.TryInvoke"/>
    /// and refreshed on a timer, because overlays flip at run time (a boot ROM that vanishes, a
    /// language card paged in) and the map must follow.</para>
    /// </remarks>
    public sealed class MemoryMapWindow : Window
    {
        /// <summary>
        /// Refresh interval. Overlays change rarely, so this is slow and cheap.
        /// </summary>
        private const int RefreshMilliseconds = 500;

        /// <summary>
        /// How long a refresh waits for the emulation lock before trying next tick.
        /// </summary>
        private const int ReadTimeoutMilliseconds = 40;

        /// <summary>
        /// Columns of the memory table: swatch, range, name, size, kind, state, space.
        /// </summary>
        private const string RegionColumnSpec = "18,200,180,90,70,160,*";

        /// <summary>
        /// Columns of the I/O table: range, name, type, width.
        /// </summary>
        private const string IoColumnSpec = "160,200,160,*";

        /// <summary>
        /// Columns of the scheduled-chips table: name, frequency, window, type.
        /// </summary>
        private const string ScheduledColumnSpec = "200,140,200,*";

        private readonly EmulationEngine _engine;
        private readonly DispatcherTimer _timer;

        private readonly CheckBox _autoRefresh;
        private readonly TextBlock _status;
        private readonly TextBlock _machineText;
        private readonly TextBlock _summaryText;
        private readonly StackPanel _regionsPanel;
        private readonly StackPanel _ioPanel;
        private readonly StackPanel _scheduledPanel;
        private readonly StackPanel _bankingPanel;

        private MemoryRegionInfo[] _regions = Array.Empty<MemoryRegionInfo>();
        private int _ioRows;
        private int _scheduledRows;

        /// <summary>
        /// Builds the window against <paramref name="engine"/>, which owns the machine.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine; its current machine's bus is shown.
        /// </param>
        public MemoryMapWindow(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));

            Title = "RetroCore — Memory Map";
            Width = 1000;
            Height = 680;
            MinWidth = 700;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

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

            Button copy = new Button { Content = "Copy as text" };
            copy.Click += (s, e) => CopyAsText();

            _status = UiParts.Caption(string.Empty);
            _status.Margin = new Thickness(12, 0, 0, 0);

            StackPanel toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10, 8, 10, 6) };
            toolbar.Children.Add(refresh);
            toolbar.Children.Add(_autoRefresh);
            toolbar.Children.Add(copy);
            toolbar.Children.Add(_status);

            _machineText = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent };
            _summaryText = new TextBlock { Foreground = Themes.ThemeBrushes.PrimaryText, FontFamily = UiParts.MonoFont };
            StackPanel headerStack = new StackPanel { Spacing = 4 };
            headerStack.Children.Add(_machineText);
            headerStack.Children.Add(_summaryText);
            headerStack.Children.Add(BuildLegend());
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

            _regionsPanel = new StackPanel();
            _ioPanel = new StackPanel();
            _scheduledPanel = new StackPanel();
            _bankingPanel = new StackPanel { Spacing = 4, Margin = new Thickness(8) };

            TabControl tabs = new TabControl { Margin = new Thickness(10, 0, 10, 10) };
            tabs.Items.Add(Tab("Memory", RegionColumnSpec, new[] { string.Empty, "Range", "Name", "Size", "Kind", "State", "Space" }, _regionsPanel));
            tabs.Items.Add(Tab("I/O ports", IoColumnSpec, new[] { "Ports", "Name", "Type", "Width" }, _ioPanel));
            tabs.Items.Add(Tab("Scheduled chips", ScheduledColumnSpec, new[] { "Chip", "Frequency", "Address window", "Class" }, _scheduledPanel));
            tabs.Items.Add(new TabItem { Header = "Banking", Content = new ScrollViewer { Content = _bankingPanel, Background = Themes.ThemeBrushes.PanelBackground } });

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            Grid.SetRow(toolbar, 0);
            Grid.SetRow(header, 1);
            Grid.SetRow(tabs, 2);
            root.Children.Add(toolbar);
            root.Children.Add(header);
            root.Children.Add(tabs);
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += (s, e) => Refresh();

            Opened += (s, e) => { Refresh(); ApplyTimer(); };
            Closed += (s, e) => _timer.Stop();
        }

        /// <summary>
        /// The regions shown, in display order (space, then start address). Exposed for tests.
        /// </summary>
        public IReadOnlyList<MemoryRegionInfo> ListedRegions
        {
            get { return _regions; }
        }

        /// <summary>
        /// Rows in the I/O ports tab. Exposed for tests.
        /// </summary>
        public int IoPortRowCount
        {
            get { return _ioRows; }
        }

        /// <summary>
        /// Rows in the scheduled-chips tab. Exposed for tests.
        /// </summary>
        public int ScheduledRowCount
        {
            get { return _scheduledRows; }
        }

        /// <summary>
        /// The header's one-line summary (RAM / ROM totals and counts). Exposed for tests.
        /// </summary>
        public string SummaryText
        {
            get { return _summaryText.Text ?? string.Empty; }
        }

        /// <summary>
        /// Re-reads the bus and rebuilds every tab.
        /// </summary>
        public void Refresh()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null)
            {
                _machineText.Text = "No machine running";
                _summaryText.Text = string.Empty;
                _regions = Array.Empty<MemoryRegionInfo>();
                _regionsPanel.Children.Clear();
                _ioPanel.Children.Clear();
                _scheduledPanel.Children.Clear();
                _bankingPanel.Children.Clear();
                _ioRows = 0;
                _scheduledRows = 0;
                SetStatus("No machine running");
                return;
            }

            ISystemBus bus = machine.Bus;
            IReadOnlyList<MemoryRegionInfo>? regions = null;
            IReadOnlyList<IIODevice>? io8 = null;
            IReadOnlyList<IIODevice16>? io16 = null;
            IReadOnlyList<ScheduledChipInfo>? scheduled = null;
            List<DiscoveredChip>? chips = null;
            uint addressMask = 0xFFFFFFFF;

            bool read = _engine.TryInvoke(() =>
            {
                regions = bus.GetMemoryRegions();
                io8 = bus.GetIODevices();
                io16 = bus.GetIODevices16();
                scheduled = bus.GetScheduledChips();
                chips = ChipDiscovery.Collect(bus);
                addressMask = machine.Cpu.AddressMask;
            }, ReadTimeoutMilliseconds);

            if (!read || regions == null || io8 == null || io16 == null || scheduled == null || chips == null)
            {
                SetStatus("Machine busy — waiting for the next refresh");
                return;
            }

            _machineText.Text = TrimMachineName(machine.GetType().Name);

            MemoryRegionInfo[] sorted = new MemoryRegionInfo[regions.Count];
            for (int i = 0; i < sorted.Length; i++) sorted[i] = regions[i];
            Array.Sort(sorted, CompareRegions);
            _regions = sorted;

            FillRegions(sorted);
            FillIo(io8, io16);
            FillScheduled(scheduled);
            FillBanking(sorted, chips);
            _summaryText.Text = BuildSummary(sorted, io8.Count + io16.Count, addressMask);
            SetStatus("Updated " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        }

        // ── Tabs ────────────────────────────────────────────────────────────

        /// <summary>
        /// Rebuilds the Memory tab.
        /// </summary>
        /// <param name="regions">
        /// Sorted regions.
        /// </param>
        private void FillRegions(MemoryRegionInfo[] regions)
        {
            _regionsPanel.Children.Clear();
            if (regions.Length == 0)
            {
                _regionsPanel.Children.Add(UiParts.Caption("The bus reports no memory regions.", margin: 12));
                return;
            }

            int digits = AddressDigits(regions);
            for (int i = 0; i < regions.Length; i++)
            {
                MemoryRegionInfo r = regions[i];
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(RegionColumnSpec) };

                Border swatch = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(2),
                    Background = KindBrush(r.Kind),
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = r.IsEnabled ? 1.0 : 0.35,
                };
                Grid.SetColumn(swatch, 0);
                grid.Children.Add(swatch);

                AddCell(grid, 1, FormatRange(r.StartAddress, r.EndAddress, digits), mono: true, bold: true);
                AddCell(grid, 2, r.Name, mono: false, bold: true, brush: Themes.ThemeBrushes.Accent);
                AddCell(grid, 3, ByteSizeFormatter.Format(r.Span), mono: true);
                AddCell(grid, 4, r.Kind.ToString(), mono: false);
                AddCell(grid, 5, DescribeState(r), mono: false, brush: Themes.ThemeBrushes.SecondaryText);
                AddCell(grid, 6, r.SpaceName ?? string.Empty, mono: false, brush: Themes.ThemeBrushes.SecondaryText);

                _regionsPanel.Children.Add(RowBorder(grid, r.IsEnabled));
            }
        }

        /// <summary>
        /// Rebuilds the I/O ports tab.
        /// </summary>
        /// <param name="io8">
        /// 8-bit port devices.
        /// </param>
        /// <param name="io16">
        /// 16-bit port devices.
        /// </param>
        private void FillIo(IReadOnlyList<IIODevice> io8, IReadOnlyList<IIODevice16> io16)
        {
            _ioPanel.Children.Clear();
            _ioRows = 0;

            for (int i = 0; i < io8.Count; i++)
            {
                IIODevice d = io8[i];
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(IoColumnSpec) };
                AddCell(grid, 0, FormatRange(d.StartPort, d.EndPort, d.EndPort > 0xFF ? 4 : 2), mono: true, bold: true);
                AddCell(grid, 1, d.Name, mono: false, bold: true, brush: Themes.ThemeBrushes.Accent);
                AddCell(grid, 2, d.ChipType, mono: false);
                AddCell(grid, 3, "8-bit", mono: false, brush: Themes.ThemeBrushes.SecondaryText);
                _ioPanel.Children.Add(RowBorder(grid, d.IsEnabled));
                _ioRows++;
            }

            for (int i = 0; i < io16.Count; i++)
            {
                IIODevice16 d = io16[i];
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(IoColumnSpec) };
                // A 16-bit port device (ND-100 IOX space) declares a base and a length, not an end.
                uint last = d.IOLength > 0 ? d.IOBase + d.IOLength - 1 : d.IOBase;
                AddCell(grid, 0, FormatRange(d.IOBase, last, 6) + "  ident 0x" + d.IdentCode.ToString("X4", CultureInfo.InvariantCulture), mono: true, bold: true);
                AddCell(grid, 1, d.Name, mono: false, bold: true, brush: Themes.ThemeBrushes.Accent);
                AddCell(grid, 2, d.ChipType, mono: false);
                AddCell(grid, 3, "16-bit", mono: false, brush: Themes.ThemeBrushes.SecondaryText);
                _ioPanel.Children.Add(RowBorder(grid, d.IsEnabled));
                _ioRows++;
            }

            if (_ioRows == 0)
            {
                _ioPanel.Children.Add(UiParts.Caption("No port-mapped devices. This machine's chips are memory-mapped; see the Memory tab.", margin: 12));
            }
        }

        /// <summary>
        /// Rebuilds the scheduled-chips tab from <paramref name="scheduled"/>.
        /// </summary>
        /// <param name="scheduled">
        /// The scheduler's chips.
        /// </param>
        private void FillScheduled(IReadOnlyList<ScheduledChipInfo> scheduled)
        {
            _scheduledPanel.Children.Clear();
            _scheduledRows = 0;
            for (int i = 0; i < scheduled.Count; i++)
            {
                ScheduledChipInfo info = scheduled[i];
                if (info.Chip == null) continue;
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(ScheduledColumnSpec) };
                string name = !string.IsNullOrEmpty(info.Name) ? info.Name : ChipRegisterInspection.DisplayName(info.Chip);
                AddCell(grid, 0, name, mono: false, bold: true, brush: Themes.ThemeBrushes.Accent);
                AddCell(grid, 1, FormatHz(info.Frequency) + (info.FrequencyExplicitlySet ? string.Empty : " (chip default)"), mono: true);
                string window = ChipRegisterInspection.TryGetAddressWindow(info.Chip, out uint start, out uint end)
                    ? FormatRange(start, end, end > 0xFFFF ? 8 : 4)
                    : "—";
                AddCell(grid, 2, window, mono: true);
                AddCell(grid, 3, info.Chip.GetType().Name, mono: false, brush: Themes.ThemeBrushes.SecondaryText);
                _scheduledPanel.Children.Add(RowBorder(grid, enabled: true));
                _scheduledRows++;
            }

            if (_scheduledRows == 0)
            {
                _scheduledPanel.Children.Add(UiParts.Caption("No chips on the scheduler.", margin: 12));
            }
        }

        /// <summary>
        /// Rebuilds the Banking tab: the overlays in <paramref name="regions"/> with their state, and the <paramref name="chips"/> that do the switching.
        /// </summary>
        /// <param name="regions">
        /// Sorted regions (overlays are picked out of them).
        /// </param>
        /// <param name="chips">
        /// Every chip on the bus.
        /// </param>
        private void FillBanking(MemoryRegionInfo[] regions, List<DiscoveredChip> chips)
        {
            _bankingPanel.Children.Clear();

            int overlays = 0;
            _bankingPanel.Children.Add(Heading("Overlays (regions the machine switches in and out)"));
            int digits = AddressDigits(regions);
            for (int i = 0; i < regions.Length; i++)
            {
                MemoryRegionInfo r = regions[i];
                if (r.Kind != MemoryRegionKind.Overlay) continue;
                overlays++;
                _bankingPanel.Children.Add(UiParts.Mono(
                    FormatRange(r.StartAddress, r.EndAddress, digits).PadRight(digits * 2 + 8)
                    + r.Name.PadRight(22)
                    + (r.IsReadOnly ? "ROM " : "RAM ")
                    + (r.IsEnabled ? "ENABLED" : "disabled"),
                    r.IsEnabled ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText));
            }

            if (overlays == 0)
            {
                _bankingPanel.Children.Add(UiParts.Caption("None. Nothing on this bus is switched at run time."));
            }

            _bankingPanel.Children.Add(Heading("Chips that select banks or translate pages"));
            int controllers = 0;
            for (int i = 0; i < chips.Count; i++)
            {
                object chip = chips[i].Chip;
                List<string> roles = new List<string>(3);
                if (chip is IBankController) roles.Add("bank controller");
                if (chip is IRamBankController) roles.Add("RAM bank controller");
                if (chip is IPageTranslator) roles.Add("page translator");
                if (roles.Count == 0) continue;
                controllers++;
                _bankingPanel.Children.Add(UiParts.Mono(
                    ChipRegisterInspection.DisplayName(chip).PadRight(22) + string.Join(", ", roles) + "   (" + chip.GetType().Name + ")",
                    Themes.ThemeBrushes.PrimaryText));
            }

            if (controllers == 0)
            {
                _bankingPanel.Children.Add(UiParts.Caption("None. The memory map is fixed."));
            }
        }

        // ── Export ──────────────────────────────────────────────────────────

        /// <summary>
        /// Puts every tab's content on the clipboard as plain text.
        /// </summary>
        private void CopyAsText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Memory map — " + (_machineText.Text ?? string.Empty) + " — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine(_summaryText.Text ?? string.Empty);
            sb.AppendLine();
            sb.AppendLine("MEMORY");
            int digits = AddressDigits(_regions);
            for (int i = 0; i < _regions.Length; i++)
            {
                MemoryRegionInfo r = _regions[i];
                sb.Append(FormatRange(r.StartAddress, r.EndAddress, digits).PadRight(digits * 2 + 8))
                  .Append(r.Name.PadRight(22))
                  .Append(ByteSizeFormatter.Format(r.Span).PadRight(10))
                  .Append(r.Kind.ToString().PadRight(9))
                  .Append(DescribeState(r).PadRight(24))
                  .AppendLine(r.SpaceName ?? string.Empty);
            }

            IClipboard? clipboard = Clipboard;
            if (clipboard != null)
            {
                // Fire-and-forget: nothing useful to do with the result, and the exception must not
                // escape onto the UI thread.
                _ = clipboard.SetTextAsync(sb.ToString());
                SetStatus("Copied");
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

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
        /// One-line totals for the header.
        /// </summary>
        /// <param name="regions">
        /// Sorted regions.
        /// </param>
        /// <param name="ioDevices">
        /// Count of port-mapped devices.
        /// </param>
        /// <param name="addressMask">
        /// The CPU's address mask.
        /// </param>
        /// <returns>
        /// The summary.
        /// </returns>
        private static string BuildSummary(MemoryRegionInfo[] regions, int ioDevices, uint addressMask)
        {
            long ram = 0;
            long rom = 0;
            int devices = 0;
            int overlays = 0;
            HashSet<string> spaces = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < regions.Length; i++)
            {
                MemoryRegionInfo r = regions[i];
                if (r.SpaceName != null) spaces.Add(r.SpaceName);
                switch (r.Kind)
                {
                    case MemoryRegionKind.Ram: ram += r.BackingBytes; break;
                    case MemoryRegionKind.Rom: rom += r.BackingBytes; break;
                    case MemoryRegionKind.Overlay: overlays++; break;
                    case MemoryRegionKind.Device: devices++; break;
                }
            }

            int addressBits = 0;
            ulong mask = addressMask;
            while (mask != 0) { addressBits++; mask >>= 1; }

            StringBuilder sb = new StringBuilder();
            sb.Append("RAM ").Append(ByteSizeFormatter.Format((ulong)ram))
              .Append("   ROM ").Append(ByteSizeFormatter.Format((ulong)rom))
              .Append("   ").Append(devices.ToString(CultureInfo.InvariantCulture)).Append(devices == 1 ? " memory-mapped device" : " memory-mapped devices")
              .Append("   ").Append(ioDevices.ToString(CultureInfo.InvariantCulture)).Append(ioDevices == 1 ? " port device" : " port devices")
              .Append("   ").Append(overlays.ToString(CultureInfo.InvariantCulture)).Append(overlays == 1 ? " overlay" : " overlays")
              .Append("   ").Append(addressBits.ToString(CultureInfo.InvariantCulture)).Append("-bit addresses");
            if (spaces.Count > 0)
            {
                sb.Append("   ").Append(spaces.Count.ToString(CultureInfo.InvariantCulture)).Append(spaces.Count == 1 ? " memory space" : " memory spaces");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Sorts by memory space (flat bus first), then start address, then end address.
        /// </summary>
        /// <param name="a">
        /// First.
        /// </param>
        /// <param name="b">
        /// Second.
        /// </param>
        /// <returns>
        /// Comparison result.
        /// </returns>
        private static int CompareRegions(MemoryRegionInfo a, MemoryRegionInfo b)
        {
            int space = string.CompareOrdinal(a.SpaceName ?? string.Empty, b.SpaceName ?? string.Empty);
            if (space != 0) return space;
            if (a.StartAddress != b.StartAddress) return a.StartAddress < b.StartAddress ? -1 : 1;
            if (a.EndAddress != b.EndAddress) return a.EndAddress < b.EndAddress ? -1 : 1;
            return 0;
        }

        /// <summary>
        /// The state column: enabled, disabled, mirrored, read-only.
        /// </summary>
        /// <param name="r">
        /// The region.
        /// </param>
        /// <returns>
        /// Plain words.
        /// </returns>
        private static string DescribeState(MemoryRegionInfo r)
        {
            List<string> parts = new List<string>(3);
            if (!r.IsEnabled) parts.Add("disabled");
            if (r.IsMirrored) parts.Add("mirrored, " + ByteSizeFormatter.Format((ulong)r.BackingBytes) + " backing");
            if (r.Kind == MemoryRegionKind.Overlay && r.IsEnabled) parts.Add("shadows what is under it");
            if (r.Kind == MemoryRegionKind.Device && r.BackingBytes > 0 && !r.IsMirrored) parts.Add("decodes " + ByteSizeFormatter.Format((ulong)r.BackingBytes));
            return parts.Count == 0 ? (r.IsReadOnly ? "read-only" : "read/write") : string.Join("; ", parts);
        }

        /// <summary>
        /// Hex digits needed for the highest address among <paramref name="regions"/>, at least four.
        /// </summary>
        /// <param name="regions">
        /// The regions.
        /// </param>
        /// <returns>
        /// Digit count: 4, 6 or 8.
        /// </returns>
        private static int AddressDigits(MemoryRegionInfo[] regions)
        {
            uint max = 0;
            for (int i = 0; i < regions.Length; i++)
            {
                if (regions[i].EndAddress > max) max = regions[i].EndAddress;
            }

            if (max > 0xFFFFFF) return 8;
            if (max > 0xFFFF) return 6;
            return 4;
        }

        /// <summary>
        /// "0xSTART..0xEND" with fixed digit width.
        /// </summary>
        /// <param name="start">
        /// First address.
        /// </param>
        /// <param name="end">
        /// Last address.
        /// </param>
        /// <param name="digits">
        /// Hex digits.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        private static string FormatRange(uint start, uint end, int digits)
        {
            string f = "X" + digits.ToString(CultureInfo.InvariantCulture);
            return "0x" + start.ToString(f, CultureInfo.InvariantCulture) + "..0x" + end.ToString(f, CultureInfo.InvariantCulture);
        }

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

        /// <summary>
        /// Drops a trailing "Machine" from a class name.
        /// </summary>
        /// <param name="typeName">
        /// The class name.
        /// </param>
        /// <returns>
        /// The shorter name.
        /// </returns>
        private static string TrimMachineName(string typeName)
        {
            return typeName.EndsWith("Machine", StringComparison.Ordinal)
                ? typeName.Substring(0, typeName.Length - "Machine".Length)
                : typeName;
        }

        /// <summary>
        /// The legend colour for <paramref name="kind"/>. These colours carry meaning (the legend names them),
        /// but they come from the theme so they stay readable on every background.
        /// </summary>
        /// <param name="kind">
        /// The kind.
        /// </param>
        /// <returns>
        /// A brush.
        /// </returns>
        private static IBrush KindBrush(MemoryRegionKind kind)
        {
            switch (kind)
            {
                case MemoryRegionKind.Ram: return Themes.ThemeBrushes.Success;
                case MemoryRegionKind.Rom: return Themes.ThemeBrushes.Accent;
                case MemoryRegionKind.Overlay: return Themes.ThemeBrushes.Warning;
                default: return Themes.ThemeBrushes.PrimaryText;
            }
        }

        /// <summary>
        /// The legend strip under the header.
        /// </summary>
        /// <returns>
        /// The legend.
        /// </returns>
        private static StackPanel BuildLegend()
        {
            StackPanel legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            legend.Children.Add(LegendItem(MemoryRegionKind.Ram, "RAM"));
            legend.Children.Add(LegendItem(MemoryRegionKind.Rom, "ROM"));
            legend.Children.Add(LegendItem(MemoryRegionKind.Overlay, "Overlay (switched at run time)"));
            legend.Children.Add(LegendItem(MemoryRegionKind.Device, "Memory-mapped chip"));
            return legend;
        }

        /// <summary>
        /// One swatch plus label in the legend.
        /// </summary>
        /// <param name="kind">
        /// The kind.
        /// </param>
        /// <param name="text">
        /// The label.
        /// </param>
        /// <returns>
        /// The item.
        /// </returns>
        private static StackPanel LegendItem(MemoryRegionKind kind, string text)
        {
            StackPanel item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            item.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = KindBrush(kind), VerticalAlignment = VerticalAlignment.Center });
            item.Children.Add(UiParts.Caption(text));
            return item;
        }

        /// <summary>
        /// Builds a tab holding a column header and <paramref name="rows"/> in a scrolling list.
        /// </summary>
        /// <param name="title">
        /// Tab title.
        /// </param>
        /// <param name="columns">
        /// Column spec.
        /// </param>
        /// <param name="headers">
        /// Header text per column.
        /// </param>
        /// <param name="rows">
        /// The panel the rows go in.
        /// </param>
        /// <returns>
        /// The tab item.
        /// </returns>
        private static TabItem Tab(string title, string columns, string[] headers, StackPanel rows)
        {
            Grid header = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
            for (int i = 0; i < headers.Length; i++)
            {
                if (headers[i].Length == 0) continue;
                TextBlock cell = new TextBlock { Text = headers[i], FontWeight = FontWeight.Bold, FontSize = 11, Foreground = Themes.ThemeBrushes.SecondaryText };
                Grid.SetColumn(cell, i);
                header.Children.Add(cell);
            }

            Border headerBorder = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6),
                Child = header,
            };

            Grid body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            ScrollViewer scroll = new ScrollViewer
            {
                Content = rows,
                Background = Themes.ThemeBrushes.PanelBackground,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            Grid.SetRow(headerBorder, 0);
            Grid.SetRow(scroll, 1);
            body.Children.Add(headerBorder);
            body.Children.Add(scroll);

            return new TabItem { Header = title, Content = body };
        }

        /// <summary>
        /// Wraps <paramref name="grid"/> in the shared row border.
        /// </summary>
        /// <param name="grid">
        /// The row.
        /// </param>
        /// <param name="enabled">
        /// False dims the row.
        /// </param>
        /// <returns>
        /// The border.
        /// </returns>
        private static Border RowBorder(Grid grid, bool enabled)
        {
            return new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 4),
                Opacity = enabled ? 1.0 : 0.55,
                Child = grid,
            };
        }

        /// <summary>
        /// Adds <paramref name="text"/> as a cell in column <paramref name="column"/> of <paramref name="grid"/>.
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
        /// <param name="bold">
        /// Bold or normal.
        /// </param>
        /// <param name="brush">
        /// Text brush, or null for the primary text brush.
        /// </param>
        private static void AddCell(Grid grid, int column, string text, bool mono, bool bold = false, IBrush? brush = null)
        {
            TextBlock cell = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = brush ?? Themes.ThemeBrushes.PrimaryText,
                FontSize = 12,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                TextWrapping = TextWrapping.NoWrap,
            };
            if (mono) cell.FontFamily = UiParts.MonoFont;
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }

        /// <summary>
        /// A bold section heading in the Banking tab.
        /// </summary>
        /// <param name="text">
        /// Heading text.
        /// </param>
        /// <returns>
        /// The text block.
        /// </returns>
        private static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontWeight = FontWeight.Bold, Foreground = Themes.ThemeBrushes.Accent, Margin = new Thickness(0, 6, 0, 2) };
        }
    }
}
