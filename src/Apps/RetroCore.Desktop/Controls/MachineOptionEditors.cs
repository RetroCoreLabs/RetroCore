//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Network;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Builds the editor of one machine option (<see cref="MachineOptionDescriptor"/>) for the
    /// machine settings window: a dropdown, a tick box, a number field, a file path with Browse, or
    /// a dropdown plus one checked field per value the picked choice needs.
    /// </summary>
    /// <remarks>
    /// <para>Used by every page of the settings window that shows options
    /// (<see cref="MachineOptionsPanel"/>) and by the serial ports of the card list
    /// (<see cref="IsaSerialPortsPanel"/>), so an option looks and reads the same wherever it is
    /// shown.</para>
    /// <para>Control names, for tests and automation: the editor of an option is
    /// <c>option-NAME</c> (for a file, the path box), and a field of a choice that needs values is
    /// <c>option-NAME-CHOICE-PARAMETER</c>.</para>
    /// </remarks>
    public static class MachineOptionEditors
    {
        // ── Delegates ──

        /// <summary>
        /// Reads the current text of one option's editor.
        /// </summary>
        /// <returns>
        /// The option's value as text, as the command line takes it; empty when nothing is set.
        /// </returns>
        public delegate string ValueReader();

        /// <summary>
        /// Told that the user changed something in an editor.
        /// </summary>
        public delegate void EditorChangedHandler();

        // ── Properties ──

        private static IBrush BadBrush => Themes.ThemeBrushes.Error;

        // ── Public methods ──

        /// <summary>
        /// Builds the editor of an option, filled with a value.
        /// </summary>
        /// <param name="desc">
        /// The option.
        /// </param>
        /// <param name="current">
        /// The value to show.
        /// </param>
        /// <param name="reader">
        /// Gets the reader of the editor's value.
        /// </param>
        /// <returns>
        /// The editor.
        /// </returns>
        public static Control Build(MachineOptionDescriptor desc, string current, out ValueReader reader)
        {
            if (desc == null) throw new ArgumentNullException(nameof(desc));
            return Build(desc, current, "option-" + desc.Name, out reader);
        }

        /// <summary>
        /// Builds the editor of an option under a name of its own, for an option that is shown
        /// more than once (the network settings of each network card).
        /// </summary>
        /// <param name="desc">
        /// The option.
        /// </param>
        /// <param name="current">
        /// The value to show.
        /// </param>
        /// <param name="name">
        /// The control's name; the names of the fields of a table start with it.
        /// </param>
        /// <param name="reader">
        /// Gets the reader of the editor's value.
        /// </param>
        /// <returns>
        /// The editor.
        /// </returns>
        public static Control Build(MachineOptionDescriptor desc, string current, string name, out ValueReader reader)
        {
            if (desc == null) throw new ArgumentNullException(nameof(desc));
            if (desc.Kind == MachineOptionKind.PortForwards)
            {
                // The NAT's port forwards: a table of rows, never the multi-line box a repeatable
                // option otherwise gets.
                PortForwardTableEditor table = new PortForwardTableEditor(desc, current, name);
                reader = table.ReadValue;
                return table;
            }
            if (desc.Kind == MachineOptionKind.PhoneBook)
            {
                // The modems' phone book: a table of rows (number, host, port), never a text box.
                PhoneBookTableEditor book = new PhoneBookTableEditor(desc, current);
                reader = book.ReadValue;
                return book;
            }
            return desc.Repeatable
                ? BuildRepeatable(desc, current, name, out reader)
                : BuildScalar(desc, current, name, out reader);
        }

        /// <summary>
        /// Builds the editor for a choice whose entries need values of their own (a serial port's
        /// "Telnet server" needs a port number): a dropdown of the choices, and under it one field
        /// per value the picked choice needs (a number field for a number, a text box only for text),
        /// each checked as it is typed. Gives back a reader that
        /// builds the setting's text from the dropdown and the fields.
        /// </summary>
        /// <param name="desc">
        /// The option whose choices are drawn.
        /// </param>
        /// <param name="current">
        /// The setting's text to show.
        /// </param>
        /// <param name="namePrefix">
        /// The dropdown's name; each field is named after it.
        /// </param>
        /// <param name="onChanged">
        /// Told when the choice or a field changes; null when nobody asks.
        /// </param>
        /// <param name="reader">
        /// Gets the reader that builds the setting's text.
        /// </param>
        /// <returns>
        /// The editor.
        /// </returns>
        /// <remarks>
        /// <para>Ronny, 2026-11-06: a structured setting is never a box to type its text form into.
        /// The choices, their plain-words names and the fields come from the option's metadata
        /// (<see cref="MachineOptionDescriptor.ValueParameters"/>), so any machine's option of this
        /// kind is drawn the same way with no code here.</para>
        /// <para>Each choice keeps its own fields, so switching away and back keeps what was typed.
        /// The text (<c>tcp-server:2323</c>) is built by <see cref="MachineOptionChoiceText.Compose"/>
        /// and the saved text is split back into the fields by
        /// <see cref="MachineOptionChoiceText.TryDecompose"/>. A field that is not valid shows why
        /// under it, and saving is refused with the same message.</para>
        /// <para>Control names, for tests and automation: the dropdown is
        /// <c>option-NAME</c>, a field <c>option-NAME-CHOICE-PARAMETER</c> (for a serial port of
        /// an ISA card the dropdown is <c>isa-slotN-portM</c>, and its fields are named after it
        /// the same way).</para>
        /// </remarks>
        public static Control BuildChoice(
            MachineOptionDescriptor desc,
            string current,
            string namePrefix,
            EditorChangedHandler? onChanged,
            out ValueReader reader)
        {
            if (desc == null) throw new ArgumentNullException(nameof(desc));

            // The saved text, split into its choice and fields; text that does not read selects
            // the choice it names (or the first) with empty fields, and saving then says why.
            string[] currentFields;
            if (!MachineOptionChoiceText.TryDecompose(desc, current, out int currentChoice, out currentFields, out _))
            {
                currentFields = Array.Empty<string>();
            }

            ComboBox combo = OptionChoiceCombo.Build(desc, currentChoice >= 0 ? desc.Values[currentChoice] : desc.Default);
            combo.Name = namePrefix;

            StackPanel editor = new StackPanel { Spacing = 6 };
            editor.Children.Add(combo);

            // One panel of fields per choice; only the picked choice's panel is shown. A number is
            // a number field (whole numbers only, held to the parameter's range, such as a port
            // 1 to 65535); only text (a host name) is a text box.
            StackPanel[] panels = new StackPanel[desc.Values.Count];
            ValueReader[][] fields = new ValueReader[desc.Values.Count][];
            for (int c = 0; c < desc.Values.Count; c++)
            {
                IReadOnlyList<MachineOptionParameter> parameters = desc.ValueParameters[c];
                panels[c] = new StackPanel { Spacing = 4, IsVisible = false };
                fields[c] = new ValueReader[parameters.Count];
                for (int p = 0; p < parameters.Count; p++)
                {
                    MachineOptionParameter parameter = parameters[p];
                    string name = namePrefix + "-" + desc.Values[c] + "-" + parameter.Name;
                    string initialText = c == currentChoice && p < currentFields.Length ? currentFields[p] : "";
                    TextBlock problem = new TextBlock { Foreground = BadBrush, TextWrapping = TextWrapping.Wrap };
                    TextBlock label = new TextBlock
                    {
                        Text = parameter.Label,
                        MinWidth = 110,
                        VerticalAlignment = VerticalAlignment.Center,
                    };

                    // Checked as typed: the reason shows under the field while it is not valid.
                    // (A property change, not TextChanged / ValueChanged: those are posted later,
                    // and the check must hold the moment the value is set.)
                    Control field;
                    ValueReader read;
                    if (parameter.IsNumber)
                    {
                        NumericUpDown number = new NumericUpDown
                        {
                            Name = name,
                            Minimum = parameter.Min,
                            Maximum = parameter.Max,
                            Increment = 1,
                            FormatString = "0",
                            ParsingNumberStyle = System.Globalization.NumberStyles.None,
                            MinWidth = 160,
                            PlaceholderText = parameter.Min.ToString(System.Globalization.CultureInfo.InvariantCulture) + " to "
                                + parameter.Max.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        };
                        if (long.TryParse(initialText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long start))
                        {
                            number.Value = start;
                        }
                        read = () => number.Value.HasValue
                            ? ((long)number.Value.Value).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : "";
                        MachineOptionParameter checkedAs = parameter;
                        ValueReader readNumber = read;
                        number.PropertyChanged += (_, change) =>
                        {
                            if (change.Property == NumericUpDown.ValueProperty)
                            {
                                problem.Text = checkedAs.Validate(readNumber(), out string error) ? "" : error;
                                onChanged?.Invoke();
                            }
                        };
                        field = number;
                    }
                    else
                    {
                        TextBox box = new TextBox
                        {
                            Name = name,
                            Text = initialText,
                            MinWidth = 280,
                            PlaceholderText = parameter.Label,
                        };
                        read = () => box.Text ?? "";
                        MachineOptionParameter checkedAs = parameter;
                        box.PropertyChanged += (_, change) =>
                        {
                            if (change.Property == TextBox.TextProperty)
                            {
                                problem.Text = checkedAs.Validate(box.Text, out string error) ? "" : error;
                                onChanged?.Invoke();
                            }
                        };
                        field = box;
                        if (parameter.IsStationAddress)
                        {
                            // A network card's station address: a button makes a new one that
                            // keeps the maker's prefix (Ronny's request, 2026-11-18). Named
                            // option-NAME-CHOICE-PARAMETER-random.
                            Button random = new Button
                            {
                                Name = name + "-random",
                                Content = "New random address",
                                VerticalAlignment = VerticalAlignment.Center,
                            };
                            ToolTip.SetTip(random, "Keeps the maker's prefix and picks the other bytes at random.");
                            random.Click += (_, _) => box.Text = checkedAs.NewStationAddress(Random.Shared);
                            StackPanel withButton = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                            withButton.Children.Add(box);
                            withButton.Children.Add(random);
                            field = withButton;
                        }
                        else if (parameter.IsListenAddress)
                        {
                            // Where a server listens: a list of all, local and this computer's
                            // network cards by name fills the box (Ronny, 2026-12-10); an IPv4
                            // address can still be typed. Named option-NAME-CHOICE-PARAMETER-pick.
                            ComboBox pick = new ComboBox
                            {
                                Name = name + "-pick",
                                ItemsSource = HostListenAddresses.Choices(),
                                PlaceholderText = "Pick",
                                MinWidth = 160,
                                VerticalAlignment = VerticalAlignment.Center,
                            };
                            ToolTip.SetTip(pick, "all = every network card, local = this computer only, or a network card by name (its IPv4 addresses).");
                            pick.SelectionChanged += (_, _) =>
                            {
                                if (pick.SelectedItem is string chosen) box.Text = chosen;
                            };
                            StackPanel withPick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                            withPick.Children.Add(box);
                            withPick.Children.Add(pick);
                            field = withPick;
                        }
                    }
                    if (c == currentChoice && !parameter.Validate(read(), out string initial))
                    {
                        problem.Text = initial;
                    }

                    StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    row.Children.Add(label);
                    row.Children.Add(field);
                    panels[c].Children.Add(row);
                    panels[c].Children.Add(problem);
                    fields[c][p] = read;
                }
                editor.Children.Add(panels[c]);
            }

            void ShowPicked()
            {
                int picked = combo.SelectedIndex;
                for (int c = 0; c < panels.Length; c++)
                {
                    panels[c].IsVisible = c == picked && fields[c].Length > 0;
                }
            }
            combo.SelectionChanged += (_, _) =>
            {
                ShowPicked();
                onChanged?.Invoke();
            };
            ShowPicked();

            reader = () =>
            {
                int picked = combo.SelectedIndex;
                if (picked < 0)
                {
                    return "";
                }
                string[] values = new string[fields[picked].Length];
                for (int p = 0; p < values.Length; p++)
                {
                    values[p] = fields[picked][p]();
                }
                return MachineOptionChoiceText.Compose(desc, picked, values);
            };
            return editor;
        }

        // ── Private methods ──

        /// <summary>
        /// Builds the editor for a non-repeatable option.
        /// </summary>
        private static Control BuildScalar(MachineOptionDescriptor desc, string current, string name, out ValueReader reader)
        {
            // Suggestion options (a list the host fills at run time, like the real network
            // adapters) render as a plain dropdown of that list - not a box to type into, which
            // Ronny rejected 2026-10-29 ("use dropdown when there is limited choices"). Two extra
            // entries keep it honest: the option's empty default (e.g. "the first adapter"), and
            // the saved value when the host no longer has it (an unplugged adapter), so opening
            // and saving the window never silently changes the setting.
            if (desc.ValuesAreSuggestions)
            {
                ComboBox pick = new ComboBox
                {
                    Name = name,
                    MinWidth = 380,
                    MaxWidth = 560,
                    ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<OptionChoiceCombo.OptionChoice>(
                        OptionChoiceCombo.BuildItem, true),
                };
                int selected = -1;
                if (desc.Default.Length == 0)
                {
                    pick.Items.Add(new OptionChoiceCombo.OptionChoice("", "The default, as the description says."));
                    if (current.Length == 0) selected = 0;
                }
                for (int i = 0; i < desc.Values.Count; i++)
                {
                    // With its plain-words name when it has one (a ROM version: "Norwegian (325078-02)").
                    pick.Items.Add(new OptionChoiceCombo.OptionChoice(desc.Values[i], desc.ValueDescriptions[i], desc.ValueLabels[i]));
                    if (selected < 0 && string.Equals(desc.Values[i], current, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = pick.Items.Count - 1;
                    }
                }
                if (selected < 0 && current.Length > 0)
                {
                    // A saved ROM version whose file has gone is kept too; starting the machine then
                    // says which file is missing instead of quietly using another ROM.
                    pick.Items.Add(new OptionChoiceCombo.OptionChoice(current, "Saved setting; it is not there now (the device or file is missing)."));
                    selected = pick.Items.Count - 1;
                }
                pick.SelectedIndex = selected >= 0 ? selected : (pick.Items.Count > 0 ? 0 : -1);
                reader = () => OptionChoiceCombo.ReadValue(pick);
                return pick;
            }

            switch (desc.Kind)
            {
                case MachineOptionKind.Choice:
                {
                    return BuildChoice(desc, current, name, null, out reader);
                }

                case MachineOptionKind.Enum:
                {
                    // Each entry shows the value and, when the machine gave one, a plain-words
                    // description under it (what a "cgsix" is, for someone who has never seen one).
                    ComboBox combo = OptionChoiceCombo.BuildKeepingSaved(desc, current);
                    // Named like the other option editors, so a test (or a screen reader) finds it.
                    combo.Name = name;
                    reader = () => OptionChoiceCombo.ReadValue(combo);
                    return combo;
                }

                case MachineOptionKind.Bool:
                {
                    string onToken = desc.Values.Count > 0 ? desc.Values[0] : "true";
                    string offToken = desc.Values.Count > 1 ? desc.Values[1] : "false";
                    CheckBox check = new CheckBox
                    {
                        Name = name,
                        IsChecked = string.Equals(current, onToken, StringComparison.OrdinalIgnoreCase),
                        Content = onToken + " / " + offToken,
                    };
                    reader = () => (check.IsChecked == true) ? onToken : offToken;
                    return check;
                }

                case MachineOptionKind.Int:
                {
                    NumericUpDown nud = new NumericUpDown
                    {
                        Name = name,
                        MinWidth = 160,
                        Increment = 1,
                    };
                    if (desc.Min != long.MinValue) nud.Minimum = desc.Min;
                    if (desc.Max != long.MaxValue) nud.Maximum = desc.Max;
                    long parsed;
                    if (long.TryParse(current, out parsed)) nud.Value = parsed;
                    reader = () => nud.Value.HasValue ? ((long)nud.Value.Value).ToString() : "";
                    return nud;
                }

                case MachineOptionKind.File:
                {
                    TextBox path = new TextBox { Name = name, Text = current, MinWidth = 380 };
                    Button browse = new Button { Content = "Browse…" };
                    browse.Click += async (_, _) =>
                    {
                        IStorageProvider? storage = TopLevel.GetTopLevel(browse)?.StorageProvider;
                        if (storage == null) return;
                        IReadOnlyList<IStorageFile> picked = await storage.OpenFilePickerAsync(
                            new FilePickerOpenOptions { AllowMultiple = false, Title = "Select file for " + desc.Name });
                        if (picked != null && picked.Count > 0)
                        {
                            string? local = picked[0].TryGetLocalPath();
                            if (!string.IsNullOrEmpty(local)) path.Text = local;
                        }
                    };
                    StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    row.Children.Add(path);
                    row.Children.Add(browse);
                    reader = () => path.Text ?? "";
                    return row;
                }

                default:
                {
                    TextBox text = new TextBox { Name = name, Text = current, MinWidth = 280 };
                    reader = () => text.Text ?? "";
                    return text;
                }
            }
        }

        /// <summary>
        /// Builds a multi-line editor (one value per line) for a repeatable option.
        /// </summary>
        private static Control BuildRepeatable(MachineOptionDescriptor desc, string current, string name, out ValueReader reader)
        {
            TextBox box = new TextBox
            {
                Name = name,
                Text = current,
                AcceptsReturn = true,
                MinWidth = 380,
                Height = 90,
                TextWrapping = TextWrapping.NoWrap,
            };
            reader = () => box.Text ?? "";
            return box;
        }
    }
}
