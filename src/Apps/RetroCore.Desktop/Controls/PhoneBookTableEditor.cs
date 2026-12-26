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
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The editor of a <see cref="MachineOptionKind.PhoneBook"/> option (<c>modem-phonebook</c>): a
    /// table with one row per phone book entry and Add / Remove buttons.
    /// </summary>
    /// <remarks>
    /// <para>Each row is the telephone number, the host to call and its TCP port: one field each,
    /// never a box to type the entry's text into (no text boxes for structured settings). The entry
    /// text, its reading and its checks are <see cref="ModemPhoneBook"/>'s, the one reader every
    /// modem uses; this class only draws the fields.</para>
    /// <para>Control names, for tests and automation, with NAME the option's name and N the row
    /// counted from 0: <c>option-NAME-add</c>, <c>option-NAME-rowN-number</c>, <c>-host</c>,
    /// <c>-port</c>, <c>-remove</c> and <c>-problem</c> (why the row is not valid). The rows are
    /// drawn again, numbered by position, when one is added or removed.</para>
    /// </remarks>
    public sealed class PhoneBookTableEditor : StackPanel
    {
        // ── Fields ──

        // The column widths of the header and of every row: one spec, parsed per grid (a
        // ColumnDefinitions belongs to one grid only).
        private const string ColumnSpec = "160,200,100,Auto";

        // The rows, in order.
        private readonly List<Row> _rows = new List<Row>();

        // The panel the rows are drawn in.
        private readonly StackPanel _rowPanel = new StackPanel { Spacing = 4 };

        // The option's name, for the control names.
        private readonly string _prefix;

        // ── Constructors ──

        /// <summary>
        /// Builds the table, filled with the entries of a saved value.
        /// </summary>
        /// <param name="desc">The option.</param>
        /// <param name="current">The saved value: one entry per line (or separated by <c>;</c>).</param>
        public PhoneBookTableEditor(MachineOptionDescriptor desc, string current)
        {
            if (desc == null) throw new ArgumentNullException(nameof(desc));
            _prefix = "option-" + desc.Name;
            Spacing = 6;

            Grid header = new Grid { ColumnDefinitions = new ColumnDefinitions(ColumnSpec) };
            AddHeader(header, 0, "Telephone number");
            AddHeader(header, 1, "Calls host");
            AddHeader(header, 2, "TCP port");
            Children.Add(header);
            Children.Add(_rowPanel);

            Button add = new Button { Name = _prefix + "-add", Content = "Add number" };
            add.Click += (_, _) => AddRow(new Fields(string.Empty, "127.0.0.1", 0));
            Children.Add(add);

            // A saved value that does not read is shown as far as it reads, and the reason is
            // shown under the table; saving then refuses it with the same reason.
            TextBlock problem = new TextBlock { Name = _prefix + "-problem", Foreground = Themes.ThemeBrushes.Error, TextWrapping = TextWrapping.Wrap };
            if (!ModemPhoneBook.TryParse(current, out ModemPhoneBook read, out string error))
            {
                problem.Text = "The saved phone book does not all read: " + error;
            }
            Children.Add(problem);
            List<Fields> rows = new List<Fields>(read.Count);
            for (int i = 0; i < read.Count; i++)
            {
                read.GetEntry(i, out string number, out string host, out int port);
                rows.Add(new Fields(number, host, port));
            }
            Rebuild(rows);
        }

        // ── Properties ──

        /// <summary>Gets the number of rows.</summary>
        public int RowCount => _rows.Count;

        // ── Public methods ──

        /// <summary>
        /// Reads the table: one entry per row, one per line, as the option's value is saved. A row
        /// that is not valid is still written, so saving refuses it by name.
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

        private void AddRow(Fields entry)
        {
            List<Fields> entries = ReadRows();
            entries.Add(entry);
            Rebuild(entries);
        }

        private void RemoveRow(Row row)
        {
            List<Fields> entries = ReadRows();
            entries.RemoveAt(_rows.IndexOf(row));
            Rebuild(entries);
        }

        private List<Fields> ReadRows()
        {
            List<Fields> entries = new List<Fields>(_rows.Count + 1);
            for (int i = 0; i < _rows.Count; i++)
            {
                entries.Add(_rows[i].Read());
            }
            return entries;
        }

        // Draws the rows again, named by position. (Avalonia refuses a new name once a control
        // is styled, so the rows after a removed one cannot simply be renamed.)
        private void Rebuild(List<Fields> entries)
        {
            _rows.Clear();
            _rowPanel.Children.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                Row row = new Row(this, entries[i], _prefix + "-row" + i.ToString(CultureInfo.InvariantCulture));
                _rows.Add(row);
                _rowPanel.Children.Add(row.Panel);
            }
        }

        // ── Nested types ──

        /// <summary>
        /// What one row holds, as typed, so a row that is not valid yet keeps what was typed when
        /// the rows are drawn again.
        /// </summary>
        private sealed class Fields
        {
            public Fields(string number, string host, int port)
            {
                Number = number;
                Host = host;
                Port = port;
            }

            public string Number { get; }

            public string Host { get; }

            public int Port { get; }

            // The entry text, for ModemPhoneBook's reader (Compose checks nothing).
            public string ToText()
            {
                return ModemPhoneBook.Compose(Number, Host, Port);
            }
        }

        /// <summary>One row of the table: the fields of one entry.</summary>
        private sealed class Row
        {
            private readonly TextBox _number;
            private readonly TextBox _host;
            private readonly NumericUpDown _port;
            private readonly Button _remove = new Button { Content = "Remove" };
            private readonly TextBlock _problem = new TextBlock { TextWrapping = TextWrapping.Wrap };

            public Row(PhoneBookTableEditor owner, Fields entry, string name)
            {
                _number = new TextBox { Text = entry.Number, PlaceholderText = "for example 5551234", Margin = new Thickness(0, 0, 6, 0) };
                _host = new TextBox { Text = entry.Host, PlaceholderText = "host name or address", Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                _port = new NumericUpDown
                {
                    Minimum = 1,
                    Maximum = 65535,
                    Increment = 1,
                    FormatString = "0",
                    ParsingNumberStyle = NumberStyles.None,
                    PlaceholderText = "1 to 65535",
                    Margin = new Thickness(0, 0, 6, 0),
                };
                if (entry.Port >= 1 && entry.Port <= 65535)
                {
                    _port.Value = entry.Port;
                }
                _problem.Foreground = Themes.ThemeBrushes.Error;

                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(ColumnSpec) };
                Place(grid, _number, 0);
                Place(grid, _host, 1);
                Place(grid, _port, 2);
                Place(grid, _remove, 3);
                Panel = new StackPanel { Spacing = 2 };
                Panel.Children.Add(grid);
                Panel.Children.Add(_problem);

                _remove.Click += (_, _) => owner.RemoveRow(this);
                // Checked as it is changed: the reason shows under the row while it is not valid.
                // (A property change, not TextChanged / ValueChanged: those are posted later.)
                _number.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Check(); };
                _host.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Check(); };
                _port.PropertyChanged += (_, change) => { if (change.Property == NumericUpDown.ValueProperty) Check(); };
                _number.Name = name + "-number";
                _host.Name = name + "-host";
                _port.Name = name + "-port";
                _remove.Name = name + "-remove";
                _problem.Name = name + "-problem";
                Check();
            }

            public StackPanel Panel { get; }

            public Fields Read()
            {
                return new Fields(
                    _number.Text ?? string.Empty,
                    _host.Text ?? string.Empty,
                    _port.Value.HasValue ? (int)_port.Value.Value : 0);
            }

            private static void Place(Grid grid, Control control, int column)
            {
                Grid.SetColumn(control, column);
                grid.Children.Add(control);
            }

            private void Check()
            {
                // Read by the phone book's own reader, so the reason is the one a modem gives.
                _problem.Text = ModemPhoneBook.TryParseEntry(Read().ToText(), out _, out _, out _, out string error) ? string.Empty : error;
            }
        }
    }
}
