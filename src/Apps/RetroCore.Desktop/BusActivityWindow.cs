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
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Desktop.Controls;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// What goes over the buses of the running machine: a page for each bus, and one for all of them in order.
    /// </summary>
    /// <remarks>
    /// It only looks. Everything is read from the recorders the commands bus.* use, under the lock of the
    /// machine and never waiting long for it, so the machine runs the same with and without the window. What
    /// the user does here is a command (bus.trace, bus.stop, bus.mark, bus.save, bus.clear, machine.run); what
    /// the window shows is set with ui.bus.*.
    /// </remarks>
    public sealed class BusActivityWindow : Window
    {
        /// <summary>The name of the page of all buses.</summary>
        public const string AllKey = "all";

        private const int RefreshMilliseconds = 200;

        // The memory has far more accesses, and its store between two refreshes is small.
        private const int MemoryRefreshMilliseconds = 100;

        // How long a refresh waits for the machine: the next one comes soon and shows the same.
        private const int WaitMilliseconds = 20;
        private const int MostWaitMilliseconds = 250;

        private const string RunIcon = "M4,2.5 L13,8 L4,13.5 Z";

        private readonly EmulationEngine _engine;
        private readonly RunCommandLine _run;
        private readonly DispatcherTimer _timer;
        private readonly PageTabs _tabs;
        private readonly ErrorStrip _error = new ErrorStrip();
        private readonly Border _stopped;
        private readonly TextBlock _stoppedWords;
        private readonly TextBlock _nothing;
        private readonly TextBlock _status;
        private readonly TextBlock _answer;
        private readonly TextBlock _kept;
        private readonly TextBlock _running;
        private readonly Dictionary<string, IBusPage> _pages = new Dictionary<string, IBusPage>();
        private readonly List<DebugBusEntry> _buses = new List<DebugBusEntry>();
        private readonly List<string> _details = new List<string>();
        private readonly List<bool> _records = new List<bool>();
        private MachineBase? _machine;
        private string _stopReason = string.Empty;
        private string _lastBus = string.Empty;
        private MachineBase? _tabsMachine;
        private IBusPage? _pageRead;
        private int _misses;
        private bool _isRunning;
        private bool _refreshing;
        private bool _isFrozen;
        private bool _userChose;
        private bool _filling;
        private volatile string _state = "closed";
        private volatile string _iecState = "closed";

        /// <summary>Runs a command line.</summary>
        /// <param name="commandLine">The line.</param>
        /// <param name="answer">What it said.</param>
        /// <returns>False when it failed.</returns>
        public delegate bool RunCommandLine(string commandLine, out string answer);

        /// <summary>Makes the window.</summary>
        /// <param name="engine">The engine with the machine.</param>
        /// <param name="run">Runs the commands of the buttons.</param>
        public BusActivityWindow(EmulationEngine engine, RunCommandLine run)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            Title = "Bus Activity - RetroCore";
            Width = 1200;
            Height = 800;
            MinWidth = 800;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");

            _tabs = new PageTabs { PageMargin = new Thickness(12, 8, 12, 0) };
            _tabs.Selected += OnPageSelected;
            _nothing = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _nothing.HorizontalAlignment = HorizontalAlignment.Center;
            _nothing.TextWrapping = TextWrapping.Wrap;

            // Why the machine stands still, when a bus event stopped it.
            _stoppedWords = UiParts.Text(string.Empty);
            _stoppedWords.TextWrapping = TextWrapping.Wrap;
            _stoppedWords.TextTrimming = TextTrimming.None;
            Button show = new Button { Content = "Show the newest transfer" };
            ToolTip.SetTip(show, "Open what went over the bus when the machine stopped");
            show.Click += (_, _) => ShowNewest();
            Button goOn = UiParts.IconButton(RunIcon, "Go on", "Let the machine run on (F5, command machine.run)");
            goOn.Click += (_, _) => Do("machine.run");
            Grid stoppedRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            Control[] stoppedParts = { UiParts.Icon(LineIcons.InfoSign), _stoppedWords, show, goOn };
            for (int i = 0; i < stoppedParts.Length; i++)
            {
                Grid.SetColumn(stoppedParts[i], i);
                stoppedRow.Children.Add(stoppedParts[i]);
            }
            _stopped = new Border { Child = stoppedRow, IsVisible = false, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8), Margin = new Thickness(12, 8, 12, 0) };
            UiParts.Themed(_stopped, Border.BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(_stopped, Border.BorderBrushProperty, "AccentBrush");
            _error.Margin = new Thickness(12, 8, 12, 0);

            _status = UiParts.Text(string.Empty);
            _answer = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _kept = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _running = UiParts.Text(string.Empty, "SecondaryTextBrush");
            Grid statusRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 16, Height = 20, Margin = new Thickness(12, 6, 12, 6) };
            Control[] statusParts = { _status, _answer, _kept, _running };
            for (int i = 0; i < statusParts.Length; i++)
            {
                Grid.SetColumn(statusParts[i], i);
                statusRow.Children.Add(statusParts[i]);
            }

            Grid middle = new Grid();
            middle.Children.Add(_tabs);
            middle.Children.Add(_nothing);
            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
            Control[] parts = { _error, _stopped, middle, statusRow };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], i);
                root.Children.Add(parts[i]);
            }
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += (_, _) => RefreshNow();
            Opened += (_, _) => { _state = "open"; RefreshNow(); _timer.Start(); };
            Closed += (_, _) =>
            {
                _timer.Stop();
                LeaveMemory(string.Empty);
                _state = "closed";
                _iecState = "closed";
            };
            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        }

        /// <summary>Gets what the window shows, for the command ui.state.</summary>
        public string StateText => _state;

        /// <summary>Gets what the page of the serial bus shows, for the command ui.state.</summary>
        public string IecStateText => _iecState;

        /// <summary>Gets the ids of the pages in order, the page of all buses last.</summary>
        public IReadOnlyList<string> PageIds => _tabs.Keys;

        /// <summary>Gets the id of the page in front.</summary>
        public string SelectedId => _tabs.SelectedKey ?? string.Empty;

        /// <summary>Gets the page in front; null without a machine.</summary>
        public IBusPage? Page => PageOf(SelectedId);

        /// <summary>Gets what the red strip says; empty when it is not there.</summary>
        public string ErrorText => _error.Text;

        /// <summary>Gets why the machine stands still; empty when no bus event stopped it.</summary>
        public string StoppedText => _stopped.IsVisible ? _stoppedWords.Text ?? string.Empty : string.Empty;

        /// <summary>Gets the left words of the bottom row.</summary>
        public string StatusText => _status.Text ?? string.Empty;

        /// <summary>Gets what stands in the window when there is no page.</summary>
        public string NothingText => _nothing.IsVisible ? _nothing.Text ?? string.Empty : string.Empty;

        /// <summary>Gets or sets whether the pages stand still while the machine and the recording go on.</summary>
        public bool IsFrozen
        {
            get => _isFrozen;
            set
            {
                _isFrozen = value;
                RefreshNow();
            }
        }

        /// <summary>Gives a page.</summary>
        /// <param name="id">The id of its bus, or <see cref="AllKey"/>.</param>
        /// <returns>The page; null when there is none.</returns>
        public IBusPage? PageOf(string id) => _pages.TryGetValue(id, out IBusPage? page) ? page : null;

        /// <summary>Brings a page to the front.</summary>
        /// <param name="bus">The name or the id of the bus, or <see cref="AllKey"/>.</param>
        /// <returns>False when the machine has no such bus.</returns>
        public bool SelectBus(string bus)
        {
            RefreshNow();
            string id = BusDebugRegistry.IdOf(bus.Trim());
            if (!_pages.ContainsKey(id)) return false;
            _userChose = true;
            _tabs.Show(id);
            RefreshNow();
            return true;
        }

        /// <summary>Brings the page of the serial bus to the front.</summary>
        /// <returns>False when the machine has none.</returns>
        public bool SelectIec()
        {
            RefreshNow();
            for (int i = 0; i < _buses.Count; i++)
            {
                if (_buses[i].Kind == BusKind.Iec) return SelectBus(_buses[i].Id);
            }
            return false;
        }

        /// <summary>Chooses which transfers the page in front shows.</summary>
        /// <param name="filter">The filter.</param>
        /// <param name="find">Words a line must hold; empty for all.</param>
        public void SetFilter(BusTransferFilter filter, string find)
        {
            BusStoryArea? lists = Page?.Lists;
            if (lists == null || lists.IsRecordsOnly)
            {
                _error.Show(lists == null ? "No machine is running, so there is nothing to choose from." : "The memory has no transfers to choose from. Choose another bus first.");
                return;
            }
            lists.Filter = filter;
            lists.Find = find;
            RefreshNow();
        }

        /// <summary>
        /// Shows the records of the page in front through a filter, in the filter words of its bus.
        /// </summary>
        /// <param name="text">The filter; empty to show every record.</param>
        /// <returns>False when no page is in front.</returns>
        public bool SetRecordsFilter(string text)
        {
            BusStoryArea? lists = Page?.Lists;
            if (lists == null)
            {
                _error.Show("No machine is running, so there is nothing to filter.");
                return false;
            }
            lists.ShowRecords = true;
            lists.RecordsFilter.Text = text;
            RefreshNow();
            return true;
        }

        /// <summary>
        /// Shows the story of the page in front through a filter, in the words for transfers
        /// (<see cref="BusTransferShown"/>).
        /// </summary>
        /// <param name="text">The filter; empty to show every transfer.</param>
        /// <returns>False when the page in front has no story: no machine, or the memory, which tells no transfers.</returns>
        public bool SetStoryFilter(string text)
        {
            BusStoryArea? lists = Page?.Lists;
            if (lists == null || lists.IsRecordsOnly)
            {
                _error.Show(lists == null ? "No machine is running, so there is nothing to filter." : "The memory tells no transfers, so it has no story. Choose another bus, or all buses.");
                return false;
            }
            lists.ShowRecords = false;
            lists.StoryFilter.Text = text;
            RefreshNow();
            return true;
        }

        /// <summary>Does what a command ui.bus.* asks.</summary>
        /// <param name="action">What to do; opening and closing are the owner's.</param>
        /// <param name="value">The bus, the number or the word.</param>
        public void Carry(BusActivityAction action, string value)
        {
            RefreshNow();
            BusStoryArea? lists = Page?.Lists;
            switch (action)
            {
                case BusActivityAction.Select:
                    if (!SelectBus(value)) _error.Show("This machine has no bus '" + value + "'.");
                    break;
                case BusActivityAction.ShowTimeline: SelectBus(AllKey); break;
                case BusActivityAction.ShowSelectedBus: if (_lastBus.Length > 0) SelectBus(_lastBus); break;
                case BusActivityAction.Freeze: IsFrozen = value == "on"; break;
                case BusActivityAction.NextProblem: NextProblem(); break;
                case BusActivityAction.ShowStory: if (lists != null) lists.ShowRecords = false; break;
                case BusActivityAction.ShowRecords: if (lists != null) lists.ShowRecords = true; break;
                case BusActivityAction.Transfer:
                    if (SelectedId == AllKey) _error.Show("A number belongs to one bus. Choose the bus first.");
                    else lists?.Choose(SelectedId, int.Parse(value, CultureInfo.InvariantCulture));
                    break;
                case BusActivityAction.Detail:
                    if (value == "off") lists?.CloseDetail();
                    else if (lists != null && Enum.TryParse(value, true, out BusDetailPart part)) lists.Detail.Part = part;
                    break;
                case BusActivityAction.Time: (Page as BusPage)?.MoveTime(value); break;
            }
            RefreshNow();
        }

        /// <summary>Does what a command ui.iec.* asks. The page of the serial bus is in front.</summary>
        /// <param name="action">What to do.</param>
        /// <param name="number">The transfer.</param>
        public void Carry(IecBusAction action, int number)
        {
            if (!(Page is BusPage page)) return;
            BusDetailPanel detail = page.Area.Detail;
            switch (action)
            {
                case IecBusAction.Choose: page.Area.Choose(SelectedId, number); break;
                case IecBusAction.ShowData:
                case IecBusAction.ShowCommands:
                    detail.BytesPanel.ShowCommands = action == IecBusAction.ShowCommands;
                    detail.Part = BusDetailPart.Bytes;
                    break;
                case IecBusAction.Earlier: detail.LinesPanel.Ask(-1); break;
                case IecBusAction.Later: detail.LinesPanel.Ask(1); break;
                case IecBusAction.ZoomIn: detail.LinesPanel.View.Zoom(2, 0); break;
                case IecBusAction.ZoomOut: detail.LinesPanel.View.Zoom(0.5, 0); break;
            }
            RefreshNow();
        }

        /// <summary>Goes to the next thing that went wrong on the page in front.</summary>
        public void NextProblem()
        {
            if (Page?.Lists?.NextProblem() == false) _answer.Text = "Nothing in the list went wrong.";
        }

        /// <summary>Opens the details of the transfer that came last on any bus.</summary>
        public void ShowNewest()
        {
            string bus = string.Empty;
            int id = 0;
            _engine.TryInvoke(
                () =>
                {
                    long newest = -1;
                    for (int i = 0; i < _buses.Count; i++)
                    {
                        IReadOnlyList<BusTransfer>? all = (_buses[i].Trace as IBusTransferSource)?.Transfers;
                        if (all == null || all.Count == 0 || all[all.Count - 1].LastRecord <= newest) continue;
                        newest = all[all.Count - 1].LastRecord;
                        bus = _buses[i].Id;
                        id = all[all.Count - 1].Id;
                    }
                },
                1000);
            if (id != 0 && SelectBus(bus)) Page!.Lists!.Choose(bus, id);
        }

        /// <summary>Runs a command and shows its answer: in the bottom row, or in the red strip when it failed.</summary>
        /// <param name="commandLine">The command.</param>
        public void Do(string commandLine) => ShowAnswer(_run(commandLine, out string answer), answer);

        /// <summary>Runs a command on any thread.</summary>
        /// <param name="commandLine">The command.</param>
        /// <param name="answer">What it said.</param>
        /// <returns>False when it failed.</returns>
        public bool Run(string commandLine, out string answer) => _run(commandLine, out answer);

        /// <summary>Shows what a command said.</summary>
        /// <param name="worked">Whether it worked.</param>
        /// <param name="answer">What it said.</param>
        public void ShowAnswer(bool worked, string answer)
        {
            if (worked)
            {
                _error.Clear();
                _answer.Text = answer.Trim().Replace('\n', ' ').Replace("\r", string.Empty);
                ToolTip.SetTip(_answer, _answer.Text);
            }
            else
            {
                _answer.Text = string.Empty;
                _error.Show(answer.Trim());
            }
            RefreshNow();
        }

        /// <summary>Reads the machine and draws.</summary>
        public void RefreshNow()
        {
            // Drawing sets fields, and a field that changes asks for a refresh.
            if (_refreshing) return;
            _refreshing = true;
            try
            {
                TimeSpan interval = TimeSpan.FromMilliseconds(Page is BusMemoryPage ? MemoryRefreshMilliseconds : RefreshMilliseconds);
                if (_timer.Interval != interval) _timer.Interval = interval;
                // One wait for all of it. The longer nothing was read, the longer the next wait: a machine that runs
                // as fast as it goes holds itself for long stretches, and the page would stay empty.
                int wait = Math.Min(MostWaitMilliseconds, WaitMilliseconds << Math.Min(_misses, 4));
                if (!_engine.TryInvoke(ReadAll, Page == null || !ReferenceEquals(Page, _pageRead) ? MostWaitMilliseconds : wait))
                {
                    _misses++;
                    return;
                }
                _misses = 0;
                FillTabs();
                IBusPage? page = Page;
                if (page != null && SelectedId != AllKey) _lastBus = SelectedId;
                // A page that came to the front only now.
                if (page != null && !ReferenceEquals(page, _pageRead) && !_engine.TryInvoke(ReadAll, MostWaitMilliseconds)) return;
                if (page != null) page.Draw();
                Draw(page);
            }
            finally
            {
                _refreshing = false;
            }
        }

        // ── Reading, under the engine's lock ──

        private void ReadAll()
        {
            ReadBuses();
            IBusPage? page = Page;
            if (page == null || _machine == null || !HasTabsOfItsBuses()) return;
            page.Read(_machine, _buses, _isRunning);
            _pageRead = page;
        }

        private bool HasTabsOfItsBuses()
        {
            // Another machine with the same buses starts with pages of its own: nothing of the one before stays.
            bool same = ReferenceEquals(_machine, _tabsMachine) && _tabs.Keys.Count == (_buses.Count == 0 ? 0 : _buses.Count + 1);
            for (int i = 0; same && i < _buses.Count; i++) same = _tabs.Keys[i] == _buses[i].Id;
            return same;
        }

        private void ReadBuses()
        {
            MachineBase? machine = _engine.CurrentMachine;
            _machine = machine;
            _isRunning = _engine.AutoRun;
            _buses.Clear();
            _details.Clear();
            _records.Clear();
            _stopReason = string.Empty;
            if (machine == null) return;
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? trace = buses[i].Trace;
                bool on = trace != null && trace.IsTracing;
                _buses.Add(buses[i]);
                _records.Add(on);
                _details.Add(trace == null ? "no recorder yet" : on ? "recording" : trace.Recorder.Count > 0 ? "off, " + trace.Recorder.Count.ToString("N0", CultureInfo.InvariantCulture) + " kept" : "not recording");
            }
            _stopReason = machine.DebugBuses.Stops.Reason;
        }

        // ── Drawing ──

        // A tab for each bus. They are made anew only when the machine has other buses than before.
        private void FillTabs()
        {
            if (!HasTabsOfItsBuses())
            {
                string was = SelectedId;
                _filling = true;
                LeaveMemory(string.Empty);
                while (_tabs.Keys.Count > 0) _tabs.Close(_tabs.Keys[_tabs.Keys.Count - 1]);
                _pages.Clear();
                _pageRead = null;
                _tabsMachine = _machine;
                for (int i = 0; i < _buses.Count; i++)
                {
                    DebugBusEntry bus = _buses[i];
                    IBusPage page = bus.Kind == BusKind.Memory || !(bus.Trace is IBusTransferSource) ? new BusMemoryPage(this, _engine, bus) : new BusPage(this, _engine, bus);
                    AddTab(bus.Id, bus.Name, page, IconOf(bus.Kind));
                }
                if (_buses.Count > 0)
                {
                    AddTab(AllKey, "All buses", new BusAllPage(this, _engine), LineIcons.Lines);
                    _tabs.SetDetail(AllKey, "one story, in order");
                }
                _filling = false;
                if (_userChose && _pages.ContainsKey(was)) _tabs.Show(was);
                else ShowFirst();
            }
            else if (!_userChose && _buses.Count > 0)
            {
                ShowFirst();
            }
            for (int i = 0; i < _buses.Count; i++)
            {
                _tabs.SetDetail(_buses[i].Id, _details[i]);
                _tabs.SetStatus(_buses[i].Id, _records[i] ? ItemStatus.On : ItemStatus.Off);
            }
        }

        // Until the user chooses, the first bus that records is in front; else the first beside the memory.
        private void ShowFirst()
        {
            int best = -1;
            for (int i = 0; i < _buses.Count; i++)
            {
                bool memory = _buses[i].Kind == BusKind.Memory;
                if (best < 0 || (_records[i] && !memory && !_records[best]) || (!memory && !_records[best] && _buses[best].Kind == BusKind.Memory)) best = i;
            }
            if (best < 0 || _tabs.SelectedKey == _buses[best].Id) return;
            _filling = true;
            _tabs.Show(_buses[best].Id);
            _filling = false;
            LeaveMemory(_buses[best].Id);
        }

        private void AddTab(string id, string title, IBusPage page, string icon)
        {
            _pages.Add(id, page);
            _tabs.Open(id, title, page, pinned: false, userCanClose: false);
            _tabs.SetIcon(id, UiParts.Icon(icon));
        }

        private static string IconOf(BusKind kind)
        {
            switch (kind)
            {
                case BusKind.Memory: return LineIcons.Chip;
                case BusKind.Iec: return LineIcons.Floppy;
                case BusKind.Scsi: return LineIcons.HardDisk;
                case BusKind.Ata: return LineIcons.HardDisk;
                case BusKind.Econet: return LineIcons.Network;
                default: return LineIcons.Modules;
            }
        }

        private void Draw(IBusPage? page)
        {
            _nothing.IsVisible = _pages.Count == 0;
            _nothing.Text = _machine == null ? "No machine is running. Start one, and its buses show here." : "This machine tells of no bus.";
            _stopped.IsVisible = _stopReason.Length > 0;
            _stoppedWords.Text = _stopReason.Length > 0 ? "The machine stands still: " + _stopReason : string.Empty;
            _status.Text = page?.StatusText() ?? string.Empty;
            _kept.Text = page?.KeptText() ?? string.Empty;
            _running.Text = _machine == null ? string.Empty : _isRunning ? "Machine running" : "Machine stands still";
            _state = "open, " + (page == null ? "no bus" : "page: " + SelectedId + Describe(page)) + (_isFrozen ? ", frozen" : string.Empty)
                + (_error.Text.Length > 0 ? ", ERROR: " + _error.Text : string.Empty);
            string iec = "closed";
            for (int i = 0; i < _buses.Count; i++)
            {
                if (_buses[i].Kind == BusKind.Iec && PageOf(_buses[i].Id) is BusPage serial) iec = "open" + Describe(serial);
            }
            _iecState = iec;
        }

        private static string Describe(IBusPage page)
        {
            BusStoryArea? lists = page.Lists;
            if (lists == null) return ", " + page.StatusText();
            BusTransferFilter filter = lists.Filter;
            return ", " + page.StatusText() + ", " + (lists.ShowRecords ? "records" : "story") + ", " + (lists.ShowRecords ? lists.Records.Count : lists.Story.Count).ToString(CultureInfo.InvariantCulture)
                + " lines, chosen: " + (lists.Chosen == 0 ? "none" : lists.Chosen.ToString(CultureInfo.InvariantCulture)) + (lists.FollowsNewest ? " (follows the newest)" : string.Empty)
                + (lists.IsDetailOpen ? ", detail: " + lists.Detail.Part.ToString().ToLowerInvariant() : string.Empty)
                + ", device: " + (filter.Device < 0 ? "all" : filter.Device.ToString(CultureInfo.InvariantCulture))
                + ", channel: " + (filter.Channel < 0 ? "all" : filter.Channel.ToString(CultureInfo.InvariantCulture))
                + (filter.ErrorsOnly ? ", errors only" : string.Empty) + ", bytes: " + (lists.Detail.BytesPanel.ShowCommands ? "commands" : "data")
                + (lists.Find.Length > 0 ? ", find: " + lists.Find : string.Empty)
                + (lists.StoryFilter.Text.Length > 0 ? ", story filter: " + lists.StoryFilter.Text : string.Empty)
                + (lists.StoryFilter.ErrorText.Length > 0 ? ", STORY FILTER REFUSED: " + lists.StoryFilter.ErrorText : string.Empty)
                + (lists.RecordsFilter.Text.Length > 0 ? ", records filter: " + lists.RecordsFilter.Text : string.Empty)
                + (lists.RecordsFilter.ErrorText.Length > 0 ? ", FILTER REFUSED: " + lists.RecordsFilter.ErrorText : string.Empty);
        }

        // ── What the user does ──

        private void OnPageSelected(string? key)
        {
            if (_filling) return;
            _userChose = true;
            LeaveMemory(key ?? string.Empty);
            RefreshNow();
        }

        // The memory is watched only while its page is in front.
        private void LeaveMemory(string front)
        {
            for (int i = 0; i < _tabs.Keys.Count; i++)
            {
                if (_tabs.Keys[i] != front && PageOf(_tabs.Keys[i]) is BusMemoryPage memory) memory.Leave();
            }
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            BusStoryArea? lists = Page?.Lists;
            switch (e.Key)
            {
                case Key.Escape when lists != null && lists.IsDetailOpen: lists.CloseDetail(); break;
                case Key.F8: NextProblem(); break;
                case Key.F5: Do("machine.run"); break;
                case Key.Pause: IsFrozen = !IsFrozen; break;
                case Key.F when e.KeyModifiers == KeyModifiers.Control && lists != null: lists.FocusFind(); break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
