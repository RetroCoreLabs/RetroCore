//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Desktop.Hosting.Config;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Per-machine Econet networking configuration window. Edits the machine's
    /// <see cref="EconetConfig"/> — whether to join an Econet UDP network at boot, this machine's
    /// station number, the AUN wire format, the local listen port, and the remote-station map — and
    /// hands the result back through <see cref="EconetSavedHandler"/> for the host to persist and apply.
    /// </summary>
    /// <remarks>
    /// Peers are edited in a grid (station, host, port, label). The port is the UDP envelope port —
    /// the AUN standard 32768 for RISC OS / BeebEm-AUN / PiEconetBridge hosts. A file server is just a
    /// peer (conventionally station 254); the Econet service port (&amp;99) is not configured here — it
    /// rides inside the AUN packets the machine sends.
    /// </remarks>
    public sealed class EconetConfigWindow : Window
    {
        /// <summary>
        /// Raised when the user saves a valid configuration. The host persists it and re-applies the link.
        /// </summary>
        /// <param name="config">
        /// The edited configuration.
        /// </param>
        public delegate void EconetSavedHandler(EconetConfig config);

        /// <summary>The AUN standard UDP port a new peer row defaults to (RISC OS / BeebEm-AUN / PiEconetBridge).</summary>
        private const int AunStandardPort = 32768;

        // ── Palette (matches MachineConfigWindow / RomConfigWindow) ──
        private static IBrush DimBrush => Themes.ThemeBrushes.SecondaryText;
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;
        private static IBrush BadBrush => Themes.ThemeBrushes.Error;

        private readonly EconetSavedHandler? _onSaved;
        private readonly CheckBox _enabled;
        private readonly NumericUpDown _station;
        private readonly ComboBox _format;
        private readonly NumericUpDown _listenPort;
        private readonly TextBox _subnet;
        private readonly NumericUpDown _subnetPort;
        private readonly ObservableCollection<EconetPeerRow> _peerRows = new ObservableCollection<EconetPeerRow>();
        private readonly DataGrid _peerGrid;
        private readonly TextBlock _status;

        /// <summary>
        /// Builds the Econet configuration window for a machine.
        /// </summary>
        /// <param name="saved">
        /// The previously-saved configuration, or <c>null</c> for a fresh machine.
        /// </param>
        /// <param name="machineDisplayName">
        /// A human-readable machine name shown in the title.
        /// </param>
        /// <param name="onSaved">
        /// Optional callback invoked with the edited configuration when the user saves.
        /// </param>
        public EconetConfigWindow(EconetConfig? saved, string machineDisplayName, EconetSavedHandler? onSaved)
        {
            _onSaved = onSaved;

            Title = "Econet — " + machineDisplayName;
            Width = 620;
            Height = 580;
            CanResize = true;

            _enabled = new CheckBox
            {
                Content = "Join an Econet UDP network at boot",
                IsChecked = saved?.Enabled ?? false,
            };

            _station = new NumericUpDown { Minimum = 1, Maximum = 254, Increment = 1, MinWidth = 120 };
            _station.Value = saved != null ? saved.Station : 1;

            _format = new ComboBox { MinWidth = 200 };
            _format.Items.Add("Aun");
            _format.Items.Add("BeebEmRaw");
            _format.SelectedIndex = string.Equals(saved?.WireFormat, "BeebEmRaw", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            _listenPort = new NumericUpDown { Minimum = 0, Maximum = 65535, Increment = 1, MinWidth = 140 };
            _listenPort.Value = saved != null ? saved.ListenPort : 0;

            _subnet = new TextBox { Text = saved?.Subnet ?? string.Empty, MinWidth = 200 };
            _subnetPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Increment = 1, MinWidth = 130 };
            _subnetPort.Value = (saved != null && saved.SubnetPort > 0) ? saved.SubnetPort : AunStandardPort;

            LoadPeerRows(saved?.Peers);
            _peerGrid = BuildPeerGrid();

            _status = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            StackPanel body = new StackPanel { Spacing = 12 };
            body.Children.Add(_enabled);
            body.Children.Add(Card("This station's number (1-254)", _station));
            body.Children.Add(Card("AUN wire format — Aun talks to RISC OS / BeebEm-AUN / PiEconetBridge / other emulators; BeebEmRaw is BeebEm native mode only", _format));
            body.Children.Add(Card("Local UDP listen port (0 = default 25232; the AUN standard is 32768)", _listenPort));
            body.Children.Add(BuildSubnetCard());
            body.Children.Add(BuildPeerCard());

            Button save = new Button { Content = "Save" };
            save.Click += OnSaveClicked;
            Button cancel = new Button { Content = "Cancel" };
            cancel.Click += (_, _) => Close();

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            footer.Children.Add(save);
            footer.Children.Add(cancel);
            footer.Children.Add(_status);

            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
            root.Children.Add(new TextBlock
            {
                Text = "Econet carried over AUN/UDP. Saved per machine; applied on save and at boot. " +
                       "A file server is just a peer (conventionally station 254) — point it at the server's host:port.",
                Foreground = DimBrush,
                TextWrapping = TextWrapping.Wrap,
            });
            root.Children.Add(new ScrollViewer { Content = body, Height = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(footer);
            Content = root;
        }

        // ── Private methods ──

        /// <summary>Wraps a labelled editor control in a bordered card.</summary>
        private Border Card(string label, Control editor)
        {
            StackPanel card = new StackPanel { Spacing = 6 };
            card.Children.Add(new TextBlock { Text = label, Foreground = AccentBrush, TextWrapping = TextWrapping.Wrap });
            card.Children.Add(editor);
            Border border = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Child = card,
            };
            // Themed card fill so the card follows the app theme variant (Dark/Light/Amber).
            border.Bind(Avalonia.Controls.Border.BackgroundProperty, border.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return border;
        }

        /// <summary>Builds the subnet auto-map card (base + port + the auto-station option).</summary>
        private Border BuildSubnetCard()
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = "base", Foreground = DimBrush, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(_subnet);
            row.Children.Add(new TextBlock { Text = "port", Foreground = DimBrush, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(_subnetPort);

            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(row);

            return Card("Subnet auto-map (optional, for REAL AUN peers on a LAN with distinct IPs — RISC OS / BeebEm / " +
                        "PiEconetBridge) — station N maps to <base>.N (e.g. 192.168.140.0). Leave blank for emulators on one " +
                        "host: there, set each peer explicitly below with its own host:port (the port distinguishes instances " +
                        "that share an IP).", panel);
        }

        /// <summary>Builds the peer-map card: the grid plus Add / Remove buttons.</summary>
        private Border BuildPeerCard()
        {
            Button add = new Button { Content = "Add peer" };
            add.Click += (_, _) => _peerRows.Add(new EconetPeerRow { Station = 254, Host = "127.0.0.1", Port = AunStandardPort });

            Button remove = new Button { Content = "Remove selected" };
            remove.Click += (_, _) =>
            {
                if (_peerGrid.SelectedItem is EconetPeerRow row)
                {
                    _peerRows.Remove(row);
                }
            };

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(add);
            buttons.Children.Add(remove);

            StackPanel card = new StackPanel { Spacing = 6 };
            card.Children.Add(new TextBlock
            {
                Text = "Remote stations — the file server and any peers this machine talks to:",
                Foreground = AccentBrush,
                TextWrapping = TextWrapping.Wrap,
            });
            card.Children.Add(_peerGrid);
            card.Children.Add(buttons);

            Border border = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Child = card,
            };
            // Themed card fill so the peer-map card follows the app theme variant (Dark/Light/Amber).
            border.Bind(Avalonia.Controls.Border.BackgroundProperty, border.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return border;
        }

        /// <summary>Builds the editable peer grid (station, host, port, label).</summary>
        private DataGrid BuildPeerGrid()
        {
            DataGrid grid = new DataGrid
            {
                ItemsSource = _peerRows,
                AutoGenerateColumns = false,
                CanUserResizeColumns = true,
                Height = 200,
                GridLinesVisibility = DataGridGridLinesVisibility.All,
                HeadersVisibility = DataGridHeadersVisibility.Column,
            };

            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Station",
                Binding = new Binding(nameof(EconetPeerRow.Station)) { Mode = BindingMode.TwoWay },
                Width = new DataGridLength(80),
            });
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Host / IP",
                Binding = new Binding(nameof(EconetPeerRow.Host)) { Mode = BindingMode.TwoWay },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            });
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "UDP port",
                Binding = new Binding(nameof(EconetPeerRow.Port)) { Mode = BindingMode.TwoWay },
                Width = new DataGridLength(90),
            });
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Label",
                Binding = new Binding(nameof(EconetPeerRow.Label)) { Mode = BindingMode.TwoWay },
                Width = new DataGridLength(150),
            });

            return grid;
        }

        /// <summary>Loads the saved peer map into the editable rows.</summary>
        private void LoadPeerRows(EconetPeerConfig[]? peers)
        {
            if (peers == null)
            {
                return;
            }
            for (int i = 0; i < peers.Length; i++)
            {
                EconetPeerConfig p = peers[i];
                _peerRows.Add(new EconetPeerRow { Station = p.Station, Host = p.Host, Port = p.Port, Label = p.Label });
            }
        }

        /// <summary>
        /// Validates the grid rows into a peer array, skipping blank rows. Returns <c>null</c> and sets
        /// <paramref name="error"/> on the first invalid row.
        /// </summary>
        private EconetPeerConfig[]? BuildPeers(out string? error)
        {
            error = null;
            List<EconetPeerConfig> list = new List<EconetPeerConfig>();
            for (int i = 0; i < _peerRows.Count; i++)
            {
                EconetPeerRow r = _peerRows[i];
                if (string.IsNullOrWhiteSpace(r.Host))
                {
                    continue;   // blank row — ignore
                }
                if (r.Station < 1 || r.Station > 254)
                {
                    error = "Row " + (i + 1) + ": station must be 1-254.";
                    return null;
                }
                if (r.Port < 1 || r.Port > 65535)
                {
                    error = "Row " + (i + 1) + ": port must be 1-65535.";
                    return null;
                }
                list.Add(new EconetPeerConfig
                {
                    Station = r.Station,
                    Host = r.Host.Trim(),
                    Port = r.Port,
                    Label = string.IsNullOrWhiteSpace(r.Label) ? null : r.Label!.Trim(),
                });
            }
            return list.ToArray();
        }

        /// <summary>Validates, builds the <see cref="EconetConfig"/>, fires the callback, and closes on success.</summary>
        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            // Commit any in-progress cell edit before reading the rows.
            _peerGrid.CommitEdit();

            string? error;
            EconetPeerConfig[]? peers = BuildPeers(out error);
            if (error != null)
            {
                _status.Foreground = BadBrush;
                _status.Text = error;
                return;
            }

            EconetConfig config = new EconetConfig
            {
                Enabled = _enabled.IsChecked == true,
                Station = _station.Value.HasValue ? (int)_station.Value.Value : 1,
                WireFormat = _format.SelectedIndex == 1 ? "BeebEmRaw" : "Aun",
                ListenPort = _listenPort.Value.HasValue ? (int)_listenPort.Value.Value : 0,
                Peers = (peers != null && peers.Length > 0) ? peers : null,
                Subnet = string.IsNullOrWhiteSpace(_subnet.Text) ? null : _subnet.Text!.Trim(),
                SubnetPort = _subnetPort.Value.HasValue ? (int)_subnetPort.Value.Value : AunStandardPort,
            };

            _onSaved?.Invoke(config);
            Close();
        }

        /// <summary>One editable row in the peer grid.</summary>
        private sealed class EconetPeerRow
        {
            /// <summary>Gets or sets the remote station number (1-254).</summary>
            /// <value>The peer station.</value>
            public int Station { get; set; } = 254;

            /// <summary>Gets or sets the host name or IP address.</summary>
            /// <value>The peer host.</value>
            public string Host { get; set; } = string.Empty;

            /// <summary>Gets or sets the UDP port (AUN standard 32768).</summary>
            /// <value>The peer UDP port.</value>
            public int Port { get; set; } = AunStandardPort;

            /// <summary>Gets or sets the optional label.</summary>
            /// <value>The peer label, or <c>null</c>.</value>
            public string? Label { get; set; }
        }
    }
}
