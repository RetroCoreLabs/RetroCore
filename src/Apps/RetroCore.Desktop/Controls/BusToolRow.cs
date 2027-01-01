//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The row of buttons of a page of the Bus Activity window: record, stop at an event, mark, save, clear,
    /// freeze, and what is recorded. Each does a command, so a script and the window are the same thing.
    /// </summary>
    public sealed class BusToolRow : UserControl
    {
        private const string StopIcon = "M5,1.5 L11,1.5 L14.5,5 L14.5,11 L11,14.5 L5,14.5 L1.5,11 L1.5,5 Z M8,4.5 L8,9 M8,11 L8,11.5";
        private const string MarkIcon = "M3.5,14.5 L3.5,2 L12,2 L10,5 L12,8 L3.5,8";
        private const string SaveIcon = "M8,2 L8,10 M4.5,7 L8,10.5 L11.5,7 M2,13.5 L14,13.5";
        private const string FreezeIcon = "M5.5,3 L5.5,13 M10.5,3 L10.5,13";
        private const string FilterIcon = "M2,3 L14,3 L9.5,8.5 L9.5,13 L6.5,11.5 L6.5,8.5 Z";

        private readonly BusActivityWindow _window;
        private readonly string _busId;
        private readonly BusKind _kind;
        private readonly Button? _record;
        private readonly Button? _stop;
        private readonly Ellipse _recordSign;
        private readonly TextBlock _recordWords;
        private readonly Button _freeze;
        private readonly TextBlock _freezeWords;
        private readonly BusRecorderTree? _what;
        private readonly List<KeyValuePair<int, string>> _stops = new List<KeyValuePair<int, string>>();
        private string _eventHelp = string.Empty;
        private bool _isTracing;

        private delegate void UseText(string text);

        /// <summary>Makes the row.</summary>
        /// <param name="window">The window, which runs the commands.</param>
        /// <param name="engine">The engine with the machine.</param>
        /// <param name="busId">The bus; empty for the page of all buses.</param>
        /// <param name="kind">What kind of bus.</param>
        public BusToolRow(BusActivityWindow window, EmulationEngine engine, string busId, BusKind kind)
        {
            _window = window;
            _busId = busId;
            _kind = kind;
            bool one = busId.Length > 0;
            _recordSign = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1.5 };
            UiParts.Themed(_recordSign, Shape.StrokeProperty, "RecordIndicatorBrush");
            _recordWords = UiParts.Text("Record");
            WrapPanel left = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
            if (one)
            {
                StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                content.Children.Add(_recordSign);
                content.Children.Add(_recordWords);
                _record = new Button { Content = content };
                ToolTip.SetTip(_record, "Record what goes over the bus, or stop recording. What is recorded stays (command bus.trace)");
                _record.Click += (_, _) => Record(!_isTracing);
                left.Children.Add(_record);

                _stop = UiParts.IconButton(StopIcon, "Stop at\u2026", "Stop the machine when something happens on the bus (command bus.stop)");
                Flyout stopFlyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
                stopFlyout.Opening += (_, _) => stopFlyout.Content = StopChoices(stopFlyout);
                _stop.Flyout = stopFlyout;
                left.Children.Add(_stop);
            }

            Button mark = UiParts.IconButton(MarkIcon, "Mark\u2026", "Put a mark with a text in every recording that is on (command bus.mark)");
            Flyout markFlyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            markFlyout.Opening += (_, _) => markFlyout.Content = AskText("Text of the mark", "Mark", text => _window.Do("bus.mark " + CommandLineText.OneLine(text)), markFlyout);
            mark.Flyout = markFlyout;
            left.Children.Add(mark);
            Button save = UiParts.IconButton(SaveIcon, "Save\u2026", "Save the recording to a file (command bus.save)");
            if (one && kind != BusKind.Memory) save.Flyout = SaveChoices();
            else save.Click += (_, _) => Save(false);
            left.Children.Add(save);
            Button clear = UiParts.IconButton(LineIcons.Bin, "Clear", one ? "Forget what was recorded on this bus (command bus.clear)" : "Forget what was recorded on every bus (command bus.clear)");
            clear.Click += (_, _) => Clear();
            left.Children.Add(clear);

            StackPanel freezeContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            _freezeWords = UiParts.Text("Freeze");
            freezeContent.Children.Add(UiParts.Icon(FreezeIcon));
            freezeContent.Children.Add(_freezeWords);
            _freeze = new Button { Content = freezeContent };
            _freeze.Classes.Add("list-choice");
            ToolTip.SetTip(_freeze, "Hold the page still while the machine and the recording go on (Pause)");
            _freeze.Click += (_, _) => _window.IsFrozen = !_window.IsFrozen;
            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            right.Children.Add(_freeze);
            if (one)
            {
                _what = new BusRecorderTree(engine, busId) { Width = 360 };
                Button what = UiParts.IconButton(FilterIcon, "Record what\u2026", "Choose what is recorded (command bus.filter)");
                what.Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = _what };
                right.Children.Add(what);
            }
            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            right.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            Content = row;
        }

        /// <summary>Gets the recorder of this bus under "Record what…"; null on the page of all buses.</summary>
        public BusRecorderTree? What => _what;

        /// <summary>Gets what the record button says.</summary>
        public string RecordText => _recordWords.Text ?? string.Empty;

        /// <summary>Switches the recorder of this bus.</summary>
        /// <param name="on">On or off.</param>
        public void Record(bool on)
        {
            // The newest records are the ones to watch, so a full store drops the oldest.
            _window.Do("bus.trace " + (on ? "on " + _busId + " --mode newest" : "off " + _busId));
        }

        /// <summary>Reads the recorder and the stops. Called under the lock of the machine.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="trace">The bus; null for all.</param>
        public void Read(MachineBase machine, IBusTraceSource? trace)
        {
            _isTracing = trace != null && trace.IsTracing;
            _eventHelp = (trace as IBusEventSource)?.EventHelp ?? string.Empty;
            _stops.Clear();
            IReadOnlyList<BusEventStop> all = machine.DebugBuses.Stops.All;
            for (int i = 0; i < all.Count; i++)
            {
                _stops.Add(new KeyValuePair<int, string>(all[i].Number, all[i].BusId + ": " + all[i].Text));
            }
            _what?.Read(machine);
        }

        /// <summary>Shows what was read.</summary>
        public void Draw()
        {
            _recordWords.Text = _isTracing ? "Recording" : "Record";
            if (_record != null) AutomationProperties.SetName(_record, _recordWords.Text);
            if (_isTracing) UiParts.Themed(_recordSign, Shape.FillProperty, "RecordIndicatorBrush");
            else _recordSign.Fill = Brushes.Transparent;
            _freeze.Classes.Set("chosen", _window.IsFrozen);
            _freezeWords.Text = _window.IsFrozen ? "Frozen" : "Freeze";
            AutomationProperties.SetName(_freeze, _freezeWords.Text);
            _what?.Draw();
            // A bus that knows no events cannot stop the machine at one.
            if (_stop != null) _stop.IsVisible = _eventHelp.Length > 0;
        }

        /// <summary>Asks, and forgets the recording.</summary>
        public async void Clear()
        {
            bool sure = await Dialogs.ConfirmAsync(_window, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = "Forget what was recorded?",
                Text = (_busId.Length > 0 ? "Every transfer, byte and record of this bus goes." : "The recording of every bus goes.") + " Save it first to keep it.",
                Buttons = new[] { "Clear" },
                Cancel = "Keep",
                Danger = true,
            });
            if (sure) _window.Do(("bus.clear " + _busId).TrimEnd());
        }

        // A field and a button; Enter in the field presses the button.
        private static Control AskText(string hint, string words, UseText use, Flyout flyout)
        {
            TextBox field = new TextBox { PlaceholderText = hint, MinWidth = 280 };
            AutomationProperties.SetName(field, hint);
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

        private Control StopChoices(Flyout flyout)
        {
            StackPanel rows = new StackPanel { Spacing = 8, Width = 380 };
            rows.Children.Add(UiParts.Text("Stop the machine at", bold: true));
            if (_kind != BusKind.Memory)
            {
                rows.Children.Add(StopButton("every error", "error", flyout));
                rows.Children.Add(StopButton("the end of every transfer", "transfer-end", flyout));
            }
            if (_kind == BusKind.Iec) rows.Children.Add(StopButton("every call of a device (ATN pulled)", "line:atn", flyout));
            rows.Children.Add(AskText(_kind == BusKind.Iec ? "Another event, e.g. command:open device:8" : "Another event, in the words below", "Set", text => _window.Do("bus.stop " + _busId + " " + CommandLineText.OneLine(text)), flyout));
            TextBlock help = UiParts.Text("Events: " + _eventHelp, "SecondaryTextBrush", 11);
            help.TextWrapping = TextWrapping.Wrap;
            help.TextTrimming = TextTrimming.None;
            rows.Children.Add(help);
            if (!_isTracing) rows.Children.Add(UiParts.Text("Recording must be on to see an event.", "SecondaryTextBrush"));
            for (int i = 0; i < _stops.Count; i++)
            {
                int number = _stops[i].Key;
                Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(UiParts.Text("Set: " + _stops[i].Value));
                Button remove = UiParts.IconOnlyButton(LineIcons.Bin, "Take away stop " + number.ToString(CultureInfo.InvariantCulture));
                remove.Click += (_, _) => { flyout.Hide(); _window.Do("bus.stop.clear " + number.ToString(CultureInfo.InvariantCulture)); };
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                rows.Children.Add(row);
            }
            return rows;
        }

        private Button StopButton(string words, string what, Flyout flyout)
        {
            Button button = new Button { Content = words, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => { flyout.Hide(); _window.Do("bus.stop " + _busId + " " + what); };
            return button;
        }

        private MenuFlyout SaveChoices()
        {
            MenuFlyout menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            MenuItem transfers = new MenuItem { Header = "The transfers, with their steps and bytes\u2026" };
            transfers.Click += (_, _) => Save(true);
            MenuItem records = new MenuItem { Header = "Every record\u2026" };
            records.Click += (_, _) => Save(false);
            menu.Items.Add(transfers);
            menu.Items.Add(records);
            return menu;
        }

        private async void Save(bool transfers)
        {
            string name = _busId.Length > 0 ? _busId : "buses";
            IStorageFile? file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = transfers ? "Save the transfers" : "Save every record",
                SuggestedFileName = name + (transfers ? "-transfers.txt" : "-records.txt"),
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Text") { Patterns = new[] { "*.txt" } },
                    new FilePickerFileType("Table (CSV)") { Patterns = new[] { "*.csv" } },
                    new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } },
                },
            });
            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;

            // The file window has asked about a file that is there. Written on another thread: a full
            // store is hundreds of thousands of lines.
            string line = "bus.save " + (_busId.Length > 0 ? _busId : "all") + " " + CommandLineText.Quote(path) + (transfers ? " --transfers" : string.Empty) + " --replace";
            string answer = string.Empty;
            bool worked = await Task.Run(() => _window.Run(line, out answer));
            _window.ShowAnswer(worked, answer);
        }
    }
}
