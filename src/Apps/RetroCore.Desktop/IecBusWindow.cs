//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Commands.Abstractions;
using RetroCore.Desktop.Controls;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The serial bus of a Commodore machine as people think of it: which device did what, how it went,
    /// and for the chosen transfer its steps, the lines and the bytes.
    /// </summary>
    /// <remarks>
    /// <para>What is shown is read from the bus's trace, the same one the <c>bus.*</c> commands read.
    /// Each button runs the command of the same meaning (<c>bus.trace</c>, <c>bus.stop</c>,
    /// <c>bus.mark</c>, <c>bus.save</c>, <c>bus.clear</c>), so the window can do nothing a script
    /// cannot do.</para>
    /// <para>The machine is read under the engine's lock a few times a second, and what is read is
    /// copied; everything is drawn without the lock.</para>
    /// </remarks>
    public sealed class IecBusWindow : Window
    {
        private const int RefreshMilliseconds = 200;

        // How long a refresh waits for the machine: the next one comes soon and shows the same.
        private const int WaitMilliseconds = 20;

        private const string StopIcon = "M5,1.5 L11,1.5 L14.5,5 L14.5,11 L11,14.5 L5,14.5 L1.5,11 L1.5,5 Z M8,4.5 L8,9 M8,11 L8,11.5";
        private const string MarkIcon = "M3.5,14.5 L3.5,2 L12,2 L10,5 L12,8 L3.5,8";
        private const string SaveIcon = "M8,2 L8,10 M4.5,7 L8,10.5 L11.5,7 M2,13.5 L14,13.5";
        private const string RunIcon = "M4,2.5 L13,8 L4,13.5 Z";

        private readonly EmulationEngine _engine;
        private readonly RunCommandLine _run;
        private readonly DispatcherTimer _timer;
        private readonly BusMemberColours _colours = new BusMemberColours();

        private readonly Button _record;
        private readonly Ellipse _recordSign;
        private readonly TextBlock _recordWords;
        private readonly Button[] _needBus;
        private readonly ErrorStrip _error = new ErrorStrip();
        private readonly Border _stopped;
        private readonly TextBlock _stoppedWords;
        private readonly ComboBox _device;
        private readonly ComboBox _channel;
        private readonly CheckBox _errorsOnly;
        private readonly CheckBox _follow;
        private readonly IecDeviceCardsPanel _cards;
        private readonly BusTransferList _list;
        private readonly BusLinesPanel _lines;
        private readonly BusBytesPanel _bytes;
        private readonly TextBlock _status;
        private readonly TextBlock _answer;
        private readonly TextBlock _running;

        // What was read from the machine at the last refresh.
        private readonly List<BusTransferRow> _rows = new List<BusTransferRow>();
        private readonly List<IecDeviceCard> _cardData = new List<IecDeviceCard>();
        private readonly List<int> _deviceChoices = new List<int>();
        private readonly List<KeyValuePair<int, string>> _stops = new List<KeyValuePair<int, string>>();
        private IBusTraceSource? _trace;
        private string _busId = string.Empty;
        private bool _isTracing;
        private string _counts = string.Empty;
        private string _stopReason = string.Empty;
        private double _clockHz;

        // What the user chose.
        private BusTransferFilter _filter = BusTransferFilter.None;
        private int _chosen;
        private bool _syncing;

        // What the lower half shows, and whether it must be read again.
        private BusTransferRow? _shownRow;
        private int _firstChange;
        private int _wantedChange;
        private bool _readAgain;
        private string _state = "closed";

        /// <summary>Runs a command line of the program.</summary>
        /// <param name="commandLine">The command line.</param>
        /// <param name="answer">What it printed, or why it failed.</param>
        /// <returns>False when it failed.</returns>
        public delegate bool RunCommandLine(string commandLine, out string answer);

        /// <summary>Builds the window.</summary>
        /// <param name="engine">The engine that runs the machine.</param>
        /// <param name="run">Runs the commands of the buttons.</param>
        public IecBusWindow(EmulationEngine engine, RunCommandLine run)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _run = run ?? throw new ArgumentNullException(nameof(run));

            Title = "IEC Bus - RetroCore";
            Width = 1280;
            Height = 860;
            MinWidth = 1080;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");

            // The top row: what can be done.
            _recordSign = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1.5 };
            UiParts.Themed(_recordSign, Shape.StrokeProperty, "RecordIndicatorBrush");
            _recordWords = UiParts.Text("Record");
            StackPanel recordContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            recordContent.Children.Add(_recordSign);
            recordContent.Children.Add(_recordWords);
            _record = new Button { Content = recordContent };
            ToolTip.SetTip(_record, "Record what goes over the bus, or stop recording (command bus.trace)");
            _record.Click += (_, _) => Do("bus.trace " + (_isTracing ? "off " : "on ") + _busId);

            Button stop = UiParts.IconButton(StopIcon, "Stop at\u2026", "Stop the machine when something happens on the bus (command bus.stop)");
            Flyout stopFlyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            stopFlyout.Opening += (_, _) => stopFlyout.Content = StopChoices(stopFlyout);
            stop.Flyout = stopFlyout;
            Button mark = UiParts.IconButton(MarkIcon, "Mark\u2026", "Put a mark with a text in the recording (command bus.mark)");
            Flyout markFlyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            markFlyout.Opening += (_, _) => markFlyout.Content = AskText("Text of the mark", "Mark", text => Do("bus.mark " + CommandLineText.OneLine(text)), markFlyout);
            mark.Flyout = markFlyout;
            Button save = UiParts.IconButton(SaveIcon, "Save\u2026", "Save the recording to a file (command bus.save)");
            save.Flyout = SaveChoices();
            Button clear = UiParts.IconButton(LineIcons.Bin, "Clear", "Forget what was recorded (command bus.clear)");
            clear.Click += OnClear;
            _needBus = new[] { _record, stop, mark, save, clear };

            _device = new ComboBox { MinWidth = 136, VerticalAlignment = VerticalAlignment.Center };
            _device.SelectionChanged += OnFilterChanged;
            _channel = new ComboBox { MinWidth = 136, VerticalAlignment = VerticalAlignment.Center };
            _channel.Items.Add("all channels");
            for (int i = 0; i < 16; i++)
            {
                _channel.Items.Add("channel " + i.ToString(CultureInfo.InvariantCulture));
            }
            _channel.SelectedIndex = 0;
            _channel.SelectionChanged += OnFilterChanged;
            _errorsOnly = new CheckBox { Content = "errors only", VerticalAlignment = VerticalAlignment.Center };
            _errorsOnly.IsCheckedChanged += OnFilterChanged;

            WrapPanel bar = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
            for (int i = 0; i < _needBus.Length; i++)
            {
                bar.Children.Add(_needBus[i]);
            }
            bar.Children.Add(new Border { Child = UiParts.Text("Show:"), Margin = new Thickness(16, 0, 0, 0) });
            bar.Children.Add(_device);
            bar.Children.Add(_channel);
            bar.Children.Add(_errorsOnly);

            // Why the machine stands still, when a bus event stopped it.
            _stoppedWords = UiParts.Text(string.Empty);
            _stoppedWords.TextWrapping = TextWrapping.Wrap;
            Button goOn = UiParts.IconButton(RunIcon, "Go on", "Let the machine run on (command machine.run)");
            goOn.Click += (_, _) => Do("machine.run");
            Grid stoppedRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(_stoppedWords, 1);
            Grid.SetColumn(goOn, 2);
            stoppedRow.Children.Add(UiParts.Icon(StopIcon));
            stoppedRow.Children.Add(_stoppedWords);
            stoppedRow.Children.Add(goOn);
            _stopped = new Border { Child = stoppedRow, IsVisible = false, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8) };
            UiParts.Themed(_stopped, Border.BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(_stopped, Border.BorderBrushProperty, "AccentBrush");

            // The middle: the devices, and the transfers.
            _cards = new IecDeviceCardsPanel(_colours);
            Grid left = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
            Grid.SetRow(_cards, 1);
            left.Children.Add(UiParts.Text("On the bus", bold: true));
            left.Children.Add(_cards);

            _list = new BusTransferList(_colours);
            _list.Chosen += OnChosen;
            _list.OlderWanted += RefreshNow;
            _follow = new CheckBox { Content = "follow the newest", IsChecked = true, HorizontalAlignment = HorizontalAlignment.Right };
            ToolTip.SetTip(_follow, "Choose each new transfer as it comes. Choosing one in the list switches this off.");
            _follow.IsCheckedChanged += OnFilterChanged;
            Grid listHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 28 };
            Grid.SetColumn(_follow, 1);
            listHead.Children.Add(UiParts.Text("Transfers", bold: true));
            listHead.Children.Add(_follow);
            Grid listGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
            Grid.SetRow(_list, 1);
            listGrid.Children.Add(listHead);
            listGrid.Children.Add(_list);
            Grid middle = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*"), ColumnSpacing = 12 };
            Control transfers = UiParts.Panel(listGrid);
            Grid.SetColumn(transfers, 1);
            middle.Children.Add(left);
            middle.Children.Add(transfers);

            // Below: the chosen transfer.
            _lines = new BusLinesPanel(_colours);
            _lines.PartWanted += first => { _wantedChange = first; _readAgain = true; RefreshNow(); };
            _bytes = new BusBytesPanel();
            _bytes.Switched += () => { _readAgain = true; RefreshNow(); };
            Grid bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,512") };
            Control linesCard = UiParts.Panel(_lines);
            Control bytesCard = UiParts.Panel(_bytes);
            GridSplitter between = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(between, 1);
            Grid.SetColumn(bytesCard, 2);
            bottom.Children.Add(linesCard);
            bottom.Children.Add(between);
            bottom.Children.Add(bytesCard);

            _status = UiParts.Text(string.Empty);
            _answer = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _running = UiParts.Text(string.Empty, "SecondaryTextBrush");
            Grid statusRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 16, Height = 20 };
            Grid.SetColumn(_answer, 1);
            Grid.SetColumn(_running, 2);
            statusRow.Children.Add(_status);
            statusRow.Children.Add(_answer);
            statusRow.Children.Add(_running);

            GridSplitter splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
            Grid root = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,12,280,Auto") };
            root.RowDefinitions[3].MinHeight = 140;
            root.RowDefinitions[5].MinHeight = 240;
            _error.Margin = new Thickness(0, 12, 0, 0);
            _stopped.Margin = new Thickness(0, 12, 0, 0);
            middle.Margin = new Thickness(0, 12, 0, 0);
            statusRow.Margin = new Thickness(0, 8, 0, 0);
            Control[] parts = { bar, _error, _stopped, middle, splitter, bottom, statusRow };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], i);
                root.Children.Add(parts[i]);
            }
            Content = root;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += (_, _) => RefreshNow();
            Opened += (_, _) => { RefreshNow(); _timer.Start(); };
            Closed += (_, _) => { _timer.Stop(); _state = "closed"; };
            Draw();
        }

        /// <summary>Gets what the window shows, in words, for <c>ui.state</c>.</summary>
        public string StateText => _state;

        /// <summary>Gets the numbers of the transfers in the list.</summary>
        public IReadOnlyList<BusTransferRow> ShownTransfers => _list.Shown;

        /// <summary>Gets the number of the chosen transfer; 0 for none.</summary>
        public int ChosenTransfer => _chosen;

        /// <summary>Gets the words on the cards of the devices.</summary>
        public IReadOnlyList<string> DeviceTexts => _cards.Texts;

        /// <summary>Gets the panel with the lines.</summary>
        public BusLinesPanel LinesPanel => _lines;

        /// <summary>Gets the panel with the bytes.</summary>
        public BusBytesPanel BytesPanel => _bytes;

        /// <summary>Gets the error shown; empty when there is none.</summary>
        public string ErrorText => _error.Text;

        /// <summary>Gets the words that say why the machine stands still; empty when no bus event stopped it.</summary>
        public string StoppedText => _stopped.IsVisible ? _stoppedWords.Text ?? string.Empty : string.Empty;

        /// <summary>Chooses a transfer, as a click on its row does.</summary>
        /// <param name="id">Its number; 0 to follow the newest again.</param>
        public void Choose(int id)
        {
            _follow.IsChecked = id == 0;
            if (id != 0)
            {
                _chosen = id;
            }
            RefreshNow();
        }

        /// <summary>Sets which transfers are shown, as the boxes in the top row do.</summary>
        /// <param name="filter">The filter.</param>
        public void SetFilter(BusTransferFilter filter)
        {
            _filter = filter;
            _syncing = true;
            FillDevices();
            _channel.SelectedIndex = filter.Channel + 1;
            _errorsOnly.IsChecked = filter.ErrorsOnly;
            _syncing = false;
            RefreshNow();
        }

        /// <summary>Reads the machine and draws, now and not at the next tick.</summary>
        public void RefreshNow()
        {
            if (_engine.TryInvoke(ReadMachine, WaitMilliseconds))
            {
                Draw();
            }
        }

        // ── Reading, under the engine's lock ──

        private void ReadMachine()
        {
            MachineBase? machine = _engine.CurrentMachine;
            IBusTraceSource? trace = FindBus(machine);
            if (!ReferenceEquals(trace, _trace))
            {
                // Another machine: nothing of the one before may stay.
                _trace = trace;
                _rows.Clear();
                _chosen = 0;
                _readAgain = true;
            }
            _stops.Clear();
            _cardData.Clear();
            if (trace == null || machine == null)
            {
                _isTracing = false;
                _counts = string.Empty;
                _stopReason = string.Empty;
                ShowChosen(null, null);
                return;
            }

            _isTracing = trace.IsTracing;
            _clockHz = machine.CpuClockHz;
            _counts = Kept(trace.Recorder, "commands and bytes") + (trace.LineRecorder == null ? string.Empty : ", " + Kept(trace.LineRecorder, "line changes"));
            BusEventStops stops = machine.DebugBuses.Stops;
            _stopReason = stops.Reason;
            for (int i = 0; i < stops.All.Count; i++)
            {
                _stops.Add(new KeyValuePair<int, string>(stops.All[i].Number, stops.All[i].BusId + ": " + stops.All[i].Text));
            }
            IecDeviceCard.Read(machine, trace, _cardData);

            IBusTransferSource source = (IBusTransferSource)trace;
            BusTransferRow.Update(source, _clockHz, _rows);
            BusTransferRow? row = PickRow();
            _chosen = row == null ? 0 : row.Id;
            BusTransfer? transfer = row == null ? null : source.Transfers[_rows.IndexOf(row)];
            ShowChosen(row, transfer);
        }

        // The serial bus among the machine's buses.
        private IBusTraceSource? FindBus(MachineBase? machine)
        {
            if (machine != null)
            {
                IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
                for (int i = 0; i < buses.Count; i++)
                {
                    if (buses[i].Kind == BusKind.Iec && buses[i].Trace is IBusTransferSource && buses[i].Trace is IBusLineSource)
                    {
                        _busId = buses[i].Id;
                        return buses[i].Trace;
                    }
                }
            }
            _busId = string.Empty;
            return null;
        }

        // The one the user chose, or the newest that is shown.
        private BusTransferRow? PickRow()
        {
            bool follow = _follow.IsChecked == true;
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                if (follow ? _filter.Shows(_rows[i]) : _rows[i].Id == _chosen)
                {
                    return _rows[i];
                }
            }
            return null;
        }

        // Reads the lines and the bytes of the chosen transfer when it, or what is asked of it, changed.
        private void ShowChosen(BusTransferRow? row, BusTransfer? transfer)
        {
            bool sameTransfer = row != null && _shownRow != null && row.Id == _shownRow.Id;
            if (ReferenceEquals(row, _shownRow) && !_readAgain)
            {
                return;
            }
            if (!sameTransfer)
            {
                _wantedChange = 0;
            }
            bool samePart = sameTransfer && _wantedChange == _firstChange;
            _readAgain = false;
            _shownRow = row;
            _firstChange = _wantedChange;
            if (row == null || transfer == null || _trace == null)
            {
                _lines.Show(null, 0, false, _rows.Count > 0 ? "Choose a transfer to see its lines." : string.Empty);
                _bytes.Show("Bytes", Array.Empty<string>());
                return;
            }

            IBusLineSource lineSource = (IBusLineSource)_trace;
            BusLinePicture picture = BusLinePicture.Read(_trace, lineSource, transfer, _firstChange);
            bool nothing = picture.ChangesInAll == 0 && picture.Bytes.Count == 0;
            string note = nothing
                ? "No line change of this transfer is kept. It went this way: " + (row.How.Length > 0 ? row.How : "not known") + "."
                : picture.StartIsLost ? "The start is gone: the store was full and the oldest line changes were dropped." : string.Empty;
            _lines.Show(nothing ? null : picture, _clockHz, samePart, note);

            List<string> lines = new List<string>();
            if (_bytes.ShowCommands)
            {
                BusTransferBytes.ReadCommands(_trace, lineSource, transfer, _clockHz, lines);
            }
            else
            {
                BusTransferBytes.ReadData((IBusTransferSource)_trace, transfer, lines);
            }
            if (lines.Count == 0)
            {
                lines.Add(_bytes.ShowCommands ? "no command bytes" : "no data bytes");
            }
            _bytes.Show("Bytes of transfer " + row.Id.ToString(CultureInfo.InvariantCulture), lines);
        }

        private static string Kept(BusTraceRecorder store, string what)
        {
            return store.Count.ToString("N0", CultureInfo.InvariantCulture) + " " + what + " kept"
                + (store.Lost > 0 ? " (" + store.Lost.ToString("N0", CultureInfo.InvariantCulture) + " lost)" : string.Empty);
        }

        // ── Drawing ──

        private void Draw()
        {
            bool hasBus = _trace != null;
            for (int i = 0; i < _needBus.Length; i++)
            {
                _needBus[i].IsEnabled = hasBus;
            }
            _recordWords.Text = _isTracing ? "Recording" : "Record";
            _recordSign.Classes.Set("on", _isTracing);
            if (_isTracing)
            {
                UiParts.Themed(_recordSign, Shape.FillProperty, "RecordIndicatorBrush");
            }
            else
            {
                _recordSign.Fill = Brushes.Transparent;
            }

            _cards.Show(_cardData);
            FillDevices();
            _list.Show(_rows, _filter, _chosen, _follow.IsChecked == true, WhyEmpty(hasBus));
            _stopped.IsVisible = _stopReason.Length > 0;
            _stoppedWords.Text = _stopReason.Length > 0 ? "The machine stands still: " + _stopReason : string.Empty;

            int failed = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                failed += _rows[i].IsFailed ? 1 : 0;
            }
            _status.Text = !hasBus ? "No serial bus"
                : (_isTracing ? "Recording" : "Recording is off") + "   " + _rows.Count.ToString("N0", CultureInfo.InvariantCulture)
                    + (_rows.Count == 1 ? " transfer, " : " transfers, ") + failed.ToString("N0", CultureInfo.InvariantCulture) + " with errors   " + _counts;
            _running.Text = _engine.CurrentMachine == null ? string.Empty : _engine.AutoRun ? "Machine running" : "Machine stands still";
            _state = "open, " + (_isTracing ? "recording" : "not recording") + ", " + _list.Shown.Count.ToString(CultureInfo.InvariantCulture) + " transfers shown, chosen: "
                + (_chosen == 0 ? "none" : _chosen.ToString(CultureInfo.InvariantCulture)) + (_follow.IsChecked == true ? " (follows the newest)" : string.Empty)
                + ", device: " + (_filter.Device < 0 ? "all" : _filter.Device.ToString(CultureInfo.InvariantCulture))
                + ", channel: " + (_filter.Channel < 0 ? "all" : _filter.Channel.ToString(CultureInfo.InvariantCulture))
                + (_filter.ErrorsOnly ? ", errors only" : string.Empty) + ", bytes: " + (_bytes.ShowCommands ? "commands" : "data")
                + (_error.Text.Length > 0 ? ", ERROR: " + _error.Text : string.Empty);
        }

        private string WhyEmpty(bool hasBus)
        {
            if (!hasBus)
            {
                return "No machine with a serial bus is running.";
            }
            if (_rows.Count > 0)
            {
                return "None of the " + _rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " transfers fits what is chosen under Show.";
            }
            return _isTracing
                ? "Nothing has gone over the bus yet. A LOAD, a SAVE or a directory shows here."
                : "Recording is off. Press Record, and what goes over the bus shows here.";
        }

        // The devices to choose from: those on the bus, and those a program called for in vain.
        private void FillDevices()
        {
            List<int> devices = new List<int> { BusTransferFilter.Every };
            for (int i = 0; i < _cardData.Count; i++)
            {
                AddOnce(devices, _cardData[i].Member);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                AddOnce(devices, _rows[i].Member);
            }
            AddOnce(devices, _filter.Device);
            devices.Sort();
            bool same = devices.Count == _deviceChoices.Count;
            for (int i = 0; same && i < devices.Count; i++)
            {
                same = devices[i] == _deviceChoices[i];
            }

            bool was = _syncing;
            _syncing = true;
            if (!same)
            {
                _deviceChoices.Clear();
                _deviceChoices.AddRange(devices);
                _device.Items.Clear();
                for (int i = 0; i < devices.Count; i++)
                {
                    _device.Items.Add(devices[i] < 0 ? "all devices" : "device " + devices[i].ToString(CultureInfo.InvariantCulture));
                }
            }
            int wanted = _deviceChoices.IndexOf(_filter.Device);
            if (_device.SelectedIndex != wanted)
            {
                _device.SelectedIndex = wanted;
            }
            _syncing = was;
        }

        private static void AddOnce(List<int> devices, int device)
        {
            if (device >= 0 && !devices.Contains(device))
            {
                devices.Add(device);
            }
        }

        // ── What the user does ──

        private void OnChosen(int id)
        {
            _chosen = id;
            _follow.IsChecked = false;
            RefreshNow();
        }

        private void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_syncing || _device.SelectedIndex < 0)
            {
                return;
            }
            _filter = new BusTransferFilter(_deviceChoices[_device.SelectedIndex], _channel.SelectedIndex - 1, _errorsOnly.IsChecked == true);
            RefreshNow();
        }

        // Runs a command and shows its answer: in the status row, or in the red strip when it failed.
        private void Do(string commandLine)
        {
            ShowAnswer(_run(commandLine, out string answer), answer);
        }

        private void ShowAnswer(bool worked, string answer)
        {
            if (worked)
            {
                _error.Clear();
                _answer.Text = answer.Trim().Replace('\n', ' ');
                ToolTip.SetTip(_answer, _answer.Text);
            }
            else
            {
                _answer.Text = string.Empty;
                _error.Show(answer.Trim());
            }
            RefreshNow();
        }

        private async void OnClear(object? sender, EventArgs e)
        {
            bool sure = await Dialogs.ConfirmAsync(this, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = "Forget what was recorded?",
                Text = "Every transfer, byte and line change recorded on the serial bus goes. Save it first to keep it.",
                Buttons = new[] { "Clear" },
                Cancel = "Keep",
                Danger = true,
            });
            if (sure)
            {
                Do("bus.clear " + _busId);
            }
        }

        private Control StopChoices(Flyout flyout)
        {
            StackPanel rows = new StackPanel { Spacing = 8, Width = 380 };
            rows.Children.Add(UiParts.Text("Stop the machine at", bold: true));
            rows.Children.Add(StopButton("every error", "error", flyout));
            rows.Children.Add(StopButton("the end of every transfer", "transfer-end", flyout));
            rows.Children.Add(StopButton("every call of a device (ATN pulled)", "line:atn", flyout));
            rows.Children.Add(AskText("Another event, e.g. command:open device:8", "Set", text => Do("bus.stop " + _busId + " " + CommandLineText.OneLine(text)), flyout));
            TextBlock help = UiParts.Text("Events: " + ((_trace as IBusEventSource)?.EventHelp ?? string.Empty), "SecondaryTextBrush", 11);
            help.TextWrapping = TextWrapping.Wrap;
            help.TextTrimming = TextTrimming.None;
            rows.Children.Add(help);
            if (!_isTracing)
            {
                rows.Children.Add(UiParts.Text("Recording must be on to see an event.", "SecondaryTextBrush"));
            }
            for (int i = 0; i < _stops.Count; i++)
            {
                int number = _stops[i].Key;
                Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(UiParts.Text("Set: " + _stops[i].Value));
                Button remove = UiParts.IconOnlyButton(LineIcons.Bin, "Take away stop " + number.ToString(CultureInfo.InvariantCulture));
                remove.Click += (_, _) => { flyout.Hide(); Do("bus.stop.clear " + number.ToString(CultureInfo.InvariantCulture)); };
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                rows.Children.Add(row);
            }
            return rows;
        }

        private Button StopButton(string words, string what, Flyout flyout)
        {
            Button button = new Button { Content = words, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => { flyout.Hide(); Do("bus.stop " + _busId + " " + what); };
            return button;
        }

        // A field and a button; Enter in the field presses the button.
        private static Control AskText(string hint, string words, UseText use, Flyout flyout)
        {
            TextBox field = new TextBox { PlaceholderText = hint, MinWidth = 280 };
            Button button = new Button { Content = words };
            void Take()
            {
                string text = (field.Text ?? string.Empty).Trim();
                if (text.Length > 0)
                {
                    flyout.Hide();
                    use(text);
                }
            }

            button.Click += (_, _) => Take();
            field.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    Take();
                }
            };
            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(button, 1);
            row.Children.Add(field);
            row.Children.Add(button);
            return row;
        }

        private MenuFlyout SaveChoices()
        {
            MenuFlyout menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            MenuItem transfers = new MenuItem { Header = "The transfers, with their steps and bytes\u2026" };
            transfers.Click += (_, _) => Save(true);
            MenuItem records = new MenuItem { Header = "Every record: line changes, commands and bytes\u2026" };
            records.Click += (_, _) => Save(false);
            menu.Items.Add(transfers);
            menu.Items.Add(records);
            return menu;
        }

        private async void Save(bool transfers)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = transfers ? "Save the transfers" : "Save every record",
                SuggestedFileName = transfers ? "iec-transfers.txt" : "iec-records.txt",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Text") { Patterns = new[] { "*.txt" } },
                    new FilePickerFileType("Table (CSV)") { Patterns = new[] { "*.csv" } },
                    new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } },
                },
            });
            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            // The file window has asked about a file that is there. Written on another thread: a full
            // store is hundreds of thousands of lines.
            string line = "bus.save " + _busId + " " + CommandLineText.Quote(path) + (transfers ? " --transfers" : string.Empty) + " --replace";
            string answer = string.Empty;
            bool worked = await Task.Run(() => _run(line, out answer));
            ShowAnswer(worked, answer);
        }

        // Takes the text of a field.
        private delegate void UseText(string text);
    }
}
