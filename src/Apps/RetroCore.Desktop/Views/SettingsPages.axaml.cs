//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Views
{
    /// <summary>
    /// RetroCore's own pages of the Settings tab: Display, Terminal, MCP, DAP, Storage and Machines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-12-03: Settings has Save and Cancel, and nothing is stored until Save. So a change
    /// in a control only changes what the page shows (the status lines, the colour sample); <see cref="Save"/>
    /// writes every page to preferences.txt and config.json, and <see cref="Cancel"/> fills every
    /// control again from what is stored. The theme and the coloured icons are on RetroFrame's own
    /// Appearance page, which changes them at once as RetroFrame does in every app.
    /// </para>
    /// <para>
    /// This used to be the separate Preferences window. That window is gone (Ronny's order, the same
    /// day); this control is never shown by itself: <see cref="TakePages"/> lifts each page into the tab.
    /// </para>
    /// </remarks>
    public partial class SettingsPages : UserControl
    {
        /// <summary>
        /// The scaling choices in the order the ComboBox lists them; the index of the selection
        /// maps into this.
        /// </summary>
        private static readonly RetroCore.Desktop.Controls.DisplayScalingMode[] ScalingOrder =
        {
            RetroCore.Desktop.Controls.DisplayScalingMode.Fill,
            RetroCore.Desktop.Controls.DisplayScalingMode.Stretch,
            RetroCore.Desktop.Controls.DisplayScalingMode.Integer,
        };

        /// <summary>The settings service the Display page is stored in, or null before <see cref="UseDisplayConfig"/>.</summary>
        private RetroCore.Desktop.Hosting.Config.RetroCoreConfigService? _displayConfig;

        /// <summary>Called after a save changed the display settings, so the picture follows.</summary>
        private DisplaySettingsChangedHandler? _displayChanged;

        /// <summary>The Machines page, or null before <see cref="UseGlobalConfig"/>.</summary>
        private RetroCore.Desktop.Controls.GlobalSettingsPanel? _globalPanel;

        /// <summary>The Storage page: where the files are, and Move home.</summary>
        private readonly RetroCore.Desktop.Controls.StoragePanel _storage;

        /// <summary>True while the controls are filled from what is stored, so that is not taken for a change.</summary>
        private bool _initializing = true;

        /// <summary>True when a control was changed since the last save or cancel.</summary>
        private bool _changed;

        /// <summary>Called when the terminal colours were saved.</summary>
        public delegate void TerminalColoursChangedHandler();

        /// <summary>Called when the display settings were saved.</summary>
        public delegate void DisplaySettingsChangedHandler();

        /// <summary>Called when a control was changed and the pages now differ from what is stored.</summary>
        public delegate void ChangedHandler();

        /// <summary>
        /// Initializes a new instance of the <see cref="SettingsPages"/> class, filled from what is stored.
        /// </summary>
        public SettingsPages()
        {
            InitializeComponent();
            ComboBox? colours = this.FindControl<ComboBox>("TerminalColourCombo");
            if (colours != null) colours.ItemsSource = TerminalColourChoice.All;
            LoadStored();
            SetDisplayControlsEnabled(false);

            // Storage: where RetroCore keeps its files and Move (house UI guide section 17). Where the
            // data folder is, is kept in the pointer file %USERPROFILE%\RetroCore\data-root.json, not in
            // preferences.txt or config.json, because both hosts read it before anything else starts.
            _storage = new RetroCore.Desktop.Controls.StoragePanel();
            _storage.Changed = OnGlobalPanelChanged;
            this.FindControl<TabControl>("PageTabs")?.Items.Add(new TabItem { Header = "Storage", FontSize = 13, Content = _storage });
            _initializing = false;
        }

        /// <summary>
        /// Gets the Storage page (where the files are, and Move home).
        /// </summary>
        public RetroCore.Desktop.Controls.StoragePanel Storage
        {
            get { return _storage; }
        }

        /// <summary>
        /// Gets or sets what repaints the running console after a save changed its colours.
        /// </summary>
        public TerminalColoursChangedHandler? TerminalColoursChanged { get; set; }

        /// <summary>
        /// Gets or sets what is told when a control was changed (to mark the tab as having changes).
        /// </summary>
        public ChangedHandler? Changed { get; set; }

        /// <summary>
        /// Gets whether a control was changed since the last save or cancel.
        /// </summary>
        public bool HasChanges
        {
            get { return _changed || (_globalPanel != null && _globalPanel.HasChanges) || _storage.HasChanges; }
        }

        /// <summary>
        /// Adds the Machines page: the program-wide config.json settings and the preferences.txt keys
        /// no other page shows.
        /// </summary>
        /// <param name="config">The settings service the main window owns.</param>
        /// <param name="machines">The machines the program has (the catalogue).</param>
        /// <returns>The page.</returns>
        public RetroCore.Desktop.Controls.GlobalSettingsPanel UseGlobalConfig(
            RetroCore.Desktop.Hosting.Config.RetroCoreConfigService config,
            IReadOnlyList<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> machines)
        {
            RetroCore.Desktop.Controls.GlobalSettingsPanel panel =
                new RetroCore.Desktop.Controls.GlobalSettingsPanel(config, machines);
            panel.Changed = OnGlobalPanelChanged;
            _globalPanel = panel;
            TabItem tab = new TabItem
            {
                Header = "Machines",
                FontSize = 13,
                Content = panel,
            };
            TabControl? tabs = this.FindControl<TabControl>("PageTabs");
            tabs?.Items.Add(tab);
            return panel;
        }

        /// <summary>
        /// Connects the Display page to the global config.json the main window owns, and fills it
        /// from there.
        /// </summary>
        /// <param name="config">The settings service.</param>
        /// <param name="changed">Called after a save changed the display settings, or null.</param>
        public void UseDisplayConfig(
            RetroCore.Desktop.Hosting.Config.RetroCoreConfigService config,
            DisplaySettingsChangedHandler? changed)
        {
            _displayConfig = config;
            _displayChanged = changed;

            bool wasInitializing = _initializing;
            _initializing = true;
            LoadDisplay();
            SetDisplayControlsEnabled(true);
            _initializing = wasInitializing;
        }

        /// <summary>
        /// Stores every page: preferences.txt (terminal colours, MCP, DAP and the Machines page's keys)
        /// and config.json (display, the Machines page).
        /// </summary>
        /// <param name="restart">
        /// What changed that is only used from the next launch, as one sentence; null when nothing of that kind changed.
        /// </param>
        /// <returns>What could not be stored, or null when all of it was.</returns>
        public string? Save(out string? restart)
        {
            restart = null;
            ThemeManager tm = ThemeManager.Instance;
            List<string> nextLaunch = new List<string>();

            // Terminal colours. A custom hex that does not parse stops the save with a plain message
            // rather than storing half of it.
            bool coloursChanged = false;
            ComboBox? colourCombo = this.FindControl<ComboBox>("TerminalColourCombo");
            if (colourCombo?.SelectedItem is TerminalColourChoice choice && !string.Equals(choice.Id, tm.TerminalColourId, System.StringComparison.OrdinalIgnoreCase))
            {
                tm.TerminalColourId = choice.Id;
                coloursChanged = true;
            }

            if (IsCustomChosen())
            {
                if (!TryParseHex(this.FindControl<TextBox>("ForegroundHex")?.Text, out int fg))
                {
                    return "The terminal foreground colour is not a colour: write it as #RRGGBB, for example #33FF33.";
                }

                if (!TryParseHex(this.FindControl<TextBox>("BackgroundHex")?.Text, out int bg))
                {
                    return "The terminal background colour is not a colour: write it as #RRGGBB, for example #000000.";
                }

                if (fg != tm.TerminalCustomForeground || bg != tm.TerminalCustomBackground)
                {
                    tm.TerminalCustomForeground = fg;
                    tm.TerminalCustomBackground = bg;
                    coloursChanged = true;
                }
            }

            // MCP and DAP: used from the next launch.
            bool mcpOn = this.FindControl<CheckBox>("McpEnabledCheck")?.IsChecked == true;
            int mcpPort = PortOf("McpPortUpDown", tm.McpPort);
            if (mcpOn != tm.McpEnabled || mcpPort != tm.McpPort)
            {
                tm.McpEnabled = mcpOn;
                tm.McpPort = mcpPort;
                nextLaunch.Add("the MCP server");
            }

            bool dapOn = this.FindControl<CheckBox>("DapEnabledCheck")?.IsChecked == true;
            int dapPort = PortOf("DapPortUpDown", tm.DapPort);
            if (dapOn != tm.DapEnabled || dapPort != tm.DapPort)
            {
                tm.DapEnabled = dapOn;
                tm.DapPort = dapPort;
                nextLaunch.Add("the DAP server");
            }

            // The Machines page: config.json and its preferences.txt keys.
            if (_globalPanel != null && _globalPanel.Save())
            {
                nextLaunch.Add("the memory limit");
            }

            // One write of preferences.txt for all of it; a test run never writes the user's file.
            if (!Hosting.RetroCoreHost.SuppressBackgroundServices)
            {
                tm.SavePreferences();
            }

            // Display: config.json, and the picture follows at once.
            if (_displayConfig != null)
            {
                ComboBox? combo = this.FindControl<ComboBox>("ScalingCombo");
                int index = combo == null ? 0 : combo.SelectedIndex;
                if (index < 0 || index >= ScalingOrder.Length) index = 0;
                bool smooth = this.FindControl<CheckBox>("SmoothCheck")?.IsChecked == true;
                if (ScalingOrder[index] != _displayConfig.GetDisplayScaling() || smooth != _displayConfig.GetDisplaySmoothing())
                {
                    _displayConfig.SetDisplay(ScalingOrder[index], smooth);
                    _displayChanged?.Invoke();
                }
            }

            if (coloursChanged) TerminalColoursChanged?.Invoke();

            if (nextLaunch.Count > 0)
            {
                restart = "Restart RetroCore to use the new settings of " + string.Join(", ", nextLaunch) + ".";
            }

            // Storage: moves the home when a new place was given; it switches only when the copy went through.
            string? storage = _storage.Save();
            if (storage != null)
            {
                restart = restart == null ? storage : restart + " " + storage;
            }

            _changed = false;
            _globalPanel?.Refresh();
            ShowStatusLines();
            return null;
        }

        /// <summary>
        /// Throws away every change since the last save: each control shows what is stored again.
        /// </summary>
        public void Cancel()
        {
            _initializing = true;
            LoadStored();
            if (_displayConfig != null) LoadDisplay();
            _initializing = false;
            _globalPanel?.Refresh();
            _storage.Refresh();
            _changed = false;
        }

        /// <summary>
        /// Takes each page out, for RetroFrame's settings tab: one section per page, named as the page.
        /// </summary>
        /// <returns>The sections, in page order.</returns>
        public IReadOnlyList<RetroFrame.Avalonia.Controls.SettingsSection> TakePages()
        {
            List<RetroFrame.Avalonia.Controls.SettingsSection> taken = new List<RetroFrame.Avalonia.Controls.SettingsSection>();
            TabControl? tabs = this.FindControl<TabControl>("PageTabs");
            for (int i = 0; tabs != null && i < tabs.Items.Count; i++)
            {
                if (tabs.Items[i] is not TabItem tab) continue;
                object? page = tab.Content;
                tab.Content = null;
                taken.Add(new RetroFrame.Avalonia.Controls.SettingsSection { Title = tab.Header as string ?? string.Empty, Content = page });
            }
            return taken;
        }

        /// <summary>Parses "#RRGGBB" or "#AARRGGBB" (the '#' optional) into an opaque ARGB value.</summary>
        /// <param name="text">The text.</param>
        /// <param name="argb">The colour.</param>
        /// <returns>True when it parsed.</returns>
        private static bool TryParseHex(string? text, out int argb)
        {
            argb = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string hex = text.Trim().TrimStart('#');
            if (hex.Length != 6 && hex.Length != 8) return false;

            if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
            {
                return false;
            }

            argb = unchecked((int)(value | 0xFF000000u));
            return true;
        }

        /// <summary>"#RRGGBB" for an ARGB value.</summary>
        /// <param name="argb">The colour.</param>
        /// <returns>The text.</returns>
        private static string ToHex(int argb)
        {
            return "#" + (argb & 0x00FFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        }

        /// <summary>An Avalonia colour for an ARGB value, alpha ignored.</summary>
        /// <param name="argb">The colour.</param>
        /// <returns>The colour.</returns>
        private static Avalonia.Media.Color FromArgb(int argb)
        {
            uint v = unchecked((uint)argb);
            return Avalonia.Media.Color.FromRgb((byte)((v >> 16) & 0xFF), (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF));
        }

        /// <summary>The port in a port box, or a fallback when the box is empty or out of range.</summary>
        /// <param name="name">The box.</param>
        /// <param name="fallback">The stored port.</param>
        /// <returns>The port.</returns>
        private int PortOf(string name, int fallback)
        {
            NumericUpDown? box = this.FindControl<NumericUpDown>(name);
            if (box?.Value == null) return fallback;
            int port = (int)box.Value.Value;
            return port < 1 || port > 65535 ? fallback : port;
        }

        /// <summary>Fills the Terminal, MCP and DAP pages from what is stored.</summary>
        private void LoadStored()
        {
            ThemeManager tm = ThemeManager.Instance;

            ComboBox? combo = this.FindControl<ComboBox>("TerminalColourCombo");
            if (combo != null)
            {
                combo.SelectedIndex = -1;
                for (int i = 0; i < TerminalColourChoice.All.Length; i++)
                {
                    if (string.Equals(TerminalColourChoice.All[i].Id, tm.TerminalColourId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        combo.SelectedIndex = i;
                        break;
                    }
                }
                if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
            }

            TextBox? fg = this.FindControl<TextBox>("ForegroundHex");
            if (fg != null) fg.Text = ToHex(tm.TerminalCustomForeground);
            TextBox? bg = this.FindControl<TextBox>("BackgroundHex");
            if (bg != null) bg.Text = ToHex(tm.TerminalCustomBackground);

            CheckBox? mcp = this.FindControl<CheckBox>("McpEnabledCheck");
            if (mcp != null) mcp.IsChecked = tm.McpEnabled;
            NumericUpDown? mcpPort = this.FindControl<NumericUpDown>("McpPortUpDown");
            if (mcpPort != null) mcpPort.Value = tm.McpPort;

            CheckBox? dap = this.FindControl<CheckBox>("DapEnabledCheck");
            if (dap != null) dap.IsChecked = tm.DapEnabled;
            NumericUpDown? dapPort = this.FindControl<NumericUpDown>("DapPortUpDown");
            if (dapPort != null) dapPort.Value = tm.DapPort;

            ShowStatusLines();
        }

        /// <summary>Fills the Display page from config.json.</summary>
        private void LoadDisplay()
        {
            if (_displayConfig == null) return;
            ComboBox? combo = this.FindControl<ComboBox>("ScalingCombo");
            if (combo != null)
            {
                RetroCore.Desktop.Controls.DisplayScalingMode saved = _displayConfig.GetDisplayScaling();
                int index = 0;
                for (int i = 0; i < ScalingOrder.Length; i++)
                {
                    if (ScalingOrder[i] == saved)
                    {
                        index = i;
                        break;
                    }
                }
                combo.SelectedIndex = index;
            }

            CheckBox? smooth = this.FindControl<CheckBox>("SmoothCheck");
            if (smooth != null) smooth.IsChecked = _displayConfig.GetDisplaySmoothing();
        }

        /// <summary>
        /// Greys the Display controls out until a config is attached: with none a choice could not be stored.
        /// </summary>
        /// <param name="enabled">True to make them usable.</param>
        private void SetDisplayControlsEnabled(bool enabled)
        {
            ComboBox? combo = this.FindControl<ComboBox>("ScalingCombo");
            if (combo != null) combo.IsEnabled = enabled;
            CheckBox? smooth = this.FindControl<CheckBox>("SmoothCheck");
            if (smooth != null) smooth.IsEnabled = enabled;
        }

        /// <summary>Whether the Custom terminal colours are chosen in the page (saved or not).</summary>
        /// <returns>True when they are.</returns>
        private bool IsCustomChosen()
        {
            ComboBox? combo = this.FindControl<ComboBox>("TerminalColourCombo");
            return combo?.SelectedItem is TerminalColourChoice choice
                && string.Equals(choice.Id, TerminalColourChoice.CustomId, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Notes a change made in a control, unless the controls are being filled.</summary>
        private void MarkChanged()
        {
            if (_initializing) return;
            _changed = true;
            ShowStatusLines();
            Changed?.Invoke();
        }

        /// <summary>Updates the status lines and the colour sample to what the controls show now.</summary>
        private void ShowStatusLines()
        {
            bool mcpOn = this.FindControl<CheckBox>("McpEnabledCheck")?.IsChecked == true;
            TextBlock? mcp = this.FindControl<TextBlock>("McpStatusText");
            if (mcp != null)
            {
                mcp.Text = mcpOn
                    ? "On next launch: listening on localhost:" + PortOf("McpPortUpDown", ThemeManager.Instance.McpPort).ToString(CultureInfo.InvariantCulture)
                    : "On next launch: MCP server off.";
            }

            bool dapOn = this.FindControl<CheckBox>("DapEnabledCheck")?.IsChecked == true;
            TextBlock? dap = this.FindControl<TextBlock>("DapStatusText");
            if (dap != null)
            {
                dap.Text = dapOn
                    ? "On next launch: listening on localhost:" + PortOf("DapPortUpDown", ThemeManager.Instance.DapPort).ToString(CultureInfo.InvariantCulture) + " — attach VS Code to that port."
                    : "On next launch: DAP server off.";
            }

            RefreshTerminalPreview();
        }

        /// <summary>Paints the colour sample in the colours the page shows now.</summary>
        private void RefreshTerminalPreview()
        {
            ThemeManager tm = ThemeManager.Instance;
            bool custom = IsCustomChosen();
            Grid? panel = this.FindControl<Grid>("CustomColourPanel");
            if (panel != null) panel.IsVisible = custom;

            // For a preset, ask the chip rather than keep a copy of its table here: the table's names
            // do not describe its colours, so reading it is the only way to be sure the sample matches.
            int fgArgb;
            int bgArgb;
            if (custom)
            {
                if (!TryParseHex(this.FindControl<TextBox>("ForegroundHex")?.Text, out fgArgb)) fgArgb = tm.TerminalCustomForeground;
                if (!TryParseHex(this.FindControl<TextBox>("BackgroundHex")?.Text, out bgArgb)) bgArgb = tm.TerminalCustomBackground;
            }
            else
            {
                ComboBox? combo = this.FindControl<ComboBox>("TerminalColourCombo");
                TerminalColourChoice choice = combo?.SelectedItem as TerminalColourChoice ?? TerminalColourChoice.ById(tm.TerminalColourId);
                RetroCore.Chips.Terminal.TerminalDisplay probe =
                    new RetroCore.Chips.Terminal.TerminalDisplay(8, 2, choice.Style);
                fgArgb = probe.ForegroundArgb;
                bgArgb = probe.BackgroundArgb;
            }

            Avalonia.Media.Color fgColour = FromArgb(fgArgb);
            Avalonia.Media.Color bgColour = FromArgb(bgArgb);

            // These four paint the user's chosen terminal colours, not the app's theme: they stay literal.
            Border? fgSwatch = this.FindControl<Border>("ForegroundSwatch");
            if (fgSwatch != null) fgSwatch.Background = new Avalonia.Media.SolidColorBrush(fgColour);
            Border? bgSwatch = this.FindControl<Border>("BackgroundSwatch");
            if (bgSwatch != null) bgSwatch.Background = new Avalonia.Media.SolidColorBrush(bgColour);
            Border? preview = this.FindControl<Border>("TerminalPreviewBorder");
            if (preview != null) preview.Background = new Avalonia.Media.SolidColorBrush(bgColour);
            TextBlock? previewText = this.FindControl<TextBlock>("TerminalPreviewText");
            if (previewText != null) previewText.Foreground = new Avalonia.Media.SolidColorBrush(fgColour);

            TextBlock? status = this.FindControl<TextBlock>("TerminalStatusText");
            if (status != null)
            {
                status.Text = "Applies to machines with a serial console (ACCP, CP/M, ND-100 …). "
                    + "Used from the next time a console machine is started, and by a running console when saved.";
            }
        }

        private void OnGlobalPanelChanged()
        {
            if (_initializing) return;
            Changed?.Invoke();
        }

        private void OnScalingChanged(object? sender, SelectionChangedEventArgs e)
        {
            MarkChanged();
        }

        private void OnSmoothChanged(object? sender, RoutedEventArgs e)
        {
            MarkChanged();
        }

        private void OnTerminalColourChanged(object? sender, SelectionChangedEventArgs e)
        {
            MarkChanged();
        }

        private void OnCustomColourCommitted(object? sender, RoutedEventArgs e)
        {
            MarkChanged();
        }

        private void OnCustomColourKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
        {
            if (e.Key == Avalonia.Input.Key.Enter) MarkChanged();
        }

        private void OnMcpEnabledChanged(object? sender, RoutedEventArgs e)
        {
            MarkChanged();
        }

        private void OnMcpPortChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        {
            MarkChanged();
        }

        private void OnDapEnabledChanged(object? sender, RoutedEventArgs e)
        {
            MarkChanged();
        }

        private void OnDapPortChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        {
            MarkChanged();
        }
    }
}
