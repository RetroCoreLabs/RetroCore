//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The recorders of the machine's buses, each under the bus it hangs on: a box that switches it, a field that
    /// sets what it records, and how much it holds. The same switch and filter as the commands bus.trace and
    /// bus.filter.
    /// </summary>
    public sealed class BusRecorderTree : UserControl
    {
        private readonly EmulationEngine _engine;
        private readonly string _only;
        private readonly StackPanel _panel = new StackPanel { Spacing = 8 };
        private readonly TextBlock _error;
        private readonly List<BusTraceTreeRow> _data = new List<BusTraceTreeRow>();
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<string> _texts = new List<string>();
        private bool _syncing;

        /// <summary>Makes the tree.</summary>
        /// <param name="engine">The engine with the machine.</param>
        /// <param name="only">The id of the one bus to show; empty for all.</param>
        public BusRecorderTree(EmulationEngine engine, string only)
        {
            _engine = engine;
            _only = only;
            _error = UiParts.Text(string.Empty, "ErrorPanelTextBrush");
            _error.TextWrapping = TextWrapping.Wrap;
            _error.TextTrimming = TextTrimming.None;
            _error.IsVisible = false;
            StackPanel root = new StackPanel { Spacing = 8 };
            root.Children.Add(_panel);
            root.Children.Add(_error);
            Content = root;
        }

        /// <summary>Gets every row in words, moved in by two spaces for each bus it hangs under.</summary>
        public IReadOnlyList<string> Texts => _texts;

        /// <summary>Gets why a filter was refused; empty when it was not.</summary>
        public string ErrorText => _error.Text ?? string.Empty;

        /// <summary>Tells whether a box is ticked.</summary>
        /// <param name="row">Which row.</param>
        /// <returns>True when it is.</returns>
        public bool IsTicked(int row) => _rows[row].Box.IsChecked == true;

        /// <summary>Ticks a box as the user does.</summary>
        /// <param name="row">Which row.</param>
        /// <param name="on">On or off.</param>
        public void Tick(int row, bool on) => _rows[row].Box.IsChecked = on;

        /// <summary>Gives what stands in a filter field.</summary>
        /// <param name="row">Which row.</param>
        /// <returns>The text.</returns>
        public string FilterField(int row) => _rows[row].Filter.Text ?? string.Empty;

        /// <summary>Types a filter and presses Enter, as the user does.</summary>
        /// <param name="row">Which row.</param>
        /// <param name="text">The filter.</param>
        public void TypeFilter(int row, string text)
        {
            _rows[row].Filter.Text = text;
            Apply(_rows[row]);
        }

        /// <summary>Reads the recorders. Called under the lock of the machine.</summary>
        /// <param name="machine">The machine; null for none.</param>
        public void Read(MachineBase? machine)
        {
            _data.Clear();
            if (machine == null) return;
            BusTraceTree.Read(machine.DebugBuses, _data);
            for (int i = _data.Count - 1; _only.Length > 0 && i >= 0; i--)
            {
                if (_data[i].Id != _only) _data.RemoveAt(i);
            }
        }

        /// <summary>Shows what was read.</summary>
        public void Draw()
        {
            bool same = _data.Count == _rows.Count;
            for (int i = 0; same && i < _data.Count; i++) same = _rows[i].Id == _data[i].Id;
            if (!same) Build();
            _syncing = true;
            _texts.Clear();
            for (int i = 0; i < _data.Count; i++)
            {
                BusTraceTreeRow data = _data[i];
                Row row = _rows[i];
                string counts = data.HasTrace
                    ? (data.IsTracing ? "on, " : "off, ") + Number(data.Count) + " kept, " + Number(data.Lost) + " lost"
                    : "no recorder yet";
                row.Counts.Text = counts;
                if (data.HasTrace)
                {
                    row.Box.IsChecked = data.IsTracing;
                    // A field the user types in, or one with a filter the bus refused, is left alone so it can be mended.
                    if (!row.Filter.IsFocused && !row.ShowsRefused(data.FilterText) && (row.Filter.Text ?? string.Empty) != data.FilterText)
                    {
                        row.Filter.Text = data.FilterText;
                    }
                }
                _texts.Add(new string(' ', 2 * data.Depth) + data.Entry.Name + ": " + counts);
            }
            _syncing = false;
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private void Build()
        {
            _panel.Children.Clear();
            _rows.Clear();
            for (int i = 0; i < _data.Count; i++)
            {
                BusTraceTreeRow data = _data[i];
                string name = data.Entry.Name;
                CheckBox box = new CheckBox { Content = "Record " + name, IsEnabled = data.HasTrace };
                ToolTip.SetTip(box, data.HasTrace
                    ? "Switch the recorder of " + name + " on or off (command bus.trace on|off " + data.Id + ")"
                    : name + " has no recorder yet");
                TextBox filter = new TextBox { PlaceholderText = data.HasTrace ? "everything" : string.Empty, IsEnabled = data.HasTrace, FontFamily = UiParts.MonoFont, FontSize = 11 };
                AutomationProperties.SetName(filter, "What " + name + " records");
                ToolTip.SetTip(filter, data.HasTrace ? "What the recorder takes: " + data.FilterHelp + " (command bus.filter)" : string.Empty);
                TextBlock counts = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
                StackPanel panel = new StackPanel { Spacing = 2, Margin = new Thickness(16 * data.Depth, 0, 0, 0) };
                panel.Children.Add(box);
                panel.Children.Add(filter);
                panel.Children.Add(counts);
                if (_only.Length > 0)
                {
                    // Alone there is room for the help itself.
                    TextBlock help = UiParts.Text("It takes: " + data.FilterHelp, "SecondaryTextBrush", 11);
                    help.TextWrapping = TextWrapping.Wrap;
                    help.TextTrimming = TextTrimming.None;
                    panel.Children.Add(help);
                }
                _panel.Children.Add(panel);

                Row row = new Row(data.Id, box, filter, counts);
                _rows.Add(row);
                box.IsCheckedChanged += (_, _) => Switch(row);
                filter.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        Apply(row);
                        e.Handled = true;
                    }
                };
                filter.LostFocus += (_, _) => Apply(row);
            }
        }

        private void Switch(Row row)
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (_syncing || machine == null) return;
            bool on = row.Box.IsChecked == true;
            _engine.Invoke(() => BusTraceTree.SetTracing(machine.DebugBuses, row.Id, on));
        }

        // A filter the bus refuses stays in the field so it can be mended, and the words under the tree say
        // why, and what the recorder goes on taking.
        private void Apply(Row row)
        {
            MachineBase? machine = _engine.CurrentMachine;
            string text = row.Filter.Text ?? string.Empty;
            string inForce = InForce(row.Id);
            if (_syncing || machine == null || (text == inForce && row.Refused == null)) return;
            bool taken = false;
            string error = string.Empty;
            _engine.Invoke(() => taken = BusTraceTree.TrySetFilter(machine.DebugBuses, row.Id, text, out error));
            row.SetRefused(taken ? null : text, inForce);
            _error.Text = taken ? string.Empty
                : row.Id + ": " + error + " Not changed: it goes on recording " + (inForce.Length > 0 ? "only " + inForce : "everything") + ".";
            _error.IsVisible = !taken;
            _engine.Invoke(() => Read(machine));
            Draw();
        }

        private string InForce(string id)
        {
            for (int i = 0; i < _data.Count; i++)
            {
                if (_data[i].Id == id) return _data[i].FilterText;
            }
            return string.Empty;
        }

        private sealed class Row
        {
            private string _inForce = string.Empty;

            public Row(string id, CheckBox box, TextBox filter, TextBlock counts)
            {
                Id = id;
                Box = box;
                Filter = filter;
                Counts = counts;
            }

            public string Id { get; }

            public CheckBox Box { get; }

            public TextBox Filter { get; }

            public TextBlock Counts { get; }

            // The typed filter the bus refused; null when it took the last one.
            public string? Refused { get; private set; }

            public void SetRefused(string? typed, string inForce)
            {
                Refused = typed;
                _inForce = inForce;
            }

            // True while the field still shows the refused text and nobody has set another filter.
            public bool ShowsRefused(string filterNow) => Refused != null && Filter.Text == Refused && filterNow == _inForce;
        }
    }
}
