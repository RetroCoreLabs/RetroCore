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
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Machines.Base;
using RetroCore.Desktop.ViewModels;
using RetroFrame.Avalonia.Controls;
using ItemKind = RetroFrame.Avalonia.Themes.ItemKind;
using FrameThemes = RetroFrame.Avalonia.Themes.ThemeManager;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The part of the main window that fills RetroFrame's frame: the machine list in the side panel,
    /// the Settings tab, the bottom row, and the window's <c>ui.*</c> commands.
    /// </summary>
    /// <remarks>
    /// Which machines are listed, in what order and under which heading is decided by the shared
    /// <see cref="MachineList"/>; this file only draws it.
    /// </remarks>
    public partial class MainWindow : IShellWindow
    {
        /// <summary>The machine rows now in the side panel, to show which machine runs.</summary>
        private readonly List<SideNavItem> _machineRows = new List<SideNavItem>();

        /// <summary>The frame around everything in the window.</summary>
        private AppFrame _frame = null!;

        /// <summary>The side panel's machine list.</summary>
        private SideMenu _machineList = null!;

        /// <summary>The machine whose description is shown, or null.</summary>
        private volatile string? _chosenMachineId;

        /// <summary>The side panel's state word, kept for <c>ui.state</c> (read on any thread).</summary>
        private volatile string _sidePanelWord = "open";

        /// <summary>The open Settings tab, or null.</summary>
        private SettingsTabViewModel? _settingsTab;

        /// <summary>True while "Save changes before closing?" about the Settings tab is open.</summary>
        private bool _askingAboutSettings;

        /// <summary>Work for the UI thread.</summary>
        private delegate void UiWork();

        /// <summary>Gets whether a machine is attached and not powered off.</summary>
        private bool IsMachineRunning
        {
            get { return _host.Engine.CurrentMachine != null && !IsPoweredOff; }
        }

        /// <summary>Gets the running machine's name for a question.</summary>
        private string RunningMachineName
        {
            get { return _host.Session.CurrentEntry?.DisplayName ?? "the machine"; }
        }

        /// <summary>Gets the Settings tab while it is open, else null (for tests).</summary>
        public SettingsTabViewModel? SettingsTabForTests
        {
            get { return _settingsTab; }
        }

        /// <summary>
        /// Opens the Settings tab, or brings it to the front.
        /// </summary>
        /// <param name="section">The section to show, or empty for the one shown last.</param>
        public void OpenSettingsTab(string section)
        {
            if (_settingsTab == null)
            {
                SettingsTab tab = BuildSettings(out Views.SettingsPages pages);
                _settingsTab = new SettingsTabViewModel(tab, pages);
                _settingsTab.Closed += OnSettingsTabClosed;
                _settingsTab.Saved += OnSettingsSaved;
                _settingsTab.CloseAsked += OnSettingsCloseAsked;
                _vm.Docking.ShowSettingsTab(_settingsTab);
            }
            else
            {
                _vm.Docking.ShowSettingsTab(_settingsTab);
            }

            if (!string.IsNullOrEmpty(section))
            {
                _settingsTab.Settings.SelectedSection = section;
            }
        }

        /// <summary>
        /// Sets the side panel.
        /// </summary>
        /// <param name="state">"open", "narrow" or "hidden".</param>
        public void SetSidePanelState(string state)
        {
            _frame.SidePanelState = ParseSidePanel(state);
        }

        /// <summary>
        /// Starts a machine from the machine list, or brings it to the front when it already runs.
        /// </summary>
        /// <param name="machineId">The catalogue id.</param>
        public void StartFromMachineList(string machineId)
        {
            if (IsMachineRunning && string.Equals(_host.Session.CurrentEntry?.Id, machineId, StringComparison.OrdinalIgnoreCase))
            {
                _vm.Docking.BringDisplayToFront();
                _display.Focus();
                SetStatus(RunningMachineName + " is already running.");
                return;
            }

            SwitchMachine(machineId);
            _vm.Docking.BringDisplayToFront();
            ChooseMachine(machineId);
        }

        #region IShellWindow (the ui.* commands)

        /// <inheritdoc/>
        string? IShellWindow.SetSidePanel(string state)
        {
            OnUi(() => SetSidePanelState(state));
            return "ui: the side panel is " + state + ".";
        }

        /// <inheritdoc/>
        string? IShellWindow.CycleSidePanel()
        {
            OnUi(_frame.CycleSidePanel);
            return "ui: the side panel moved to its next state.";
        }

        /// <inheritdoc/>
        string? IShellWindow.SetGrouping(MachineListGrouping grouping)
        {
            OnUi(() => _config.SetMachineGrouping(grouping));
            return "ui: the machine list is grouped by " + MachineList.Label(grouping) + ".";
        }

        /// <inheritdoc/>
        string? IShellWindow.SelectMachine(string machineId)
        {
            OnUi(() => ChooseMachine(machineId));
            return "ui: " + machineId + " is chosen in the side panel.";
        }

        /// <inheritdoc/>
        string? IShellWindow.StartMachine(string machineId)
        {
            OnUi(() =>
            {
                // A command started it, perhaps over MCP: no help window comes up by itself.
                bool mayShow = MayShowHelpAtStart;
                MayShowHelpAtStart = false;
                try
                {
                    StartFromMachineList(machineId);
                }
                finally
                {
                    MayShowHelpAtStart = mayShow;
                }
            });
            return "ui: starting " + machineId + ", or bringing it to the front when it already runs.";
        }

        /// <inheritdoc/>
        string? IShellWindow.OpenSettings(string section)
        {
            OnUi(() => OpenSettingsTab(section));
            return "ui: the Settings tab opens" + (section.Length == 0 ? "." : " at " + section + ".");
        }

        /// <inheritdoc/>
        string? IShellWindow.SetTheme(string themeId)
        {
            bool follow = string.Equals(themeId, "follow", StringComparison.OrdinalIgnoreCase);
            string? id = follow ? FrameThemes.FollowWindowsId : FrameThemes.Instance.Find(themeId.Replace("-", string.Empty, StringComparison.Ordinal))?.Id;
            if (id == null) return null;
            OnUi(() => FrameThemes.Instance.Apply(id));
            return "ui: the theme is " + (follow ? "that of the operating system." : id + ".");
        }

        /// <inheritdoc/>
        string? IShellWindow.SetColouredIcons(bool coloured)
        {
            OnUi(() => FrameThemes.Instance.SetColouredIcons(coloured));
            return "ui: coloured icons are " + (coloured ? "on." : "off.");
        }

        /// <inheritdoc/>
        string? IShellWindow.SaveSettings()
        {
            OnUi(() =>
            {
                if (_settingsTab == null) OpenSettingsTab(string.Empty);
                _settingsTab!.Save();
            });
            return "ui: the Settings tab stores its changes (a problem shows in the tab; 'ui.state' tells whether it has changes left).";
        }

        /// <inheritdoc/>
        string? IShellWindow.CancelSettings()
        {
            OnUi(() => _settingsTab?.Cancel());
            return "ui: the Settings tab throws its changes away.";
        }

        /// <inheritdoc/>
        string? IShellWindow.SetFavourite(string machineId, bool favourite)
        {
            OnUi(() => SetFavourite(machineId, favourite));
            return "ui: " + machineId + (favourite ? " is a favourite." : " is no longer a favourite.");
        }

        /// <inheritdoc/>
        IReadOnlyList<string> IShellWindow.OpenDialogs()
        {
            // The ready list, never the windows themselves: see OpenQuestions.
            IReadOnlyList<OpenQuestion> open = OpenQuestions.All;
            List<string> lines = new List<string>(open.Count);
            for (int i = 0; i < open.Count; i++) lines.Add(open[i].Line);
            return lines;
        }

        /// <inheritdoc/>
        string? IShellWindow.PressDialog(string words, out bool pressed)
        {
            IReadOnlyList<OpenQuestion> open = OpenQuestions.All;
            if (open.Count == 0 || !open[open.Count - 1].HasButton(words))
            {
                pressed = false;
                return "ui: no such button.";
            }

            OpenQuestion newest = open[open.Count - 1];
            if (Dispatcher.UIThread.CheckAccess())
            {
                pressed = newest.Window.Press(words);
                return "ui: pressed '" + words + "'.";
            }

            // The press is left for the window's thread. It goes to this question only: another one
            // may have opened when the window gets to it.
            pressed = true;
            OnUi(() =>
            {
                if (OpenQuestions.IsOpen(newest) && !newest.Window.Press(words)) SetStatus("The button '" + words + "' cannot be pressed yet.");
            });
            return "ui: pressing '" + words + "'.";
        }

        /// <inheritdoc/>
        string? IShellWindow.BusActivity(BusActivityAction action, string value)
        {
            OnUi(() =>
            {
                if (action == BusActivityAction.Close)
                {
                    _busActivityWindow?.Close();
                    return;
                }
                OpenBusActivity();
                _busActivityWindow!.Carry(action, value);
            });
            return "ui: the bus activity window " + (action == BusActivityAction.Close ? "closes." : "is open; 'ui.state' tells what it shows.");
        }

        /// <inheritdoc/>
        string? IShellWindow.Debugger(DebuggerWindowAction action, string value)
        {
            OnUi(() =>
            {
                if (action == DebuggerWindowAction.Close)
                {
                    _debuggerWindow?.Close();
                    return;
                }

                // What one of these cannot do is said on the output, as the answer to the command is gone by then.
                OpenDebugger();
                _debuggerWindow!.Carry(action, value, problem => _host.Output.WriteError("ui: the debugger: " + problem));
            });
            return "ui: the debugger window " + (action == DebuggerWindowAction.Close ? "closes." : "is open; 'ui.state' tells what it shows.");
        }

        /// <inheritdoc/>
        string? IShellWindow.FilterBusLists(string filter, bool story)
        {
            OnUi(() =>
            {
                OpenBusActivity();
                if (story) _busActivityWindow!.SetStoryFilter(filter);
                else _busActivityWindow!.SetRecordsFilter(filter);
            });
            string what = story ? "transfers" : "records";
            return filter.Length > 0
                ? "ui: the bus activity window shows the " + what + " that fit; 'ui.state' tells how many, and why a filter was refused."
                : "ui: the bus activity window shows all " + what + ".";
        }

        /// <inheritdoc/>
        string? IShellWindow.ShowBusTransfers(BusTransferFilter filter, string find)
        {
            OnUi(() =>
            {
                OpenBusActivity();
                _busActivityWindow!.SetFilter(filter, find);
            });
            return "ui: the bus activity window shows the transfers asked for; 'ui.state' tells how many.";
        }

        /// <inheritdoc/>
        string? IShellWindow.IecBus(IecBusAction action, int number)
        {
            OnUi(() =>
            {
                if (action == IecBusAction.Close)
                {
                    _busActivityWindow?.Close();
                    return;
                }
                OpenIecBus();
                _busActivityWindow!.Carry(action, number);
            });
            return "ui: the bus activity window " + (action == IecBusAction.Close ? "closes." : "is open; 'ui.state' tells what it shows.");
        }

        /// <inheritdoc/>
        string? IShellWindow.ShowTransfers(BusTransferFilter filter)
        {
            OnUi(() =>
            {
                OpenIecBus();
                _busActivityWindow!.SetFilter(filter, string.Empty);
            });
            return "ui: the page of the IEC bus shows the transfers asked for; 'ui.state' tells how many.";
        }

        /// <inheritdoc/>
        IReadOnlyList<string> IShellWindow.State()
        {
            SettingsTabViewModel? settings = _settingsTab;
            return new[]
            {
                "side panel: " + _sidePanelWord,
                "chosen machine: " + (_chosenMachineId ?? "none"),
                "running machine: " + (_host.Session.CurrentEntry?.Id ?? "none"),
                "machine list grouped by: " + MachineList.Label(_config.GetMachineGrouping()),
                "theme: " + FrameThemes.Instance.CurrentId + " (showing " + Themes.ThemeManager.Instance.CurrentTheme.DisplayName + ")",
                "coloured icons: " + (FrameThemes.Instance.ColouredIcons ? "on" : "off"),
                "settings: " + (settings == null ? "closed" : settings.HasChanges ? "open, with changes not saved" : "open"),
                "MCP: " + _host.McpText,
                "debugger window: " + (_debuggerWindow?.StateText ?? "closed"),
                "bus activity window: " + (_busActivityWindow?.StateText ?? "closed"),
                "IEC bus page: " + (_busActivityWindow?.IecStateText ?? "closed"),
                "help window: " + (_machineHelpWindow?.StateText ?? "closed"),
                "command help window: " + (_commandHelpWindow?.StateText ?? "closed"),
                "licences window: " + (_licencesWindow?.StateText ?? "closed"),
            };
        }

        /// <inheritdoc/>
        IReadOnlyList<string> IShellWindow.Favourites() => _config.GetFavouriteMachines();

        /// <inheritdoc/>
        IReadOnlyList<string> IShellWindow.Recent() => _config.GetRecentMachines();

        /// <inheritdoc/>
        MachineListGrouping IShellWindow.Grouping() => _config.GetMachineGrouping();

        #endregion

        /// <summary>
        /// Runs work on the UI thread without waiting for it: a command may hold the machine lock the
        /// UI thread is waiting for.
        /// </summary>
        /// <param name="work">The work.</param>
        private static void OnUi(UiWork work)
        {
            if (Dispatcher.UIThread.CheckAccess()) work();
            else Dispatcher.UIThread.Post(() => work());
        }

        /// <summary>The frame's state for a state word.</summary>
        /// <param name="state">"open", "narrow" or "hidden".</param>
        /// <returns>The state; open for anything else.</returns>
        private static SidePanelState ParseSidePanel(string? state)
        {
            switch (state)
            {
                case "narrow": return SidePanelState.Narrow;
                case "hidden": return SidePanelState.Hidden;
                default: return SidePanelState.Open;
            }
        }

        /// <summary>Puts the side panel as it was when the program last closed.</summary>
        private void ApplySidePanel()
        {
            _frame = this.FindControl<AppFrame>("Frame")!;
            _frame.ErrorDismissed += (_, _) => _frame.ErrorMessage = null;
            _machineList = this.FindControl<SideMenu>("SidePanelMachines")!;

            // RetroFrame binds Ctrl+B on the window, and Avalonia runs key bindings before any key
            // handler, so the machine would never see the key. While a machine has the keyboard every
            // key is the machine's (house UI style guide, section 12); TryHandleSidePanelKey keeps the
            // shortcut for when none has it.
            _frame.CycleKeyEnabled = false;
            Hosting.Config.WindowConfig? window = _config.Global.Window;
            if (window == null) return;
            if (window.SidePanelWidth.HasValue) _frame.SidePanelWidth = window.SidePanelWidth.Value;
            _frame.SidePanelState = ParseSidePanel(window.SidePanel);
            _sidePanelWord = window.SidePanel ?? "open";
        }

        /// <summary>Fills the frame once the host and its machine catalogue exist.</summary>
        private void BuildFrame()
        {
            OpenQuestions.Watch();
            _host.ShellWindow.Window = this;
            _config.OnMachineListChanged += OnMachineListChanged;

            string[] labels = new string[MachineList.Groupings.Length];
            for (int i = 0; i < labels.Length; i++) labels[i] = MachineList.Label(MachineList.Groupings[i]);
            _machineList.Groupings = labels;
            _machineList.Grouping = MachineList.Label(_config.GetMachineGrouping());
            _machineList.PropertyChanged += OnMachineListPropertyChanged;
            _frame.PropertyChanged += OnFramePropertyChanged;

            // House UI guide section 3: the description part folds to one line with an arrow, its
            // upper edge can be dragged, and both are remembered. RetroFrame's SideMenu draws the fold
            // and the edge; RetroCore gives back what was saved and saves each change at once
            // (WindowConfig). One state for the whole list, not one per machine.
            Hosting.Config.WindowConfig? remembered = _config.Global.Window;
            _machineList.IsDescriptionFolded = remembered?.MachineDescriptionFolded ?? false;
            _machineList.DescriptionHeight = remembered?.MachineDescriptionHeight ?? double.NaN;
            _machineList.DescriptionLayoutChanged += OnMachineDescriptionLayoutChanged;

            BuildMachineRows();
            ChooseMachine(null);
            UpdateMcpText();
        }

        /// <summary>Lets go of the frame when the window closes.</summary>
        private void CloseFrame()
        {
            _config.SetSidePanel(SidePanelWord(_frame.ChosenSidePanelState), _frame.SidePanelWidth);
            _config.OnMachineListChanged -= OnMachineListChanged;
            if (ReferenceEquals(_host.ShellWindow.Window, this)) _host.ShellWindow.Window = null;
        }

        /// <summary>Moves the side panel on for Ctrl+B while no machine is there to have the key.</summary>
        /// <param name="e">The key event.</param>
        /// <returns>True when the key was taken.</returns>
        private bool TryHandleSidePanelKey(KeyEventArgs e)
        {
            if (e.Key != Key.B || e.KeyModifiers != KeyModifiers.Control || IsMachineRunning) return false;
            _frame.CycleSidePanel();
            e.Handled = true;
            return true;
        }

        /// <summary>
        /// Says whether the keyboard focus is in the side panel or in the Settings tab, whose keys are
        /// the app's and not the machine's.
        /// </summary>
        /// <returns>True when it is.</returns>
        private bool IsAppPartFocused()
        {
            Visual? focused = FocusManager?.GetFocusedElement() as Visual;
            if (focused == null) return false;
            return focused.FindAncestorOfType<SideMenu>(includeSelf: true) != null
                || focused.FindAncestorOfType<SettingsTab>(includeSelf: true) != null;
        }

        /// <summary>The word for a side panel state.</summary>
        /// <param name="state">The state.</param>
        /// <returns>"open", "narrow" or "hidden".</returns>
        private static string SidePanelWord(SidePanelState state)
        {
            return state == SidePanelState.Open ? "open" : state == SidePanelState.Narrow ? "narrow" : "hidden";
        }

        private void OnFramePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != AppFrame.SidePanelStateProperty) return;
            _sidePanelWord = SidePanelWord(_frame.ChosenSidePanelState);
            _config.SetSidePanel(_sidePanelWord, _frame.SidePanelWidth);
        }

        private void OnMachineListPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != SideMenu.GroupingProperty) return;
            if (MachineList.TryParse(_machineList.Grouping, out MachineListGrouping grouping) && grouping != _config.GetMachineGrouping())
            {
                _config.SetMachineGrouping(grouping);
            }
        }

        private void OnMachineListChanged()
        {
            OnUi(() =>
            {
                _machineList.Grouping = MachineList.Label(_config.GetMachineGrouping());
                BuildMachineRows();
                RefreshMachineMenu();
            });
        }

        /// <summary>Draws the machine list's rows anew.</summary>
        private void BuildMachineRows()
        {
            IReadOnlyList<MachineListRow> rows = MachineList.Build(
                _host.Catalogue.Entries, _config.GetFavouriteMachines(), _config.GetRecentMachines(), _config.GetMachineGrouping());

            _machineRows.Clear();
            StackPanel stack = new StackPanel();
            for (int i = 0; i < rows.Count; i++)
            {
                MachineListRow row = rows[i];
                switch (row.Kind)
                {
                    case MachineListRowKind.Section:
                        stack.Children.Add(new SideNavGroup { Text = row.Text, Picture = PictureOf(row.Text), CanFold = true });
                        break;
                    case MachineListRowKind.Group:
                        stack.Children.Add(new SideNavGroup { Text = row.Text, IsSubgroup = true });
                        break;
                    default:
                        string id = row.Entry!.Id;
                        SideNavItem item = new SideNavItem
                        {
                            Key = id,
                            Text = row.Text,
                            Kind = KindOf(MachineKinds.Of(row.Entry)),
                            Note = row.Entry.FilesPresent ? string.Empty : "files missing",
                            Indent = 1,

                            // One click chooses it and shows its description; a double click or
                            // Enter starts it (or brings it to the front when it already runs).
                            Command = new RelayCommand(() => ChooseMachine(id)),
                            StartCommand = new RelayCommand(() => StartFromMachineList(id)),
                            ContextMenu = MachineRowMenu(id),
                        };
                        _machineRows.Add(item);
                        stack.Children.Add(item);
                        break;
                }
            }

            _machineList.Rows = stack;
            ShowRunningMachine();
        }

        /// <summary>RetroFrame's item kind for a machine family; one to one, the names are the same.</summary>
        /// <param name="kind">The family, from the shared <see cref="MachineKinds"/>.</param>
        /// <returns>The item kind, which gives the row its icon and colour.</returns>
        private static ItemKind KindOf(MachineKind kind)
        {
            switch (kind)
            {
                case MachineKind.HomeComputer: return ItemKind.HomeComputer;
                case MachineKind.PersonalComputer: return ItemKind.PersonalComputer;
                case MachineKind.Mac: return ItemKind.Mac;
                case MachineKind.Workstation: return ItemKind.Workstation;
                case MachineKind.Minicomputer: return ItemKind.Minicomputer;
                case MachineKind.Mainframe: return ItemKind.Mainframe;
                case MachineKind.Terminal: return ItemKind.Terminal;
                case MachineKind.GamesConsole: return ItemKind.GamesConsole;
                default: return ItemKind.OtherMachine;
            }
        }

        /// <summary>
        /// The menu of a machine row (right click, the menu key, Shift+F10). Its items are made when
        /// it opens, so they fit what the machine does then.
        /// </summary>
        /// <param name="machineId">The machine.</param>
        /// <returns>The menu.</returns>
        private ContextMenu MachineRowMenu(string machineId)
        {
            ContextMenu menu = new ContextMenu();

            // Opening comes with a right click; ContextMenu.Open (the menu key and Shift+F10, in
            // RetroFrame) raises only Opened, measured in the headless test. Filling twice is harmless.
            menu.Opening += (sender, e) => FillMachineRowMenu(menu, machineId);
            menu.Opened += (sender, e) => FillMachineRowMenu(menu, machineId);
            return menu;
        }

        /// <summary>
        /// Fills a machine row's menu: Start (Show while it runs), the favourite star, Remove from
        /// recent, for the running machine its settings, and its help. One machine runs at a time in
        /// RetroCore, so there is no "start another".
        /// </summary>
        /// <param name="menu">The menu.</param>
        /// <param name="machineId">The machine.</param>
        private void FillMachineRowMenu(ContextMenu menu, string machineId)
        {
            bool runs = IsMachineRunning && string.Equals(_host.Session.CurrentEntry?.Id, machineId, StringComparison.OrdinalIgnoreCase);
            bool favourite = _config.IsFavouriteMachine(machineId);
            menu.Items.Clear();
            menu.Items.Add(new MenuItem { Name = "MachineMenuStart", Header = runs ? "Show" : "Start", Command = new RelayCommand(() => StartFromMachineList(machineId)) });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem
            {
                Name = "MachineMenuFavourite",
                Header = favourite ? "Remove from favourites" : "Add to favourites",
                Command = new RelayCommand(() => SetFavourite(machineId, !favourite)),
            });
            if (Contains(_config.GetRecentMachines(), machineId))
            {
                menu.Items.Add(new MenuItem { Name = "MachineMenuForgetRecent", Header = "Remove from recent", Command = new RelayCommand(() => _config.RemoveRecentMachine(machineId)) });
            }

            if (runs)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Name = "MachineMenuSettings", Header = "Machine settings…", Command = new RelayCommand(OpenMachineConfig) });
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Name = "MachineMenuHelp", Header = "Help for this machine…", Command = new RelayCommand(() => OpenHelpOf(machineId, null)) });
        }

        /// <summary>Whether a list of machine ids holds an id, case not counted.</summary>
        /// <param name="ids">The ids.</param>
        /// <param name="id">The id.</param>
        /// <returns>True when it does.</returns>
        private static bool Contains(string[] ids, string id)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>Stars a machine or takes its star away; the list is drawn again when the settings say they changed.</summary>
        /// <param name="machineId">The machine.</param>
        /// <param name="favourite">True to star it.</param>
        private void SetFavourite(string machineId, bool favourite)
        {
            if (favourite) _config.AddFavouriteMachine(machineId);
            else _config.RemoveFavouriteMachine(machineId);
        }

        /// <summary>The colour picture on a section name.</summary>
        /// <param name="section">The section.</param>
        /// <returns>The picture.</returns>
        private static string PictureOf(string section)
        {
            if (section == MachineList.FavouritesTitle) return "⭐";
            return section == MachineList.RecentTitle ? "🕑" : "🖥️";
        }

        /// <summary>Puts the status dot on the rows of the running machine.</summary>
        private void ShowRunningMachine()
        {
            string? running = _host.Session.CurrentEntry?.Id;
            bool off = IsPoweredOff;
            for (int i = 0; i < _machineRows.Count; i++)
            {
                bool isIt = running != null && string.Equals(_machineRows[i].Key, running, StringComparison.OrdinalIgnoreCase);
                _machineRows[i].Status = !isIt ? ItemStatus.None : off ? ItemStatus.Off : ItemStatus.On;
                _machineRows[i].StatusText = !isIt ? string.Empty : off ? "powered off" : "running";
            }

            // The Start button of the description says Show while that machine runs.
            ShowDescription();
        }

        /// <summary>Chooses a machine in the list and shows its description. Starts nothing.</summary>
        /// <param name="machineId">The catalogue id, or null for none.</param>
        private void ChooseMachine(string? machineId)
        {
            _chosenMachineId = machineId;
            _frame.SelectedNavKey = machineId;
            ShowDescription();
        }

        /// <summary>Shows the chosen machine's fields, description and Start button under the list.</summary>
        private void ShowDescription()
        {
            MachineCatalogueEntry? entry = _chosenMachineId == null ? null : _host.Catalogue.FindById(_chosenMachineId);
            if (entry == null)
            {
                _machineList.Description = null;
                _machineList.DescriptionTitle = null;
                _machineList.DescriptionActions = null;
                return;
            }

            // The fold arrow, the drag edge and remembering them are RetroFrame's SideMenu (set up in
            // BuildFrame); this gives the three pieces: the details, the name on the line that stays,
            // and Start at its right end.
            StackPanel text = new StackPanel { Name = "MachineDescriptionDetails", Spacing = 4 };
            AddField(text, "Brand", entry.Vendor);
            AddField(text, "CPU", entry.Family);
            AddField(text, "Screen", entry.ScreenWidth > 0 && entry.ScreenHeight > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0} x {1}", entry.ScreenWidth, entry.ScreenHeight)
                : string.Empty);
            AddField(text, "Files", entry.FilesPresent ? string.Empty : "Files missing");
            if (!string.IsNullOrWhiteSpace(entry.ShortDescription))
            {
                text.Children.Add(new TextBlock { Text = entry.ShortDescription, TextWrapping = TextWrapping.Wrap });
            }

            string id = entry.Id;
            bool runs = IsMachineRunning && string.Equals(_host.Session.CurrentEntry?.Id, id, StringComparison.OrdinalIgnoreCase);
            Button start = new Button
            {
                Name = "StartMachineButton",
                Content = runs ? "Show" : "Start",
                MinWidth = 0,
                Padding = new Thickness(8, 5),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Command = new RelayCommand(() => StartFromMachineList(id)),
            };
            start.Classes.Add("accent");

            Button help = new Button
            {
                Name = "MachineHelpButton",
                Content = "?",
                MinWidth = 0,
                Width = 24,
                Padding = new Thickness(0, 5),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Command = new RelayCommand(() => OpenHelpOf(id, null)),
            };
            ToolTip.SetTip(help, "Help for this machine");
            Avalonia.Automation.AutomationProperties.SetName(help, "Help for this machine");

            // Both are narrow, so the name beside them keeps its room: the panel is not wide.
            StackPanel actions = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
            actions.Children.Add(help);
            actions.Children.Add(start);

            TextBlock name = new TextBlock { Name = "MachineDescriptionName", Text = entry.DisplayName, TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            name.Classes.Add("section");

            _machineList.DescriptionTitle = name;
            _machineList.DescriptionActions = actions;
            _machineList.Description = text;
        }

        /// <summary>Saves the description part's fold and dragged height at once, as the user changed them.</summary>
        /// <param name="folded">True when folded to one line.</param>
        /// <param name="height">The dragged height of the details, or NaN when never dragged.</param>
        private void OnMachineDescriptionLayoutChanged(bool folded, double height)
        {
            _config.SetMachineDescription(folded, double.IsNaN(height) ? null : height);
        }

        /// <summary>Adds one "name: value" line to the description, unless the machine states nothing.</summary>
        /// <param name="into">The description.</param>
        /// <param name="name">The field.</param>
        /// <param name="value">The value.</param>
        private static void AddField(StackPanel into, string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            TextBlock line = new TextBlock { Text = name + ": " + value, TextWrapping = TextWrapping.Wrap };
            line.Classes.Add("secondary");
            into.Children.Add(line);
        }

        /// <summary>Shows the MCP server's port, or that it is off.</summary>
        private void UpdateMcpText()
        {
            string text = _host.McpText;
            if (_vm.McpText == text) return;
            _vm.McpText = text;
            _vm.IsMcpOn = !text.EndsWith("off", StringComparison.Ordinal);
        }

        /// <summary>
        /// Builds the Settings tab: RetroFrame's Appearance page, RetroCore's own pages, and About last.
        /// </summary>
        /// <param name="pages">The control the pages are made by; it is never shown.</param>
        /// <returns>The tab.</returns>
        /// <remarks>
        /// RetroCore's pages store nothing until the tab's Save button (Ronny, 2026-12-03); Cancel
        /// throws their changes away.
        /// </remarks>
        private SettingsTab BuildSettings(out Views.SettingsPages pages)
        {
            pages = new Views.SettingsPages();
            pages.TerminalColoursChanged = _host.ApplyTerminalColours;
            pages.UseDisplayConfig(_config, ApplyDisplayScaling);
            pages.UseGlobalConfig(_config, _host.Catalogue.Entries);

            SettingsTab tab = new SettingsTab { Name = "Settings", About = AboutFacts.Facts() };
            IReadOnlyList<SettingsSection> sections = pages.TakePages();
            for (int i = 0; i < sections.Count; i++)
            {
                tab.Sections.Add(sections[i]);
            }
            return tab;
        }

        private void OnSettingsSaved()
        {
            // The recent list feeds the Machine menu shortcuts.
            RefreshMachineMenu();
        }

        /// <summary>
        /// The Settings tab was closed with changes not saved: asks "Save changes before closing?"
        /// with RetroFrame's question [Save] [Don't save] [Cancel] (Ronny, 2026-12-03). The
        /// <c>ui.dialog.list</c> and <c>ui.dialog.press</c> commands read and answer it.
        /// </summary>
        /// <param name="tab">The tab.</param>
        private async void OnSettingsCloseAsked(SettingsTabViewModel tab)
        {
            // One question at a time: a second close while it is open asks nothing more.
            if (_askingAboutSettings) return;
            _askingAboutSettings = true;
            try
            {
                ExitAnswer answer = await Dialogs.AskSaveBeforeClosingAsync(this, "RetroCore", new[] { "Settings" });
                if (answer == ExitAnswer.Save) tab.SaveAndClose();
                else if (answer == ExitAnswer.DontSave) tab.ThrowAwayAndClose();
            }
            finally
            {
                _askingAboutSettings = false;
            }
        }

        /// <summary>
        /// Asks "Save changes before closing?" about the Settings tab while the program closes, then
        /// goes on closing, where the machine's own questions come next.
        /// </summary>
        private async void AskSettingsBeforeClosing()
        {
            SettingsTabViewModel? tab = _settingsTab;
            if (tab == null || _askingAboutSettings) return;
            _askingAboutSettings = true;
            ExitAnswer answer;
            try
            {
                answer = await Dialogs.AskSaveBeforeClosingAsync(this, "RetroCore", new[] { "Settings" });
            }
            finally
            {
                _askingAboutSettings = false;
            }

            if (answer == ExitAnswer.Cancel)
            {
                _exitRequested = false;
                return;
            }

            if (answer == ExitAnswer.Save)
            {
                // What could not be stored shows in the tab; the program stays open so it can be seen.
                string? problem = tab.Save();
                if (problem != null)
                {
                    _exitRequested = false;
                    SetStatus("Settings could not be saved: " + problem);
                    return;
                }
            }
            else
            {
                tab.Cancel();
            }

            // A close the user asked for, so the machine's questions are still asked (OnClosing).
            _exitRequested = true;
            Close();
        }

        private void OnSettingsTabClosed()
        {
            _settingsTab = null;
            RefreshMachineMenu();
        }
    }
}
