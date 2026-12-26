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
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// What each of the machine's console ports is connected to: a real serial port of this
    /// computer, a TCP peer, a file, a modem, or nothing.
    /// </summary>
    /// <remarks>
    /// <para>The window is a face on <c>console.attach</c>, not a second way of doing it. Every
    /// card builds a <see cref="PortBinding"/>, the binding produces a spec string, and that string
    /// goes through the same <see cref="ConsoleTransportRegistry"/> builder and validator the CLI
    /// uses, so the two surfaces cannot drift apart. Each card prints the command it would run,
    /// which is also the quickest way to learn the CLI.</para>
    /// <para>A port may hold more than one transport at once, which the character device manager
    /// allows on purpose: a renderer in the window and a socket relaying the same stream. The card
    /// lists what is attached rather than assuming there is one.</para>
    /// </remarks>
    public sealed class SerialPortsWindow : Window
    {
        /// <summary>
        /// The user saved the bindings.
        /// </summary>
        /// <param name="bindings">
        /// The binding for each port, keyed by port name.
        /// </param>
        public delegate void PortsSavedHandler(Dictionary<string, PortBinding> bindings);

        /// <summary>
        /// How often the live state and counters are re-read while the window is open.
        /// </summary>
        private const int RefreshMilliseconds = 500;

        private static IBrush DimBrush => Themes.ThemeBrushes.SecondaryText;
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;
        private static IBrush BadBrush => Themes.ThemeBrushes.Error;

        private static readonly int[] CommonBaudRates =
        {
            300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400,
        };

        private readonly CharacterDeviceManager? _devices;
        private readonly PortsSavedHandler? _onSaved;
        private readonly List<PortCard> _cards = new List<PortCard>();
        private readonly TextBlock _status;
        private readonly DispatcherTimer _refresh;

        /// <summary>
        /// Builds the window for a machine's ports.
        /// </summary>
        /// <param name="devices">
        /// The machine's character device manager, or null when no machine is attached.
        /// </param>
        /// <param name="saved">
        /// The bindings last saved for this machine, keyed by port name.
        /// </param>
        /// <param name="machineDisplayName">
        /// The machine's name, shown in the title.
        /// </param>
        /// <param name="onSaved">
        /// Called with the edited bindings when the user saves.
        /// </param>
        public SerialPortsWindow(
            CharacterDeviceManager? devices,
            IReadOnlyDictionary<string, PortBinding>? saved,
            string machineDisplayName,
            PortsSavedHandler? onSaved)
        {
            _devices = devices;
            _onSaved = onSaved;
            Title = "Serial Ports — " + machineDisplayName;
            Width = 720;
            Height = 640;
            CanResize = true;

            _status = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            StackPanel body = new StackPanel { Spacing = 12 };
            IReadOnlyList<IMachineConsole> ports = devices?.Devices ?? Array.Empty<IMachineConsole>();
            if (ports.Count == 0)
            {
                body.Children.Add(new TextBlock
                {
                    Text = "This machine has no console ports. A machine declares them with [SerialPort], "
                         + "and they appear here as soon as it does.",
                    Foreground = DimBrush,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            for (int i = 0; i < ports.Count; i++)
            {
                PortBinding binding = Lookup(saved, ports[i].Name);
                PortCard card = new PortCard(this, ports[i], binding);
                _cards.Add(card);
                body.Children.Add(card.Root);
            }

            Button save = new Button { Content = "Save" };
            save.Click += OnSaveClicked;
            Button close = new Button { Content = "Close" };
            close.Click += (_, _) => Close();
            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            footer.Children.Add(save);
            footer.Children.Add(close);
            footer.Children.Add(_status);

            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
            root.Children.Add(new TextBlock
            {
                Text = "Each port can be put on a serial port of this computer, a TCP peer, a file, or a modem. "
                     + "Apply connects it now; Save also remembers it for the next time this machine starts. "
                     + "Every card shows the console.attach command it is the same as.",
                Foreground = DimBrush,
                TextWrapping = TextWrapping.Wrap,
            });
            root.Children.Add(new ScrollViewer { Content = body, Height = 490, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(footer);
            Content = root;

            _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMilliseconds) };
            _refresh.Tick += (_, _) => RefreshLive();
            Opened += (_, _) => { RefreshLive(); _refresh.Start(); };
            Closed += (_, _) => _refresh.Stop();
        }

        // ── Private methods ──

        private static PortBinding Lookup(IReadOnlyDictionary<string, PortBinding>? saved, string name)
        {
            if (saved != null && saved.TryGetValue(name, out PortBinding? found) && found != null)
            {
                return found;
            }
            return new PortBinding();
        }

        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            if (Persist())
            {
                _status.Text = "Saved.";
                _status.Foreground = DimBrush;
            }
        }

        /// <summary>
        /// Writes every card down, so the window shows the same settings the next time it opens.
        /// </summary>
        /// <returns>
        /// True when all of them were sound and were saved.
        /// </returns>
        /// <remarks>
        /// Called by Save and by each card's Apply and Disconnect. Connecting a port and then
        /// finding the window empty on the way back is not a thing a person should have to work
        /// out, so every action that changes a port writes it down.
        /// </remarks>
        private bool Persist()
        {
            Dictionary<string, PortBinding> bindings = new Dictionary<string, PortBinding>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _cards.Count; i++)
            {
                PortCard card = _cards[i];
                PortBinding binding = card.Read();
                if (!binding.Validate(out string? error))
                {
                    _status.Text = card.PortName + ": " + error;
                    _status.Foreground = BadBrush;
                    return false;
                }
                bindings[card.PortName] = binding;
            }
            _onSaved?.Invoke(bindings);
            return true;
        }

        private void RefreshLive()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].RefreshLive(_devices);
            }
        }

        /// <summary>
        /// Attaches a binding to a port, or reports why it cannot be.
        /// </summary>
        private void Apply(PortCard card)
        {
            if (_devices == null)
            {
                card.SetMessage("No machine is attached.", true);
                return;
            }
            PortBinding binding = card.Read();
            if (!binding.Validate(out string? error))
            {
                card.SetMessage(error ?? "The settings are not valid.", true);
                return;
            }
            _devices.Detach(card.PortName);
            if (!binding.IsConnected)
            {
                card.SetMessage("Disconnected.", false);
                return;
            }
            string spec = binding.ToSpec();
            try
            {
                IConsoleTransport transport = new ConsoleTransportRegistry().Build(spec, _devices);
                if (!_devices.Attach(card.PortName, transport, spec))
                {
                    card.SetMessage("There is no port called " + card.PortName + ".", true);
                    return;
                }
            }
            catch (Exception ex)
            {
                card.SetMessage(ex.Message, true);
                return;
            }
            card.SetMessage("Connected, and remembered for next time.", false);
            Persist();
            RefreshLive();
        }

        /// <summary>
        /// Drops every transport on a port.
        /// </summary>
        private void Disconnect(PortCard card)
        {
            if (_devices == null)
            {
                return;
            }
            int dropped = _devices.Detach(card.PortName);
            card.SetMessage(dropped == 0 ? "Nothing was attached." : "Disconnected.", false);
            Persist();
            RefreshLive();
        }

        // ── Nested types ──

        /// <summary>
        /// One port's card: what it is connected to, the fields that kind needs, the command it is
        /// the same as, and what it is doing right now.
        /// </summary>
        private sealed class PortCard
        {
            private readonly SerialPortsWindow _owner;
            private readonly IMachineConsole _port;
            private readonly ComboBox _kind;
            private readonly ComboBox _device;
            private readonly ComboBox _baud;
            private readonly ComboBox _dataBits;
            private readonly ComboBox _parity;
            private readonly ComboBox _stopBits;
            private readonly ComboBox _flow;
            private readonly TextBox _host;
            private readonly NumericUpDown _tcpPort;
            private readonly CheckBox _raw;
            private readonly TextBox _path;
            private readonly CheckBox _autoAttach;
            private readonly StackPanel _serialFields;
            private readonly StackPanel _tcpFields;
            private readonly StackPanel _fileFields;
            private readonly TextBlock _spec;
            private readonly TextBlock _live;
            private readonly TextBlock _message;

            internal PortCard(SerialPortsWindow owner, IMachineConsole port, PortBinding binding)
            {
                _owner = owner;
                _port = port;

                _kind = new ComboBox { MinWidth = 200 };
                for (int i = 0; i < PortBinding.AllKinds.Length; i++)
                {
                    _kind.Items.Add(FriendlyKind(PortBinding.AllKinds[i]));
                }
                _kind.SelectedIndex = Math.Max(0, Array.FindIndex(PortBinding.AllKinds,
                    k => string.Equals(k, binding.Kind, StringComparison.OrdinalIgnoreCase)));

                // Device and speed are dropdowns, not typed: the device can only be a port the host
                // has (plus the saved one, kept even when it is unplugged), and the speed one of the
                // standard rates. A saved rate outside the list is added so it is not lost.
                _device = new ComboBox { MinWidth = 160 };
                string[] present = SerialPortNames();
                for (int i = 0; i < present.Length; i++)
                {
                    _device.Items.Add(present[i]);
                }
                _device.SelectedItem = binding.Device;
                if (_device.SelectedItem == null && binding.Device.Length > 0)
                {
                    _device.Items.Add(binding.Device);
                    _device.SelectedItem = binding.Device;
                }

                _baud = new ComboBox { MinWidth = 120 };
                for (int i = 0; i < CommonBaudRates.Length; i++)
                {
                    _baud.Items.Add(CommonBaudRates[i].ToString(CultureInfo.InvariantCulture));
                }
                string savedBaud = binding.Baud.ToString(CultureInfo.InvariantCulture);
                _baud.SelectedItem = savedBaud;
                if (_baud.SelectedItem == null && binding.Baud > 0)
                {
                    _baud.Items.Add(savedBaud);
                    _baud.SelectedItem = savedBaud;
                }

                _dataBits = Choices(new[] { "5", "6", "7", "8" }, binding.DataBits.ToString(CultureInfo.InvariantCulture), 70);
                _parity = Choices(new[] { "None", "Even", "Odd", "Mark", "Space" }, binding.Parity, 110);
                _stopBits = Choices(new[] { "One", "OnePointFive", "Two" }, binding.StopBits, 140);
                _flow = Choices(new[] { "none", "rtscts", "xonxoff", "dtr" }, binding.Flow, 120);

                _host = new TextBox { Text = binding.Host, MinWidth = 220 };
                _tcpPort = new NumericUpDown { Minimum = 0, Maximum = 65535, Increment = 1, MinWidth = 130, Value = binding.TcpPort };
                _raw = new CheckBox { Content = "Raw (no telnet filtering)", IsChecked = binding.Raw };
                _path = new TextBox { Text = binding.Path, MinWidth = 380 };
                _autoAttach = new CheckBox { Content = "Connect when the machine starts", IsChecked = binding.AutoAttach };

                _serialFields = new StackPanel { Spacing = 6 };
                _serialFields.Children.Add(Row("Device", _device, "Speed", _baud));
                _serialFields.Children.Add(Row("Data bits", _dataBits, "Parity", _parity));
                _serialFields.Children.Add(Row("Stop bits", _stopBits, "Flow control", _flow));

                _tcpFields = new StackPanel { Spacing = 6 };
                _tcpFields.Children.Add(Row("Host", _host, "Port", _tcpPort));
                _tcpFields.Children.Add(_raw);

                _fileFields = new StackPanel { Spacing = 6 };
                _fileFields.Children.Add(Row("Path", _path, null, null));

                _spec = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap, FontFamily = UiParts.MonoFont };
                _live = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap };
                _message = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap };

                Button apply = new Button { Content = "Apply" };
                apply.Click += (_, _) => _owner.Apply(this);
                Button disconnect = new Button { Content = "Disconnect" };
                disconnect.Click += (_, _) => _owner.Disconnect(this);
                StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                buttons.Children.Add(apply);
                buttons.Children.Add(disconnect);

                StackPanel card = new StackPanel { Spacing = 8 };
                card.Children.Add(new TextBlock { Text = Heading(port), Foreground = AccentBrush, TextWrapping = TextWrapping.Wrap });
                card.Children.Add(Row("Connect to", _kind, null, null));
                card.Children.Add(_serialFields);
                card.Children.Add(_tcpFields);
                card.Children.Add(_fileFields);
                card.Children.Add(_autoAttach);
                card.Children.Add(_spec);
                card.Children.Add(_live);
                card.Children.Add(buttons);
                card.Children.Add(_message);

                Border border = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Child = card };
                border.Bind(Border.BackgroundProperty, border.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
                Root = border;

                _kind.SelectionChanged += (_, _) => ShowFieldsForKind();
                _device.SelectionChanged += (_, _) => UpdateSpec();
                _baud.SelectionChanged += (_, _) => UpdateSpec();
                _dataBits.SelectionChanged += (_, _) => UpdateSpec();
                _parity.SelectionChanged += (_, _) => UpdateSpec();
                _stopBits.SelectionChanged += (_, _) => UpdateSpec();
                _flow.SelectionChanged += (_, _) => UpdateSpec();
                _host.TextChanged += (_, _) => UpdateSpec();
                _tcpPort.ValueChanged += (_, _) => UpdateSpec();
                _raw.IsCheckedChanged += (_, _) => UpdateSpec();
                _path.TextChanged += (_, _) => UpdateSpec();
                ShowFieldsForKind();
            }

            internal Border Root { get; }

            internal string PortName => _port.Name;

            /// <summary>
            /// The binding the card's fields describe.
            /// </summary>
            internal PortBinding Read()
            {
                return new PortBinding
                {
                    Kind = PortBinding.AllKinds[Math.Max(0, _kind.SelectedIndex)],
                    Device = Text(_device),
                    Baud = Number(Text(_baud), 9600),
                    DataBits = Number(Text(_dataBits), 8),
                    Parity = Text(_parity),
                    StopBits = Text(_stopBits),
                    Flow = Text(_flow),
                    Host = _host.Text ?? string.Empty,
                    TcpPort = (int)(_tcpPort.Value ?? 0),
                    Raw = _raw.IsChecked == true,
                    Path = _path.Text ?? string.Empty,
                    AutoAttach = _autoAttach.IsChecked == true,
                };
            }

            internal void SetMessage(string text, bool bad)
            {
                _message.Text = text;
                _message.Foreground = bad ? BadBrush : DimBrush;
            }

            /// <summary>
            /// Re-reads what the port is doing: which transports are on it, their state, and the
            /// counters that answer "is anything actually arriving".
            /// </summary>
            internal void RefreshLive(CharacterDeviceManager? devices)
            {
                if (devices == null)
                {
                    _live.Text = string.Empty;
                    return;
                }
                System.Text.StringBuilder text = new System.Text.StringBuilder();
                IReadOnlyList<CharacterDeviceManager.AttachedTransport> attached = devices.AttachedTransports;
                int found = 0;
                for (int i = 0; i < attached.Count; i++)
                {
                    if (!string.Equals(attached[i].Device.Name, _port.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (found > 0) text.Append("   ");
                    text.Append(attached[i].Transport.Name).Append(" — ").Append(attached[i].Transport.State);
                    found++;
                }
                if (found == 0)
                {
                    text.Append("Nothing attached.");
                }
                text.Append("   RX ").Append(_port.PendingInputCount.ToString(CultureInfo.InvariantCulture)).Append(" waiting");
                _live.Text = text.ToString();
            }

            private static string Heading(IMachineConsole port)
            {
                string kind = port.Kind.ToString();
                return port.BaudRate.HasValue
                    ? port.Name + " — " + kind + ", nominal " + port.BaudRate.Value.ToString(CultureInfo.InvariantCulture) + " baud"
                    : port.Name + " — " + kind;
            }

            private static string FriendlyKind(string kind)
            {
                switch (kind)
                {
                    case PortBinding.KindNone: return "Nothing";
                    case PortBinding.KindSerial: return "Serial port";
                    case PortBinding.KindTcpClient: return "TCP client (dial out)";
                    case PortBinding.KindTcpServer: return "TCP server (listen)";
                    case PortBinding.KindFile: return "File (read into the machine)";
                    case PortBinding.KindFileWrite: return "File (capture output)";
                    case PortBinding.KindModem: return "Hayes modem";
                    case PortBinding.KindNull: return "Nothing listening (drop output)";
                    case PortBinding.KindStdio: return "This program's console";
                    default: return kind;
                }
            }

            private static string[] SerialPortNames()
            {
                try
                {
                    return System.IO.Ports.SerialPort.GetPortNames();
                }
                catch
                {
                    // A platform without serial support still gets the rest of the window.
                    return Array.Empty<string>();
                }
            }

            private static ComboBox Choices(string[] items, string current, int width)
            {
                ComboBox box = new ComboBox { MinWidth = width };
                for (int i = 0; i < items.Length; i++)
                {
                    box.Items.Add(items[i]);
                }
                int index = Array.FindIndex(items, x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
                box.SelectedIndex = index >= 0 ? index : 0;
                return box;
            }

            private static string Text(ComboBox box)
            {
                object? value = box.SelectedItem;
                if (value != null) return value.ToString() ?? string.Empty;
                return box.IsEditable ? (box.Text ?? string.Empty) : string.Empty;
            }

            private static int Number(string text, int fallback)
            {
                return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
                    ? value
                    : fallback;
            }

            private static Control Row(string label, Control editor, string? label2, Control? editor2)
            {
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, MinWidth = 90 });
                row.Children.Add(editor);
                if (label2 != null && editor2 != null)
                {
                    row.Children.Add(new TextBlock { Text = label2, VerticalAlignment = VerticalAlignment.Center, MinWidth = 90, Margin = new Thickness(12, 0, 0, 0) });
                    row.Children.Add(editor2);
                }
                return row;
            }

            private void ShowFieldsForKind()
            {
                string kind = PortBinding.AllKinds[Math.Max(0, _kind.SelectedIndex)];
                _serialFields.IsVisible = kind == PortBinding.KindSerial;
                _tcpFields.IsVisible = kind == PortBinding.KindTcpClient || kind == PortBinding.KindTcpServer;
                _fileFields.IsVisible = kind == PortBinding.KindFile || kind == PortBinding.KindFileWrite;
                // A listening socket has no host to dial.
                if (_tcpFields.IsVisible)
                {
                    ((Control)_tcpFields.Children[0]).IsVisible = true;
                    _host.IsEnabled = kind == PortBinding.KindTcpClient;
                }
                UpdateSpec();
            }

            private void UpdateSpec()
            {
                PortBinding binding = Read();
                if (!binding.IsConnected)
                {
                    _spec.Text = "Not connected. console.attach can still put something on this port.";
                    _spec.Foreground = DimBrush;
                    return;
                }
                string spec;
                try
                {
                    spec = binding.ToSpec();
                }
                catch (InvalidOperationException ex)
                {
                    _spec.Text = ex.Message;
                    _spec.Foreground = BadBrush;
                    return;
                }
                bool ok = binding.Validate(out string? error);
                _spec.Text = ok
                    ? "console.attach " + _port.Name + " " + spec
                    : spec + "  —  " + error;
                _spec.Foreground = ok ? DimBrush : BadBrush;
            }
        }
    }
}
