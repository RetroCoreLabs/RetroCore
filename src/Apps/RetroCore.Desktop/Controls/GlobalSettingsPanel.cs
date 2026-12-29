//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Machines page of Settings that shows every program-wide setting the program keeps in files:
    /// each field of config.json (the last machine used, favourites, recent machines, the saved
    /// window size, the old gamepad and debugger sections, and settings written by a newer
    /// version), and the preferences.txt keys that no other page or window shows (Demozoo key,
    /// log file, NATS server and topic).
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-11-18: every setting must be visible and changeable in the program, not only in
    /// a hidden file. Lists are lists with Add / Remove buttons, and machines are picked from a
    /// dropdown of the machines the program has, never typed. Each config.json field has a control
    /// named <c>global-&lt;FieldName&gt;</c>, and a test fails when a field has none.
    /// Ronny, 2026-12-03: nothing in Settings is stored until Save. The buttons and fields here
    /// change only what the page shows; <see cref="Save"/> stores it and <see cref="Refresh"/>
    /// shows what is stored again (Cancel).
    /// </remarks>
    public sealed class GlobalSettingsPanel : StackPanel
    {
        /// <summary>The prefix of the control that shows a config.json field.</summary>
        public const string GlobalControlPrefix = "global-";

        /// <summary>The prefix of the control that shows a preferences.txt key.</summary>
        public const string PreferenceControlPrefix = "pref-";

        /// <summary>The settings service that reads and saves config.json.</summary>
        private readonly RetroCoreConfigService _config;

        /// <summary>The machines the program has, for names and the Add dropdown.</summary>
        private readonly IReadOnlyList<MachineCatalogueEntry> _machines;

        /// <summary>The machine ids behind the favourites list, in list order.</summary>
        private readonly List<string> _favouriteIds = new List<string>();

        /// <summary>The machine ids behind the recent list, in list order.</summary>
        private readonly List<string> _recentIds = new List<string>();

        /// <summary>The keys behind the unknown-settings list, in list order.</summary>
        private readonly List<string> _extraKeys = new List<string>();

        /// <summary>Shows the last machine used.</summary>
        private readonly TextBlock _lastMachine;

        /// <summary>The favourites.</summary>
        private readonly ListBox _favourites;

        /// <summary>The machines that can be added to the favourites.</summary>
        private readonly ComboBox _favouritePick;

        /// <summary>The recent machines.</summary>
        private readonly ListBox _recent;

        /// <summary>How the side panel's machine list is grouped.</summary>
        private readonly ComboBox _grouping;

        /// <summary>The machines whose help has opened by itself.</summary>
        private readonly TextBlock _helpShown;

        /// <summary>Ticked when no machine's help opens by itself.</summary>
        private readonly CheckBox _helpOff;

        /// <summary>The tick as it was stored when the page was filled. The help window has the same box.</summary>
        private bool _storedHelpOff;

        /// <summary>Show again was pressed for the machines' help.</summary>
        private bool _clearHelpShown;

        /// <summary>True while the controls are filled from the settings, so that is not taken for a choice.</summary>
        private bool _refreshing;

        /// <summary>The machine ids stored as favourites when the page was filled, to work out what Save changes.</summary>
        private readonly List<string> _storedFavouriteIds = new List<string>();

        /// <summary>The machine ids stored as recent when the page was filled.</summary>
        private readonly List<string> _storedRecentIds = new List<string>();

        /// <summary>The unknown settings Remove was pressed for since the page was filled.</summary>
        private readonly List<string> _removedExtraKeys = new List<string>();

        /// <summary>The Demozoo key field.</summary>
        private readonly TextBox _demozooKey;

        /// <summary>The log file field.</summary>
        private readonly TextBox _logFile;

        /// <summary>The NATS server field.</summary>
        private readonly TextBox _natsServer;

        /// <summary>The NATS topic field.</summary>
        private readonly TextBox _natsSubject;

        /// <summary>When the machine takes the mouse.</summary>
        private readonly ComboBox _mouseTake;

        /// <summary>The memory limit box.</summary>
        private readonly NumericUpDown _memoryLimit;

        /// <summary>Forget was pressed for the last machine.</summary>
        private bool _forgetLastMachine;

        /// <summary>Forget was pressed for the window size and position.</summary>
        private bool _forgetWindow;

        /// <summary>Remove was pressed for the old gamepad assignments.</summary>
        private bool _clearInput;

        /// <summary>Remove was pressed for the old debugger settings.</summary>
        private bool _clearDebug;

        /// <summary>True when something was changed since the page was filled.</summary>
        private bool _changed;

        /// <summary>Shows the saved window size and position.</summary>
        private readonly TextBlock _window;

        /// <summary>Shows the display settings (changed on the Display tab).</summary>
        private readonly TextBlock _display;

        /// <summary>Shows the old program-wide gamepad assignments.</summary>
        private readonly TextBlock _input;

        /// <summary>Shows the old debugger section.</summary>
        private readonly TextBlock _debug;

        /// <summary>The settings written by a newer version.</summary>
        private readonly ListBox _extra;

        /// <summary>Called when something on the page was changed.</summary>
        public delegate void ChangedHandler();

        /// <summary>
        /// Initializes the page.
        /// </summary>
        /// <param name="config">
        /// The settings service the main window owns.
        /// </param>
        /// <param name="machines">
        /// The machines the program has (the catalogue), for names and the Add dropdown.
        /// </param>
        public GlobalSettingsPanel(RetroCoreConfigService config, IReadOnlyList<MachineCatalogueEntry> machines)
        {
            // Filling the controls is not a change; Refresh at the end clears this.
            _refreshing = true;
            _config = config;
            _machines = machines;
            Spacing = 8;
            Margin = new Avalonia.Thickness(0, 8, 0, 0);

            // Last machine used.
            _lastMachine = Text(GlobalControlPrefix + nameof(GlobalConfig.LastMachineId));
            Children.Add(Section(
                "Last machine used",
                "Kept as a record only: nothing starts at launch unless --machine names a machine.",
                _lastMachine,
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.LastMachineId) + "-forget", "Forget", OnForgetLastMachine))));

            // Favourites.
            _favourites = List(GlobalControlPrefix + nameof(GlobalConfig.FavouriteMachineIds));
            _favouritePick = new ComboBox
            {
                Name = GlobalControlPrefix + nameof(GlobalConfig.FavouriteMachineIds) + "-pick",
                MinWidth = 260,
                PlaceholderText = "Choose a machine",
            };
            for (int i = 0; i < _machines.Count; i++)
            {
                _favouritePick.Items.Add(Label(_machines[i]));
            }
            Children.Add(Section(
                "Favourite machines",
                "The starred machines (the gallery's star and Favourites filter).",
                _favourites,
                Buttons(
                    _favouritePick,
                    Button(GlobalControlPrefix + nameof(GlobalConfig.FavouriteMachineIds) + "-add", "Add", OnAddFavourite),
                    Button(GlobalControlPrefix + nameof(GlobalConfig.FavouriteMachineIds) + "-remove", "Remove", OnRemoveFavourite))));

            // Recent machines.
            _recent = List(GlobalControlPrefix + nameof(GlobalConfig.RecentMachineIds));
            Children.Add(Section(
                "Recent machines",
                "The machines started lately, newest first (the Machine menu shortcuts and the gallery's Recent filter).",
                _recent,
                Buttons(
                    Button(GlobalControlPrefix + nameof(GlobalConfig.RecentMachineIds) + "-remove", "Remove", OnRemoveRecent),
                    Button(GlobalControlPrefix + nameof(GlobalConfig.RecentMachineIds) + "-clear", "Clear", OnClearRecent))));

            // How the side panel's machine list is grouped.
            _grouping = new ComboBox { Name = GlobalControlPrefix + nameof(GlobalConfig.MachineGrouping), MinWidth = 140 };
            for (int i = 0; i < MachineList.Groupings.Length; i++)
            {
                _grouping.Items.Add(MachineList.Label(MachineList.Groupings[i]));
            }
            _grouping.SelectionChanged += OnGroupingChanged;
            Children.Add(Section(
                "Machine list",
                "How the machine list in the side panel is grouped (also the choice above that list, and the command 'ui.machines.group').",
                _grouping,
                null));

            // Help at a machine's first start: the box of the help window, and the machines it has opened for.
            _helpShown = Text(GlobalControlPrefix + nameof(GlobalConfig.HelpShownMachineIds));
            _helpOff = new CheckBox
            {
                Name = GlobalControlPrefix + nameof(GlobalConfig.HelpAtStartOff),
                Content = "Do not show help when a machine is started for the first time",
                FontSize = 12,
            };
            _helpOff.IsCheckedChanged += OnHelpOffChanged;
            Children.Add(Section(
                "Help at the first start",
                "A machine's help opens by itself the first time the machine is started (also the box in the help window, and the command 'ui.help.atstart'). "
                    + "Show again makes it open once more for the machines named here.",
                new StackPanel { Spacing = 6, Children = { _helpOff, _helpShown } },
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.HelpShownMachineIds) + "-clear", "Show again", OnClearHelpShown))));

            // Window size and position.
            _window = Text(GlobalControlPrefix + nameof(GlobalConfig.Window));
            Children.Add(Section(
                "Main window size and position, and the side panel",
                "Saved when the program closes, used at the next launch. The side panel changes with its button, View, Side Panel and the command 'ui.sidepanel.set'.",
                _window,
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.Window) + "-forget", "Forget", OnForgetWindow))));

            // Display: shown here, changed on the Display tab.
            _display = Text(GlobalControlPrefix + nameof(GlobalConfig.Display));
            Children.Add(Section(
                "Display",
                "Changed on the Display tab.",
                _display,
                null));

            // Old gamepad assignments.
            _input = Text(GlobalControlPrefix + nameof(GlobalConfig.Input));
            Children.Add(Section(
                "Old gamepad assignments",
                "Program-wide gamepad-to-port choices from before each machine had its own Controllers page. Used only for a machine with no controller settings of its own.",
                _input,
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.Input) + "-clear", "Remove", OnClearInput))));

            // Old debugger section.
            _debug = Text(GlobalControlPrefix + nameof(GlobalConfig.Debug));
            Children.Add(Section(
                "Old debugger settings",
                "Carried over to the DAP tab, which is where they are changed now.",
                _debug,
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.Debug) + "-clear", "Remove", OnClearDebug))));

            // Settings from a newer version.
            _extra = List(GlobalControlPrefix + nameof(GlobalConfig.Extra));
            Children.Add(Section(
                "Settings this version does not know",
                "Written by a newer version of the program. Kept so that version finds them again.",
                _extra,
                Buttons(Button(GlobalControlPrefix + nameof(GlobalConfig.Extra) + "-remove", "Remove", OnRemoveExtra))));

            // preferences.txt keys no other page shows.
            ThemeManager prefs = ThemeManager.Instance;
            Children.Add(Section(
                "Online media and log",
                "Demozoo key: your own key for the Demozoo catalogue (--demozoo-key overrides it for one run). "
                    + "Log file, NATS server and NATS topic: where the 'file' and 'nats' log destinations write "
                    + "(choose the destinations in the Log Messages window).",
                PreferenceBox("demozoo-key", "Demozoo key", prefs.DemozooApiKey, out _demozooKey),
                new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        PreferenceBox("log-file", "Log file", prefs.LogFile, out _logFile),
                        PreferenceBox("nats-server", "NATS server", prefs.NatsServer, out _natsServer),
                        PreferenceBox("nats-subject", "NATS topic", prefs.NatsSubject, out _natsSubject),
                    },
                }));

            // When the machine takes the mouse (preferences.txt mouse-capture), one line on each choice.
            _mouseTake = new ComboBox { Name = PreferenceControlPrefix + RetroCore.Hosting.Machines.Input.MouseTakes.PreferenceKey, MinWidth = 300 };
            string takeHelp = string.Empty;
            for (int i = 0; i < RetroCore.Hosting.Machines.Input.MouseTakes.Count; i++)
            {
                RetroCore.Hosting.Machines.Input.MouseTake take = RetroCore.Hosting.Machines.Input.MouseTakes.At(i);
                string label = RetroCore.Hosting.Machines.Input.MouseTakes.Label(take);
                _mouseTake.Items.Add(label);
                takeHelp += (i == 0 ? string.Empty : "\n") + label + ": " + RetroCore.Hosting.Machines.Input.MouseTakes.Explanation(take);
            }
            _mouseTake.SelectionChanged += OnMouseTakeChanged;
            Children.Add(Section("When the machine takes the mouse", takeHelp, _mouseTake, null));

            // The memory limit (preferences.txt memory-limit-mb).
            _memoryLimit = new NumericUpDown
            {
                Name = PreferenceControlPrefix + "memory-limit-mb",
                Minimum = 1,
                Maximum = RetroCore.Common.Memory.MemoryLimitMonitor.MaxLimitMegabytes,
                Increment = 512,
                FormatString = "0",
                Value = prefs.MemoryLimitMegabytes,
                FontSize = 12,
                MinWidth = 140,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            _memoryLimit.ValueChanged += OnMemoryLimitChanged;
            Children.Add(Section(
                "Memory limit (megabytes)",
                "The running machine is paused when RetroCore uses this much memory, with a warning at 75 %. Nothing is lost; Continue carries on. "
                    + "Used from the next launch (--memory-limit overrides it for one run, the console command 'memory.limit' changes it live).",
                _memoryLimit,
                null));

            Refresh();
        }

        /// <summary>Gets or sets what is told when something on the page was changed.</summary>
        public ChangedHandler? Changed { get; set; }

        /// <summary>Gets whether something on the page was changed since it was filled or saved.</summary>
        public bool HasChanges
        {
            get { return _changed; }
        }

        /// <summary>
        /// Reads config.json and preferences.txt again into every control, throwing away what was
        /// changed on the page and not saved (Cancel).
        /// </summary>
        public void Refresh()
        {
            _refreshing = true;
            _storedFavouriteIds.Clear();
            _storedFavouriteIds.AddRange(_config.GetFavouriteMachines());
            _storedRecentIds.Clear();
            _storedRecentIds.AddRange(_config.GetRecentMachines());
            _favouriteIds.Clear();
            _favouriteIds.AddRange(_storedFavouriteIds);
            _recentIds.Clear();
            _recentIds.AddRange(_storedRecentIds);
            _removedExtraKeys.Clear();
            _forgetLastMachine = false;
            _forgetWindow = false;
            _clearInput = false;
            _clearDebug = false;
            _clearHelpShown = false;
            _storedHelpOff = _config.Global.HelpAtStartOff;
            _helpOff.IsChecked = _storedHelpOff;
            _grouping.SelectedIndex = System.Array.IndexOf(MachineList.Groupings, _config.GetMachineGrouping());

            ThemeManager prefs = ThemeManager.Instance;
            _demozooKey.Text = prefs.DemozooApiKey;
            _logFile.Text = prefs.LogFile;
            _natsServer.Text = prefs.NatsServer;
            _natsSubject.Text = prefs.NatsSubject;
            _memoryLimit.Value = prefs.MemoryLimitMegabytes;
            for (int i = 0; i < RetroCore.Hosting.Machines.Input.MouseTakes.Count; i++)
            {
                if (RetroCore.Hosting.Machines.Input.MouseTakes.At(i) == prefs.MouseTake) _mouseTake.SelectedIndex = i;
            }
            _refreshing = false;
            _changed = false;
            Show();
        }

        /// <summary>
        /// Stores what the page shows: config.json at once (each change saves the file), and the
        /// preferences.txt keys into the theme manager, which the caller writes to the file.
        /// </summary>
        /// <returns>True when the memory limit changed, which is used only from the next launch.</returns>
        public bool Save()
        {
            if (_forgetLastMachine) _config.ClearLastMachine();

            // Favourites: take off those removed, then add the new ones in page order.
            for (int i = 0; i < _storedFavouriteIds.Count; i++)
            {
                if (!_favouriteIds.Contains(_storedFavouriteIds[i])) _config.RemoveFavouriteMachine(_storedFavouriteIds[i]);
            }
            for (int i = 0; i < _favouriteIds.Count; i++)
            {
                if (!_storedFavouriteIds.Contains(_favouriteIds[i])) _config.AddFavouriteMachine(_favouriteIds[i]);
            }

            // Recent: the page can only take machines away.
            if (_recentIds.Count == 0 && _storedRecentIds.Count > 0)
            {
                _config.ClearRecentMachines();
            }
            else
            {
                for (int i = 0; i < _storedRecentIds.Count; i++)
                {
                    if (!_recentIds.Contains(_storedRecentIds[i])) _config.RemoveRecentMachine(_storedRecentIds[i]);
                }
            }

            int grouping = _grouping.SelectedIndex;
            if (grouping >= 0 && MachineList.Groupings[grouping] != _config.GetMachineGrouping())
            {
                _config.SetMachineGrouping(MachineList.Groupings[grouping]);
            }

            // Only a tick changed here is stored, so that one set in the help window meanwhile stays.
            bool helpOff = _helpOff.IsChecked == true;
            if (helpOff != _storedHelpOff) _config.SetHelpAtStartOff(helpOff);
            _storedHelpOff = helpOff;
            if (_clearHelpShown) _config.ClearHelpShown();
            _clearHelpShown = false;

            if (_forgetWindow) _config.ForgetWindow();
            if (_clearInput) _config.ClearGlobalJoysticks();
            if (_clearDebug) _config.ClearLegacyDebug();
            for (int i = 0; i < _removedExtraKeys.Count; i++) _config.RemoveUnknownSetting(_removedExtraKeys[i]);

            ThemeManager prefs = ThemeManager.Instance;
            prefs.DemozooApiKey = (_demozooKey.Text ?? string.Empty).Trim();
            prefs.LogFile = (_logFile.Text ?? string.Empty).Trim();
            prefs.NatsServer = (_natsServer.Text ?? string.Empty).Trim();
            prefs.NatsSubject = (_natsSubject.Text ?? string.Empty).Trim();
            if (_mouseTake.SelectedIndex >= 0) prefs.MouseTake = RetroCore.Hosting.Machines.Input.MouseTakes.At(_mouseTake.SelectedIndex);
            bool limitChanged = false;
            if (_memoryLimit.Value.HasValue && (int)_memoryLimit.Value.Value != prefs.MemoryLimitMegabytes)
            {
                prefs.MemoryLimitMegabytes = (int)_memoryLimit.Value.Value;
                limitChanged = true;
            }

            _changed = false;
            return limitChanged;
        }

        /// <summary>Shows the page's state (stored, with the changes not yet saved) in the controls.</summary>
        private void Show()
        {
            GlobalConfig global = _config.Global;

            _lastMachine.Text = _forgetLastMachine || string.IsNullOrEmpty(global.LastMachineId) ? "None." : NameOf(global.LastMachineId!);

            FillMachines(_favourites, _favouriteIds);
            FillMachines(_recent, _recentIds);

            string[]? shown = _clearHelpShown ? null : global.HelpShownMachineIds;
            StringBuilder shownNames = new StringBuilder();
            for (int i = 0; shown != null && i < shown.Length; i++)
            {
                shownNames.Append(i == 0 ? "Shown for: " : ", ").Append(NameOf(shown[i]));
            }
            _helpShown.Text = shownNames.Length == 0 ? "Not shown for any machine yet." : shownNames.Append('.').ToString();

            WindowConfig? window = _forgetWindow ? null : global.Window;
            _window.Text = window == null || !window.Width.HasValue
                ? "None saved."
                : string.Format(CultureInfo.InvariantCulture, "{0:0} x {1:0} at {2:0}, {3:0}{4}",
                    window.Width, window.Height ?? 0, window.X ?? 0, window.Y ?? 0, window.Maximized == true ? ", maximized" : string.Empty);
            if (window?.SidePanel != null)
            {
                _window.Text += string.Format(CultureInfo.InvariantCulture, " Side panel {0}, {1:0} wide.", window.SidePanel, window.SidePanelWidth ?? 0);
            }

            _display.Text = "Scaling: " + _config.GetDisplayScaling() + ". Smoothing: " + (_config.GetDisplaySmoothing() ? "on." : "off.");

            JoystickAssignment[]? pads = _clearInput ? null : global.Input?.Joysticks;
            if (pads == null || pads.Length == 0)
            {
                _input.Text = "None.";
            }
            else
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < pads.Length; i++)
                {
                    sb.Append(i == 0 ? string.Empty : "; ")
                        .Append("gamepad ").Append(pads[i].Controller.ToString(CultureInfo.InvariantCulture))
                        .Append(" on port ").Append(pads[i].Port.ToString(CultureInfo.InvariantCulture));
                }
                _input.Text = sb.ToString();
            }

            DebugConfig? debug = _clearDebug ? null : global.Debug;
            _debug.Text = debug == null
                ? "None."
                : "DAP server " + (debug.DapTcpEnabled == true ? "on" : "off")
                    + (debug.DapTcpPort.HasValue ? ", port " + debug.DapTcpPort.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + ".";

            _extra.Items.Clear();
            _extraKeys.Clear();
            if (global.Extra != null)
            {
                Dictionary<string, JsonElement>.Enumerator e = global.Extra.GetEnumerator();
                while (e.MoveNext())
                {
                    if (_removedExtraKeys.Contains(e.Current.Key)) continue;
                    _extraKeys.Add(e.Current.Key);
                    _extra.Items.Add(e.Current.Key + " = " + e.Current.Value.GetRawText());
                }
            }
        }

        /// <summary>Builds a framed section with a heading, a help line, a body and buttons.</summary>
        /// <param name="title">The heading.</param>
        /// <param name="help">The help line.</param>
        /// <param name="body">The control that shows the setting.</param>
        /// <param name="buttons">The row of buttons, or <c>null</c>.</param>
        /// <returns>The section.</returns>
        private static Border Section(string title, string help, Control body, Control? buttons)
        {
            StackPanel inner = new StackPanel { Spacing = 6 };
            inner.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = ThemeBrushes.Get("SectionHeader1Brush", Colors.Gold) });
            inner.Children.Add(new TextBlock { Text = help, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.SecondaryText });
            inner.Children.Add(body);
            if (buttons != null)
            {
                inner.Children.Add(buttons);
            }

            return new Border
            {
                Background = ThemeBrushes.SectionBackground,
                BorderBrush = ThemeBrushes.Border,
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(4),
                Padding = new Avalonia.Thickness(12, 10),
                Child = inner,
            };
        }

        /// <summary>A plain text line with a name.</summary>
        /// <param name="name">The control name.</param>
        /// <returns>The text block.</returns>
        private static TextBlock Text(string name)
        {
            return new TextBlock { Name = name, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.PrimaryText };
        }

        /// <summary>A short list with a name.</summary>
        /// <param name="name">The control name.</param>
        /// <returns>The list.</returns>
        private static ListBox List(string name)
        {
            return new ListBox { Name = name, MaxHeight = 140, MinHeight = 28, FontSize = 12 };
        }

        /// <summary>A button with a name and a click handler.</summary>
        /// <param name="name">The control name.</param>
        /// <param name="caption">The caption.</param>
        /// <param name="click">The click handler.</param>
        /// <returns>The button.</returns>
        private static Button Button(string name, string caption, System.EventHandler<RoutedEventArgs> click)
        {
            Button b = new Button { Name = name, Content = caption, Padding = new Avalonia.Thickness(12, 3) };
            b.Click += click;
            return b;
        }

        /// <summary>A row of controls.</summary>
        /// <param name="controls">The controls.</param>
        /// <returns>The row.</returns>
        private static StackPanel Buttons(params Control[] controls)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            for (int i = 0; i < controls.Length; i++)
            {
                row.Children.Add(controls[i]);
            }
            return row;
        }

        /// <summary>A labelled text field for one preferences.txt key, stored on Save.</summary>
        /// <param name="key">The key in preferences.txt.</param>
        /// <param name="label">The label.</param>
        /// <param name="value">The current value.</param>
        /// <param name="box">The field.</param>
        /// <returns>The row.</returns>
        private Grid PreferenceBox(string key, string label, string value, out TextBox box)
        {
            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
            TextBlock caption = new TextBlock { Text = label + ":", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrushes.SecondaryText };
            box = new TextBox { Name = PreferenceControlPrefix + key, Text = value, FontSize = 12, MinWidth = 220 };
            box.TextChanged += OnPreferenceTextChanged;
            Grid.SetColumn(box, 1);
            row.Children.Add(caption);
            row.Children.Add(box);
            return row;
        }

        /// <summary>The list label of a machine.</summary>
        /// <param name="entry">The machine.</param>
        /// <returns>"Name (id)".</returns>
        private static string Label(MachineCatalogueEntry entry)
        {
            return entry.DisplayName + " (" + entry.Id + ")";
        }

        /// <summary>The name of a machine id, or the id when the program does not have it.</summary>
        /// <param name="id">The machine id.</param>
        /// <returns>"Name (id)", or "id (not installed)".</returns>
        private string NameOf(string id)
        {
            for (int i = 0; i < _machines.Count; i++)
            {
                if (string.Equals(_machines[i].Id, id, System.StringComparison.OrdinalIgnoreCase))
                {
                    return Label(_machines[i]);
                }
            }
            return id + " (not installed)";
        }

        /// <summary>Fills a machine list from the ids behind it.</summary>
        /// <param name="list">The list.</param>
        /// <param name="ids">The ids to show.</param>
        private void FillMachines(ListBox list, List<string> ids)
        {
            list.Items.Clear();
            for (int i = 0; i < ids.Count; i++)
            {
                list.Items.Add(NameOf(ids[i]));
            }
        }

        /// <summary>Notes a change, shows it, and tells the owner.</summary>
        private void MarkChanged()
        {
            if (_refreshing) return;
            _changed = true;
            Show();
            Changed?.Invoke();
        }

        private void OnForgetLastMachine(object? sender, RoutedEventArgs e)
        {
            _forgetLastMachine = true;
            MarkChanged();
        }

        private void OnAddFavourite(object? sender, RoutedEventArgs e)
        {
            int index = _favouritePick.SelectedIndex;
            if (index >= 0 && index < _machines.Count && !Contains(_favouriteIds, _machines[index].Id))
            {
                _favouriteIds.Add(_machines[index].Id);
                MarkChanged();
            }
        }

        private void OnRemoveFavourite(object? sender, RoutedEventArgs e)
        {
            int index = _favourites.SelectedIndex;
            if (index >= 0 && index < _favouriteIds.Count)
            {
                _favouriteIds.RemoveAt(index);
                MarkChanged();
            }
        }

        private void OnRemoveRecent(object? sender, RoutedEventArgs e)
        {
            int index = _recent.SelectedIndex;
            if (index >= 0 && index < _recentIds.Count)
            {
                _recentIds.RemoveAt(index);
                MarkChanged();
            }
        }

        private void OnClearRecent(object? sender, RoutedEventArgs e)
        {
            _recentIds.Clear();
            MarkChanged();
        }

        private void OnGroupingChanged(object? sender, SelectionChangedEventArgs e)
        {
            MarkChanged();
        }

        private void OnHelpOffChanged(object? sender, RoutedEventArgs e)
        {
            MarkChanged();
        }

        private void OnClearHelpShown(object? sender, RoutedEventArgs e)
        {
            _clearHelpShown = true;
            MarkChanged();
        }

        private void OnForgetWindow(object? sender, RoutedEventArgs e)
        {
            _forgetWindow = true;
            MarkChanged();
        }

        private void OnClearInput(object? sender, RoutedEventArgs e)
        {
            _clearInput = true;
            MarkChanged();
        }

        private void OnClearDebug(object? sender, RoutedEventArgs e)
        {
            _clearDebug = true;
            MarkChanged();
        }

        private void OnRemoveExtra(object? sender, RoutedEventArgs e)
        {
            int index = _extra.SelectedIndex;
            if (index >= 0 && index < _extraKeys.Count)
            {
                _removedExtraKeys.Add(_extraKeys[index]);
                MarkChanged();
            }
        }

        private void OnPreferenceTextChanged(object? sender, TextChangedEventArgs e)
        {
            // Avalonia raises TextChanged later, from the dispatcher, so the one caused by Refresh
            // arrives after _refreshing is false again. A box that shows what is stored is no change;
            // without this every newly opened Settings tab said it had changes not saved.
            if (sender is TextBox box && string.Equals(box.Text ?? string.Empty, StoredTextOf(box), System.StringComparison.Ordinal)) return;
            MarkChanged();
        }

        /// <summary>The stored preferences.txt value one of the text boxes shows after Refresh.</summary>
        /// <param name="box">The box.</param>
        /// <returns>The stored text, or null for a box that is not one of them.</returns>
        private string? StoredTextOf(TextBox box)
        {
            ThemeManager prefs = ThemeManager.Instance;
            if (ReferenceEquals(box, _demozooKey)) return prefs.DemozooApiKey ?? string.Empty;
            if (ReferenceEquals(box, _logFile)) return prefs.LogFile ?? string.Empty;
            if (ReferenceEquals(box, _natsServer)) return prefs.NatsServer ?? string.Empty;
            if (ReferenceEquals(box, _natsSubject)) return prefs.NatsSubject ?? string.Empty;
            return null;
        }

        private void OnMouseTakeChanged(object? sender, SelectionChangedEventArgs e)
        {
            MarkChanged();
        }

        private void OnMemoryLimitChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        {
            MarkChanged();
        }

        /// <summary>Whether a list of machine ids holds an id, case not counted.</summary>
        /// <param name="ids">The ids.</param>
        /// <param name="id">The id.</param>
        /// <returns>True when it does.</returns>
        private static bool Contains(List<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, System.StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }
    }
}
