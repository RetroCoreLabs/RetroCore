//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using RetroCore.Desktop.Themes;
using RetroCore.Devices.S370.UnitRecord;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop
{
    /// <summary>
    /// View, Printer ports: every System/370 printer (1403, 3211) that sends its paper to a client
    /// on a TCP port, with an on/off switch and its status (off, listening, client connected, port in
    /// use, with the reason). The port and listen address come from the machine's device list and are
    /// changed in the machine settings; the switch opens or closes the port while the machine runs.
    /// </summary>
    public partial class PrinterPortsWindow : Window
    {
        /// <summary>The ports shown, in device-list order.</summary>
        private readonly List<S370PrinterPortService> _ports = new List<S370PrinterPortService>();

        /// <summary>The grid.</summary>
        private readonly DataGrid _grid;

        /// <summary>The empty-state text.</summary>
        private readonly TextBlock _empty;

        /// <summary>The status line at the bottom.</summary>
        private readonly TextBlock _status;

        /// <summary>True while the rows are being filled, so a switch set by the fill is not a click.</summary>
        private bool _filling;

        /// <summary>Designer / XAML constructor: no machine.</summary>
        public PrinterPortsWindow()
        {
            AvaloniaXamlLoader.Load(this);
            _grid = this.FindControl<DataGrid>("PortGrid")!;
            _empty = this.FindControl<TextBlock>("EmptyText")!;
            _status = this.FindControl<TextBlock>("Status")!;
            this.FindControl<Button>("CloseButton")!.Click += (_, _) => Close();
            Closed += OnClosed;
            Fill();
        }

        /// <summary>Builds the window for a machine.</summary>
        /// <param name="machine">The attached machine; anything but a System/370 shows the empty state.</param>
        public PrinterPortsWindow(object? machine)
            : this(machine is S370MachineBase s370 ? S370PrinterPortService.Of(s370.InstalledDevices) : new List<S370PrinterPortService>())
        {
        }

        /// <summary>Builds the window for a list of printer ports (the machine's, or a test's).</summary>
        /// <param name="ports">The ports, in the order to show them.</param>
        public PrinterPortsWindow(IReadOnlyList<S370PrinterPortService> ports)
            : this()
        {
            ArgumentNullException.ThrowIfNull(ports);
            for (int i = 0; i < ports.Count; i++)
            {
                _ports.Add(ports[i]);
                ports[i].Socket.StateChanged += OnStateChanged;
            }

            Fill();
        }

        /// <summary>Gets a value indicating whether the empty-state text shows instead of the grid.</summary>
        public bool EmptyStateShown => _empty.IsVisible;

        /// <summary>Gets the rows on show, for tests.</summary>
        public List<PrinterPortRow> Rows { get; } = new List<PrinterPortRow>();

        /// <summary>
        /// Switch a port on (start listening) or off (stop listening, drop the client). A port that
        /// cannot open shows "port in use" and why. Used by the switch and by tests.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="on">True to switch on.</param>
        public void Switch(PrinterPortRow row, bool on)
        {
            ArgumentNullException.ThrowIfNull(row);
            S370PrinterSocket socket = row.Service.Socket;
            if (on)
            {
                try
                {
                    socket.Start();
                    _status.Text = row.PrinterText + " listens on port " + socket.LocalPort.ToString(CultureInfo.InvariantCulture) + ".";
                }
                catch (InvalidOperationException ex)
                {
                    // The port says why in its state; the line below says it too.
                    _status.Text = ex.Message;
                }
            }
            else
            {
                socket.SwitchOff();
                _status.Text = row.PrinterText + " is switched off: it does not listen, and the printer is not ready.";
            }

            Fill();
        }

        /// <summary>Fill the grid from the ports' current state.</summary>
        private void Fill()
        {
            _filling = true;
            Rows.Clear();
            for (int i = 0; i < _ports.Count; i++)
            {
                Rows.Add(new PrinterPortRow(_ports[i]));
            }

            _grid.ItemsSource = null;
            _grid.ItemsSource = Rows;
            _empty.IsVisible = Rows.Count == 0;
            _grid.IsVisible = Rows.Count != 0;
            _empty.Text = "No printer has a TCP port. Give a 1403 or 3211 a port in the machine settings, Cards tab, and start the machine.";
            _filling = false;
        }

        /// <summary>A port changed state, on any thread: fill again on the UI thread.</summary>
        private void OnStateChanged() => Dispatcher.UIThread.Post(Fill);

        /// <summary>The switch in a row was flipped by the user.</summary>
        /// <param name="sender">The switch.</param>
        /// <param name="e">Not used.</param>
        private void OnSwitchChanged(object? sender, RoutedEventArgs e)
        {
            if (_filling || sender is not ToggleSwitch toggle || toggle.DataContext is not PrinterPortRow row)
            {
                return;
            }

            bool on = toggle.IsChecked == true;
            if (on != row.IsOn)
            {
                Switch(row, on);
            }
        }

        /// <summary>Stop watching the ports.</summary>
        /// <param name="sender">Not used.</param>
        /// <param name="e">Not used.</param>
        private void OnClosed(object? sender, EventArgs e)
        {
            for (int i = 0; i < _ports.Count; i++)
            {
                _ports[i].Socket.StateChanged -= OnStateChanged;
            }
        }
    }

    /// <summary>One printer port as the grid shows it.</summary>
    public sealed class PrinterPortRow
    {
        /// <summary>Read a port's state now.</summary>
        /// <param name="service">The port.</param>
        public PrinterPortRow(S370PrinterPortService service)
        {
            Service = service;
            S370PrinterSocket socket = service.Socket;
            State = socket.State;
            int listening = socket.LocalPort;
            PortNumber = listening != 0 ? listening : socket.Port;
            PortText = socket.Port == 0 && listening == 0 ? "any free" : PortNumber.ToString(CultureInfo.InvariantCulture);
            ListenText = socket.Address.ToString();
            PrinterText = service.Kind + " at " + service.Address;
            Address = service.Address;
            switch (State)
            {
                case S370PrinterPortState.Listening:
                    StateText = "listening";
                    Detail = "no client; the printer is not ready";
                    break;
                case S370PrinterPortState.ClientConnected:
                    StateText = "client connected";
                    Detail = socket.ClientText;
                    break;
                case S370PrinterPortState.PortInUse:
                    StateText = "port in use";
                    Detail = socket.Reason;
                    break;
                default:
                    StateText = "off";
                    Detail = "not listening";
                    break;
            }
        }

        /// <summary>Gets the port.</summary>
        public S370PrinterPortService Service { get; }

        /// <summary>Gets the state when the row was read.</summary>
        public S370PrinterPortState State { get; }

        /// <summary>Gets a value indicating whether the port listens (with or without a client).</summary>
        public bool IsOn => State == S370PrinterPortState.Listening || State == S370PrinterPortState.ClientConnected;

        /// <summary>Gets the printer's device address.</summary>
        public string Address { get; }

        /// <summary>Gets the printer type and address, for example "1403 at 00E".</summary>
        public string PrinterText { get; }

        /// <summary>Gets the port number listened on, or asked for.</summary>
        public int PortNumber { get; }

        /// <summary>Gets the port as shown.</summary>
        public string PortText { get; }

        /// <summary>Gets the listen address.</summary>
        public string ListenText { get; }

        /// <summary>Gets the status word.</summary>
        public string StateText { get; }

        /// <summary>Gets the client's address, or why the port is not open.</summary>
        public string Detail { get; }

        /// <summary>Gets the badge colour, from the theme: green connected, accent listening, red port in use, grey off.</summary>
        public IBrush BadgeBrush => State switch
        {
            S370PrinterPortState.ClientConnected => ThemeBrushes.Success,
            S370PrinterPortState.Listening => ThemeBrushes.Accent,
            S370PrinterPortState.PortInUse => ThemeBrushes.Error,
            _ => ThemeBrushes.SecondaryText,
        };
    }
}
