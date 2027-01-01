//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Layout;

using RetroCore.Debugger.Dap.Protocol.Requests;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// Asks which debugger to connect to. With a program it is started there; without one the window joins the
    /// machine that runs.
    /// </summary>
    public sealed class ConnectDialog : DebuggerDialog
    {
        private static readonly string[] s_routes = { "Network", "Named pipe", "Unix socket" };

        private readonly DapSession _session;
        private readonly Grid _host;
        private readonly Grid _port;
        private readonly Grid _name;
        private readonly TextBlock _progress;
        private bool _closed;

        /// <summary>Builds the window.</summary>
        /// <param name="session">Makes the connection.</param>
        public ConnectDialog(DapSession session)
            : base("Connect")
        {
            _session = session;
            DebuggerPlace usual = new DebuggerPlace();
            RouteBox = new ComboBox { ItemsSource = s_routes, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            HostBox = Box("localhost", usual.Host);
            PortBox = Box(DapReader.Number(usual.Port), DapReader.Number(usual.Port));
            NameBox = Box(string.Empty, string.Empty);
            ProgramBox = Box("leave empty to join what runs", string.Empty);
            StopBox = new CheckBox { Content = "Do not start it yet", IsEnabled = false };

            AddRow("Connect by", RouteBox);
            _host = AddRow("Computer", HostBox);
            _port = AddRow("Port", PortBox);
            _name = AddRow("Name or path", NameBox);
            AddRow("Start program", ProgramBox);
            AddRow(string.Empty, StopBox);
            AddWords("RetroCore, nd100x and other emulators answer when their debug server is on. In RetroCore that is Settings, tab DAP.");
            _progress = AddWords(string.Empty);
            _progress.IsVisible = false;
            MainButton = AddButtons("Connect", Send);
            RouteBox.SelectionChanged += (_, _) => ShowRoute();
            ProgramBox.TextChanged += (_, _) => StopBox.IsEnabled = !string.IsNullOrWhiteSpace(ProgramBox.Text);
            Closed += (_, _) => _closed = true;
            Opened += (_, _) => HostBox.Focus();
            ShowRoute();
        }

        /// <summary>Gets the choice of network, pipe or socket.</summary>
        public ComboBox RouteBox { get; }

        /// <summary>Gets the box for the computer.</summary>
        public TextBox HostBox { get; }

        /// <summary>Gets the box for the port.</summary>
        public TextBox PortBox { get; }

        /// <summary>Gets the box for the pipe's name or the socket's path.</summary>
        public TextBox NameBox { get; }

        /// <summary>Gets the box for the program to start.</summary>
        public TextBox ProgramBox { get; }

        /// <summary>Gets the choice to load the program and stand still.</summary>
        public CheckBox StopBox { get; }

        /// <summary>Gets the button that connects.</summary>
        public Button MainButton { get; }

        private void ShowRoute()
        {
            bool network = RouteBox.SelectedIndex == 0;
            _host.IsVisible = network;
            _port.IsVisible = network;
            _name.IsVisible = !network;
        }

        private void Send()
        {
            DebuggerPlace place = new DebuggerPlace { Route = (DebuggerRoute)RouteBox.SelectedIndex, Host = (HostBox.Text ?? string.Empty).Trim(), Name = (NameBox.Text ?? string.Empty).Trim() };
            if (place.Route == DebuggerRoute.Network)
            {
                if (place.Host.Length == 0)
                {
                    Problem.Show("Say which computer.");
                    return;
                }
                if (!int.TryParse(PortBox.Text, out int port) || port < 1 || port > 65535)
                {
                    Problem.Show("The port is a number from 1 to 65535.");
                    return;
                }
                place.Port = port;
            }
            else if (place.Name.Length == 0)
            {
                Problem.Show(place.Route == DebuggerRoute.Pipe ? "Say the name of the pipe." : "Say the path of the socket.");
                return;
            }
            string program = (ProgramBox.Text ?? string.Empty).Trim();
            if (program.Length != 0) place.Launch = new LaunchRequest { Program = program, StopOnEntry = StopBox.IsChecked == true };

            Problem.Clear();
            MainButton.IsEnabled = false;
            _progress.Text = "Connecting to " + place + "…";
            _progress.IsVisible = true;
            _session.Connect(place, problem =>
            {
                MainButton.IsEnabled = true;
                _progress.IsVisible = false;
                if (problem.Length != 0) Problem.Show(problem);
                else if (!_closed) Close();
            });
        }
    }
}
