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
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Network;

using RetroIO.Network.Nat;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The editor of a <see cref="MachineOptionKind.PortForwards"/> option (<c>net-forward</c>): a
    /// table with one row per port forward of the built-in NAT and Add / Remove buttons.
    /// </summary>
    /// <remarks>
    /// <para>Each row is a protocol dropdown (TCP or UDP), a dropdown of this computer's addresses
    /// to listen on (all addresses first, the default; then this computer only; then each address
    /// of its adapters), the host port, the last host port of a range (empty for one port), the
    /// guest's address (empty for the first guest the NAT sees) and the guest's port. No row is a
    /// box to type the rule's text into (Ronny, 2026-11-06). The rule text, its reading and its
    /// checks are the NAT's reader, used through the shared <see cref="PortForwardOptions"/>; this class only draws the fields.</para>
    /// <para>Control names, for tests and automation, with NAME the option's name and N the row
    /// counted from 0: <c>option-NAME-add</c>, <c>option-NAME-rowN-protocol</c>,
    /// <c>-host-address</c>, <c>-host-port</c>, <c>-host-port-last</c>, <c>-guest-address</c>,
    /// <c>-guest-port</c>, <c>-remove</c> and <c>-problem</c> (why the row is not valid). The rows are
    /// drawn again, numbered by position, when one is added or removed.</para>
    /// </remarks>
    public sealed class PortForwardTableEditor : StackPanel
    {
        // ── Fields ──

        // The column widths of the header and of every row: one spec, parsed per grid (a
        // ColumnDefinitions belongs to one grid only).
        private const string ColumnSpec = "80,150,100,100,140,100,Auto";

        // The rows, in order.
        private readonly List<Row> _rows = new List<Row>();

        // The panel the rows are drawn in.
        private readonly StackPanel _rowPanel = new StackPanel { Spacing = 4 };

        // The listen addresses offered, every address first.
        private readonly List<string> _listenChoices;

        // The option's name, for the control names.
        private readonly string _prefix;

        // ── Constructors ──

        /// <summary>
        /// Builds the table, filled with the rules of a saved value.
        /// </summary>
        /// <param name="desc">The option.</param>
        /// <param name="current">The saved value: one rule per line (or separated by <c>;</c>).</param>
        /// <param name="name">
        /// What the names of the table's controls start with; null for the option's own name.
        /// </param>
        public PortForwardTableEditor(MachineOptionDescriptor desc, string current, string? name = null)
        {
            if (desc == null) throw new ArgumentNullException(nameof(desc));
            _prefix = name ?? "option-" + desc.Name;
            _listenChoices = PortForwardChoices.ListenAddresses();
            Spacing = 6;

            Grid header = new Grid { ColumnDefinitions = new ColumnDefinitions(ColumnSpec) };
            AddHeader(header, 0, "Protocol");
            AddHeader(header, 1, "Listen on");
            AddHeader(header, 2, "Host port");
            AddHeader(header, 3, "to port");
            AddHeader(header, 4, "Guest address");
            AddHeader(header, 5, "Guest port");
            Children.Add(header);
            Children.Add(_rowPanel);

            Button add = new Button { Name = _prefix + "-add", Content = "Add forward" };
            add.Click += (_, _) => AddRow(new Fields(PortForwardChoices.Tcp, PortForwardChoices.AllAddresses, 0, 0, "", 0));
            Children.Add(add);

            // A saved value that does not read is shown as far as it reads, and the reason is
            // shown under the table; saving then refuses it with the same reason.
            TextBlock problem = new TextBlock { Name = _prefix + "-problem", Foreground = Themes.ThemeBrushes.Error, TextWrapping = TextWrapping.Wrap };
            if (!PortForwardOptions.TryParseList(current, out List<NatPortForward> read, out string error))
            {
                problem.Text = "The saved forwards do not all read: " + error;
            }
            Children.Add(problem);
            List<Fields> rows = new List<Fields>(read.Count);
            for (int i = 0; i < read.Count; i++)
            {
                rows.Add(Fields.Of(read[i]));
            }
            Rebuild(rows);
        }

        // ── Properties ──

        /// <summary>Gets the number of rows.</summary>
        public int RowCount => _rows.Count;

        // ── Public methods ──

        /// <summary>
        /// Reads the table: one rule per row, in the full form, one per line, as the option's value
        /// is saved. A row that is not valid is still written, so saving refuses it by name.
        /// </summary>
        /// <returns>The value; empty when there are no rows.</returns>
        public string ReadValue()
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < _rows.Count; i++)
            {
                if (i > 0) text.Append(MachineOptionParser.RepeatableSeparator);
                text.Append(_rows[i].Read().ToText());
            }
            return text.ToString();
        }

        // ── Private methods ──

        private static void AddHeader(Grid header, int column, string text)
        {
            TextBlock label = new TextBlock { Text = text, Foreground = Themes.ThemeBrushes.SecondaryText, Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetColumn(label, column);
            header.Children.Add(label);
        }

        private static NumericUpDown PortField(int value, string watermark)
        {
            NumericUpDown field = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 65535,
                Increment = 1,
                FormatString = "0",
                ParsingNumberStyle = NumberStyles.None,
                PlaceholderText = watermark,
                Margin = new Thickness(0, 0, 6, 0),
            };
            if (value >= 1 && value <= 65535)
            {
                field.Value = value;
            }
            return field;
        }

        private void AddRow(Fields rule)
        {
            List<Fields> rules = ReadRows();
            rules.Add(rule);
            Rebuild(rules);
        }

        private void RemoveRow(Row row)
        {
            List<Fields> rules = ReadRows();
            rules.RemoveAt(_rows.IndexOf(row));
            Rebuild(rules);
        }

        private List<Fields> ReadRows()
        {
            List<Fields> rules = new List<Fields>(_rows.Count + 1);
            for (int i = 0; i < _rows.Count; i++)
            {
                rules.Add(_rows[i].Read());
            }
            return rules;
        }

        // Draws the rows again, named by position. (Avalonia refuses a new name once a control
        // is styled, so the rows after a removed one cannot simply be renamed.)
        private void Rebuild(List<Fields> rules)
        {
            _rows.Clear();
            _rowPanel.Children.Clear();
            for (int i = 0; i < rules.Count; i++)
            {
                Row row = new Row(this, rules[i], _prefix + "-row" + i.ToString(CultureInfo.InvariantCulture));
                _rows.Add(row);
                _rowPanel.Children.Add(row.Panel);
            }
        }

        // ── Nested types ──

        /// <summary>
        /// What one row holds, as typed: kept as fields (not as a read rule), so a row that is not
        /// valid yet keeps what was typed when the rows are drawn again.
        /// </summary>
        private sealed class Fields
        {
            public Fields(string protocol, string hostAddress, int hostPort, int hostPortLast, string guestAddress, int guestPort)
            {
                Protocol = protocol;
                HostAddress = hostAddress;
                HostPort = hostPort;
                HostPortLast = hostPortLast;
                GuestAddress = guestAddress;
                GuestPort = guestPort;
            }

            public string Protocol { get; }

            public string HostAddress { get; }

            public int HostPort { get; }

            public int HostPortLast { get; }

            public string GuestAddress { get; }

            public int GuestPort { get; }

            // The fields of a rule the NAT's reader read.
            public static Fields Of(NatPortForward rule)
            {
                return new Fields(PortForwardOptions.ProtocolText(rule), rule.ListenAddress.ToString(), rule.HostPortFirst,
                    rule.HostPortLast, PortForwardOptions.GuestText(rule), rule.GuestPortFirst);
            }

            // The rule text, for the NAT's reader (PortForwardOptions.Compose checks nothing).
            public string ToText()
            {
                return PortForwardOptions.Compose(Protocol, HostAddress, HostPort, HostPortLast, GuestAddress, GuestPort);
            }
        }

        /// <summary>One row of the table: the fields of one rule.</summary>
        private sealed class Row
        {
            private readonly ComboBox _protocol = new ComboBox { Margin = new Thickness(0, 0, 6, 0) };
            private readonly ComboBox _hostAddress = new ComboBox { Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            private readonly NumericUpDown _hostPort;
            private readonly NumericUpDown _hostPortLast;
            private readonly TextBox _guestAddress;
            private readonly NumericUpDown _guestPort;
            private readonly Button _remove = new Button { Content = "Remove" };
            private readonly TextBlock _problem = new TextBlock { TextWrapping = TextWrapping.Wrap };

            public Row(PortForwardTableEditor owner, Fields rule, string name)
            {
                _protocol.Items.Add("tcp");
                _protocol.Items.Add("udp");
                _protocol.SelectedIndex = rule.Protocol == PortForwardChoices.Udp ? 1 : 0;

                for (int i = 0; i < owner._listenChoices.Count; i++)
                {
                    _hostAddress.Items.Add(ListenLabel(owner._listenChoices[i]));
                }
                int listen = owner._listenChoices.IndexOf(rule.HostAddress);
                if (listen < 0)
                {
                    // A saved address this computer does not have now (an unplugged adapter) is
                    // kept, so opening and saving the window never changes the rule quietly.
                    owner._listenChoices.Add(rule.HostAddress);
                    _hostAddress.Items.Add(ListenLabel(rule.HostAddress));
                    listen = owner._listenChoices.Count - 1;
                }
                _hostAddress.SelectedIndex = listen;
                Choices = owner._listenChoices;

                _hostPort = PortField(rule.HostPort, "1 to 65535");
                _hostPortLast = PortField(rule.HostPortLast != rule.HostPort ? rule.HostPortLast : 0, "one port");
                _guestAddress = new TextBox { Text = rule.GuestAddress, PlaceholderText = "first guest seen", Margin = new Thickness(0, 0, 6, 0) };
                _guestPort = PortField(rule.GuestPort, "1 to 65535");
                _problem.Foreground = Themes.ThemeBrushes.Error;

                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(ColumnSpec) };
                Place(grid, _protocol, 0);
                Place(grid, _hostAddress, 1);
                Place(grid, _hostPort, 2);
                Place(grid, _hostPortLast, 3);
                Place(grid, _guestAddress, 4);
                Place(grid, _guestPort, 5);
                Place(grid, _remove, 6);
                Panel = new StackPanel { Spacing = 2 };
                Panel.Children.Add(grid);
                Panel.Children.Add(_problem);

                _remove.Click += (_, _) => owner.RemoveRow(this);
                // Checked as it is changed: the reason shows under the row while it is not valid.
                // (A property change, not TextChanged / ValueChanged: those are posted later.)
                _protocol.SelectionChanged += (_, _) => Check();
                _hostAddress.SelectionChanged += (_, _) => Check();
                _hostPort.PropertyChanged += (_, change) => { if (change.Property == NumericUpDown.ValueProperty) Check(); };
                _hostPortLast.PropertyChanged += (_, change) => { if (change.Property == NumericUpDown.ValueProperty) Check(); };
                _guestPort.PropertyChanged += (_, change) => { if (change.Property == NumericUpDown.ValueProperty) Check(); };
                _guestAddress.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Check(); };
                Name(name);
                Check();
            }

            public StackPanel Panel { get; }

            // The listen addresses, in the order of the dropdown's entries.
            private List<string> Choices { get; }

            public Fields Read()
            {
                int listen = _hostAddress.SelectedIndex;
                return new Fields(
                    _protocol.SelectedIndex == 1 ? PortForwardChoices.Udp : PortForwardChoices.Tcp,
                    listen >= 0 && listen < Choices.Count ? Choices[listen] : PortForwardChoices.AllAddresses,
                    PortOf(_hostPort),
                    PortOf(_hostPortLast),
                    _guestAddress.Text ?? string.Empty,
                    PortOf(_guestPort));
            }

            private void Name(string prefix)
            {
                _protocol.Name = prefix + "-protocol";
                _hostAddress.Name = prefix + "-host-address";
                _hostPort.Name = prefix + "-host-port";
                _hostPortLast.Name = prefix + "-host-port-last";
                _guestAddress.Name = prefix + "-guest-address";
                _guestPort.Name = prefix + "-guest-port";
                _remove.Name = prefix + "-remove";
                _problem.Name = prefix + "-problem";
            }

            private static int PortOf(NumericUpDown field) => field.Value.HasValue ? (int)field.Value.Value : 0;

            private static string ListenLabel(string address)
            {
                if (address == PortForwardChoices.AllAddresses) return "All addresses";
                if (address == PortForwardChoices.ThisComputerOnly) return "This computer only (127.0.0.1)";
                return address;
            }

            private static void Place(Grid grid, Control control, int column)
            {
                Grid.SetColumn(control, column);
                grid.Children.Add(control);
            }

            private void Check()
            {
                // Read by the NAT's own reader, so the reason is the one the NAT gives.
                _problem.Text = NatPortForward.TryParse(Read().ToText(), out _, out string error) ? string.Empty : error;
            }
        }
    }
}
