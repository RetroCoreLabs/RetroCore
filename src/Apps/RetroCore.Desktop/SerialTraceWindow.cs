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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Text;
using RetroCore.Machines.Base.Console;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows the bytes going in and out of the machine's console ports as they happen: one hex-dump
    /// line per run, with the port, the direction, the hex bytes and the printable text.
    /// </summary>
    /// <remarks>
    /// Top card: one row per port with a tick box that says whether the port is recorded, what it is
    /// connected to, and live TX and RX totals. Below it the toolbar (Pause, Follow, Clear, Save) and
    /// the trace lines, bounded to <see cref="MaxLines"/>.
    ///
    /// The recording is the shared <see cref="ConsoleByteTrace"/> in Abstractions; this window only
    /// drains it on a timer and lays the lines out with <see cref="ConsoleTraceFormatter"/>. Bytes
    /// arrive on the emulation and transport threads and are read here on the UI thread, which is
    /// why the trace keeps a ring instead of raising an event per byte. This replaces the trace tab
    /// of the legacy Connection Manager; the attach and status part of that window is the Serial
    /// Ports window.
    /// </remarks>
    public sealed class SerialTraceWindow : Window
    {
        /// <summary>
        /// The most lines kept on screen; older lines fall off the top.
        /// </summary>
        public const int MaxLines = 2000;

        private const int RefreshMilliseconds = 100;

        private readonly CharacterDeviceManager? _devices;
        private readonly ConsoleByteTrace _trace;
        private readonly ConsoleTraceRun _sink;
        private readonly List<PortRow> _rows = new List<PortRow>();
        private readonly ObservableCollection<string> _lines = new ObservableCollection<string>();
        private readonly ListBox _list;
        private readonly CheckBox _pause;
        private readonly CheckBox _follow;
        private readonly TextBlock _status;
        private readonly DispatcherTimer _timer;

        /// <summary>
        /// Builds the trace window over the machine's console ports.
        /// </summary>
        /// <param name="devices">
        /// The machine's character devices, or <c>null</c> when no machine is attached.
        /// </param>
        /// <param name="machineDisplayName">
        /// The machine's name, for the title.
        /// </param>
        public SerialTraceWindow(CharacterDeviceManager? devices, string machineDisplayName)
        {
            _devices = devices;
            _trace = new ConsoleByteTrace();
            _sink = OnRun;

            Title = "Serial Byte Trace — " + machineDisplayName;
            Width = 860;
            Height = 620;
            MinWidth = 520;
            MinHeight = 320;
            Background = Themes.ThemeBrushes.WindowBackground;

            _pause = new CheckBox { Content = "Pause" };
            _follow = new CheckBox { Content = "Follow", IsChecked = true };
            _status = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _list = new ListBox
            {
                ItemsSource = _lines,
                Background = Themes.ThemeBrushes.PanelBackground,
                ItemTemplate = BuildLineTemplate(),
            };

            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
            root.Children.Add(BuildPortsCard());
            root.Children.Add(BuildToolbar());

            Grid body = new Grid();
            body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            body.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Grid.SetRow(root, 0);
            Grid.SetRow(_list, 1);
            _list.Margin = new Thickness(12, 0, 12, 12);
            body.Children.Add(root);
            body.Children.Add(_list);
            Content = body;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _timer.Tick += OnTick;
            Opened += OnOpened;
            Closed += OnClosed;
            UpdateStatus();
        }

        /// <summary>
        /// Gets the recording behind the window.
        /// </summary>
        public ConsoleByteTrace Trace
        {
            get { return _trace; }
        }

        /// <summary>
        /// Gets the lines on screen, oldest first.
        /// </summary>
        public IReadOnlyList<string> Lines
        {
            get { return _lines; }
        }

        /// <summary>
        /// Does one timer tick's work now: drains the recording into lines (unless paused) and refreshes
        /// the per-port totals. Tests call this instead of waiting for the timer.
        /// </summary>
        public void Pump()
        {
            if (_pause.IsChecked != true)
            {
                int before = _lines.Count;
                _trace.Drain(_sink);
                if (_lines.Count != before && _follow.IsChecked == true && _lines.Count > 0)
                {
                    _list.ScrollIntoView(_lines[_lines.Count - 1]);
                }
            }
            RefreshCounters();
            UpdateStatus();
        }

        // ── Private methods ──

        /// <summary>
        /// Builds the card listing every port with its tick box, connection and totals.
        /// </summary>
        /// <returns>
        /// The card.
        /// </returns>
        private Border BuildPortsCard()
        {
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(UiParts.SectionTitle("Ports"));

            IReadOnlyList<IMachineConsole> ports = _devices?.Devices ?? Array.Empty<IMachineConsole>();
            if (ports.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = _devices == null
                        ? "No machine is attached."
                        : "This machine has no console ports. A machine declares them with [SerialPort], and they appear here as soon as it does.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
                return UiParts.Card(panel);
            }

            panel.Children.Add(UiParts.Caption(
                "Ticked ports are recorded. TX is what the machine sends, RX is what it receives. "
                + "Totals count every byte since this window opened, ticked or not."));

            for (int i = 0; i < ports.Count; i++)
            {
                ConsoleTracePort entry = _trace.Add(ports[i]);
                PortRow row = new PortRow(entry);
                row.Traced.IsCheckedChanged += OnTracedChanged;
                _rows.Add(row);
                panel.Children.Add(row.Root);
            }
            return UiParts.Card(panel);
        }

        /// <summary>
        /// Builds the Pause, Follow, Clear and Save row.
        /// </summary>
        /// <returns>
        /// The toolbar.
        /// </returns>
        private StackPanel BuildToolbar()
        {
            Button clear = new Button { Content = "Clear" };
            clear.Click += OnClearClicked;
            Button save = new Button { Content = "Save…" };
            save.Click += OnSaveClicked;

            StackPanel toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            toolbar.Children.Add(_pause);
            toolbar.Children.Add(_follow);
            toolbar.Children.Add(clear);
            toolbar.Children.Add(save);
            toolbar.Children.Add(_status);
            return toolbar;
        }

        /// <summary>
        /// One monospaced text block per trace line.
        /// </summary>
        /// <returns>
        /// The row template.
        /// </returns>
        private static FuncDataTemplate<string> BuildLineTemplate()
        {
            return new FuncDataTemplate<string>((line, _) => new TextBlock
            {
                Text = line ?? string.Empty,
                FontFamily = UiParts.MonoFont,
                Foreground = Themes.ThemeBrushes.PrimaryText,
                TextWrapping = TextWrapping.NoWrap,
            });
        }

        private void OnOpened(object? sender, EventArgs e)
        {
            _timer.Start();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            _timer.Stop();
            _trace.Dispose();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            Pump();
        }

        /// <summary>
        /// Appends one drained run as a formatted line, dropping the oldest line past <see cref="MaxLines"/>.
        /// </summary>
        /// <param name="port">
        /// The port the run belongs to.
        /// </param>
        /// <param name="direction">
        /// Which way the bytes travelled.
        /// </param>
        /// <param name="bytes">
        /// The bytes of the run.
        /// </param>
        private void OnRun(ConsoleTracePort port, ConsoleTraceDirection direction, ReadOnlySpan<byte> bytes)
        {
            if (_lines.Count >= MaxLines)
            {
                _lines.RemoveAt(0);
            }
            _lines.Add(ConsoleTraceFormatter.FormatLine(port.Name, direction, bytes));
        }

        /// <summary>
        /// Turns recording on or off for the port whose tick box changed.
        /// </summary>
        /// <param name="sender">
        /// The tick box; its <c>Tag</c> is the port index.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnTracedChanged(object? sender, RoutedEventArgs e)
        {
            if (sender is CheckBox box && box.Tag is int index)
            {
                _trace.SetTraced(index, box.IsChecked == true);
            }
        }

        private void OnClearClicked(object? sender, RoutedEventArgs e)
        {
            _lines.Clear();
            _trace.Clear();
            UpdateStatus();
        }

        /// <summary>
        /// Writes the lines on screen to a text file the user picks.
        /// </summary>
        /// <param name="sender">
        /// The Save button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save serial byte trace",
                SuggestedFileName = "serial-trace.txt",
                FileTypeChoices = FilePickerFilters.Build("Text files", new[] { ".txt" }),
            });
            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string[] snapshot = new string[_lines.Count];
            _lines.CopyTo(snapshot, 0);
            File.WriteAllLines(path, snapshot);
            _status.Text = "Saved " + snapshot.Length.ToString(CultureInfo.InvariantCulture) + " lines.";
        }

        private void RefreshCounters()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Refresh(_devices);
            }
        }

        private void UpdateStatus()
        {
            if (_rows.Count == 0)
            {
                _status.Text = string.Empty;
                return;
            }
            string text = _lines.Count.ToString(CultureInfo.InvariantCulture) + " lines";
            long dropped = _trace.Dropped;
            if (dropped > 0)
            {
                text += " · " + dropped.ToString(CultureInfo.InvariantCulture) + " bytes dropped (ring full while paused)";
            }
            _status.Text = text;
        }

        /// <summary>
        /// One port's row: the tick box, what it is connected to, and its totals.
        /// </summary>
        private sealed class PortRow
        {
            private readonly ConsoleTracePort _entry;
            private readonly TextBlock _connection;
            private readonly TextBlock _counts;

            /// <summary>
            /// Builds the row for <paramref name="entry"/>.
            /// </summary>
            /// <param name="entry">
            /// The traced port.
            /// </param>
            internal PortRow(ConsoleTracePort entry)
            {
                _entry = entry;
                IMachineConsole port = entry.Port;

                string caption = port.Name + " · " + port.Kind;
                if (port.BaudRate.HasValue)
                {
                    caption += " · " + port.BaudRate.Value.ToString(CultureInfo.InvariantCulture) + " baud";
                }
                Traced = new CheckBox
                {
                    Content = caption,
                    IsChecked = entry.Traced,
                    Tag = entry.Index,
                    VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 220,
                };

                _connection = UiParts.Caption(string.Empty);
                _connection.VerticalAlignment = VerticalAlignment.Center;
                _counts = UiParts.MonoCaption(string.Empty);
                _counts.VerticalAlignment = VerticalAlignment.Center;
                _counts.HorizontalAlignment = HorizontalAlignment.Right;

                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
                Grid.SetColumn(Traced, 0);
                Grid.SetColumn(_connection, 1);
                Grid.SetColumn(_counts, 2);
                grid.Children.Add(Traced);
                grid.Children.Add(_connection);
                grid.Children.Add(_counts);
                Root = grid;

                if (!entry.SeesOutput && !entry.SeesInput)
                {
                    Traced.IsEnabled = false;
                    _connection.Text = "This port does not announce its traffic, so nothing can be traced on it.";
                }
            }

            /// <summary>
            /// Gets the row's layout root.
            /// </summary>
            internal Grid Root { get; }

            /// <summary>
            /// Gets the tick box that turns recording on and off.
            /// </summary>
            internal CheckBox Traced { get; }

            /// <summary>
            /// Refreshes the connection text and the totals.
            /// </summary>
            /// <param name="devices">
            /// The character devices, for what the port is attached to.
            /// </param>
            internal void Refresh(CharacterDeviceManager? devices)
            {
                _counts.Text = "TX " + ByteSizeFormatter.Format(_entry.MachineToHostBytes)
                    + "   RX " + ByteSizeFormatter.Format(_entry.HostToMachineBytes);

                if (!_entry.SeesOutput && !_entry.SeesInput)
                {
                    return;
                }

                string connection = "Not connected";
                if (devices != null)
                {
                    IReadOnlyList<CharacterDeviceManager.AttachedTransport> attached = devices.AttachedTransports;
                    for (int i = 0; i < attached.Count; i++)
                    {
                        if (ReferenceEquals(attached[i].Device, _entry.Port))
                        {
                            connection = attached[i].Transport.Name + " — " + attached[i].Transport.State;
                            break;
                        }
                    }
                }
                _connection.Text = connection;
            }
        }
    }
}
