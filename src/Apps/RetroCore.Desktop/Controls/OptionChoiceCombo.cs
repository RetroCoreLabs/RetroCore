//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The dropdown for a machine option with a fixed set of values, showing each value with its
    /// plain-words description underneath.
    /// </summary>
    /// <remarks>
    /// Asked for 2026-10-26: the Sun-3 display dropdown listed <c>cgfour</c> and <c>cgsix</c>, and
    /// nobody who has not owned a Sun knows what those are. The texts come from
    /// <see cref="MachineOptionAttribute.ValueDescriptions"/>; a value without one shows the value
    /// alone, as before.
    /// </remarks>
    public static class OptionChoiceCombo
    {
        /// <summary>
        /// Builds the dropdown with every value of <paramref name="desc"/>.
        /// </summary>
        /// <param name="desc">
        /// The option; its <see cref="MachineOptionDescriptor.Values"/> become the entries.
        /// </param>
        /// <param name="current">
        /// The value to select; the first entry is selected when it matches none.
        /// </param>
        /// <returns>
        /// The dropdown. Read the chosen value back with <see cref="ReadValue"/>.
        /// </returns>
        public static ComboBox Build(MachineOptionDescriptor desc, string current)
        {
            ComboBox combo = new ComboBox
            {
                MinWidth = 220,
                MaxWidth = 560,
                ItemTemplate = BuildItemTemplate(),
            };

            int selected = -1;
            for (int i = 0; i < desc.Values.Count; i++)
            {
                combo.Items.Add(new OptionChoice(desc.Values[i], desc.ValueDescriptions[i], desc.ValueLabels[i]));
                if (string.Equals(desc.Values[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    selected = i;
                }
            }
            combo.SelectedIndex = selected >= 0 ? selected : (desc.Values.Count > 0 ? 0 : -1);
            return combo;
        }

        /// <summary>
        /// Builds the dropdown with every value of <paramref name="desc"/>, and the saved value too
        /// when it is not one of them (a network link such as tcp:HOST:PORT, typed on a command
        /// line). Without it, opening the window and saving changed the setting to the first entry.
        /// </summary>
        /// <param name="desc">
        /// The option; its <see cref="MachineOptionDescriptor.Values"/> become the entries.
        /// </param>
        /// <param name="current">
        /// The saved value; it is the one selected. Empty means that nothing is saved.
        /// </param>
        /// <returns>
        /// The dropdown. Read the chosen value back with <see cref="ReadValue"/>.
        /// </returns>
        public static ComboBox BuildKeepingSaved(MachineOptionDescriptor desc, string current)
        {
            ComboBox combo = Build(desc, current);
            bool known = current.Length == 0;
            for (int i = 0; i < desc.Values.Count; i++)
            {
                known |= string.Equals(desc.Values[i], current, StringComparison.OrdinalIgnoreCase);
            }
            if (!known)
            {
                combo.Items.Add(new OptionChoice(current, "Saved setting."));
                combo.SelectedIndex = combo.Items.Count - 1;
            }
            return combo;
        }

        /// <summary>
        /// Builds the dropdown from a list of entries that do not come from a machine option (for
        /// example the printer models a printer port can take).
        /// </summary>
        /// <param name="choices">
        /// The entries, in the order shown.
        /// </param>
        /// <param name="current">
        /// The value to select; the first entry is selected when it matches none.
        /// </param>
        /// <returns>
        /// The dropdown. Read the chosen value back with <see cref="ReadValue"/>.
        /// </returns>
        public static ComboBox BuildFromChoices(System.Collections.Generic.IReadOnlyList<OptionChoice> choices, string current)
        {
            ComboBox combo = new ComboBox
            {
                MinWidth = 220,
                MaxWidth = 560,
                ItemTemplate = BuildItemTemplate(),
            };

            int selected = -1;
            for (int i = 0; i < choices.Count; i++)
            {
                combo.Items.Add(choices[i]);
                if (string.Equals(choices[i].Value, current, StringComparison.OrdinalIgnoreCase))
                {
                    selected = i;
                }
            }
            combo.SelectedIndex = selected >= 0 ? selected : (choices.Count > 0 ? 0 : -1);
            return combo;
        }

        /// <summary>
        /// Gives the template that draws an <see cref="OptionChoice"/>, for every dropdown of choices.
        /// </summary>
        /// <returns>
        /// The template.
        /// </returns>
        /// <remarks>
        /// It must not reuse a drawn entry: <see cref="BuildItem"/> writes the texts in when it draws, so
        /// a reused one keeps the texts of the choice before, and the closed box shows the old choice.
        /// </remarks>
        internal static FuncDataTemplate<OptionChoice> BuildItemTemplate()
        {
            return new FuncDataTemplate<OptionChoice>(BuildItem, false);
        }

        /// <summary>
        /// Reads the chosen value out of a dropdown made by <see cref="Build"/>.
        /// </summary>
        /// <param name="combo">
        /// The dropdown.
        /// </param>
        /// <returns>
        /// The chosen value as the machine expects it, or an empty string when nothing is chosen.
        /// </returns>
        public static string ReadValue(ComboBox combo)
        {
            OptionChoice? choice = combo.SelectedItem as OptionChoice;
            return choice == null ? "" : choice.Value;
        }

        /// <summary>
        /// Draws one entry: its plain-words name (the value itself when it has none), and its
        /// description below it in the dim colour.
        /// </summary>
        /// <param name="choice">
        /// The entry.
        /// </param>
        /// <param name="scope">
        /// The name scope Avalonia passes to a template; not used.
        /// </param>
        /// <returns>
        /// The entry's control.
        /// </returns>
        internal static Control BuildItem(OptionChoice? choice, INameScope scope)
        {
            StackPanel panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 1 };
            if (choice == null) return panel;

            // A plain-words name is shown as ordinary text; a bare value (cgsix) keeps the fixed
            // font, so it reads as the word the machine takes.
            bool named = choice.Label.Length > 0 && choice.Label != choice.Value;
            TextBlock name = new TextBlock
            {
                // An empty value is a real choice (an option's "use the default"); show a word for
                // it so the entry is not a blank line.
                Text = named ? choice.Label : (choice.Value.Length == 0 ? "(default)" : choice.Value),
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };
            if (!named)
            {
                name.FontFamily = UiParts.MonoFont;
            }
            panel.Children.Add(name);
            if (choice.Description.Length > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = choice.Description,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            return panel;
        }

        /// <summary>
        /// One entry of the dropdown: a value and its description.
        /// </summary>
        public sealed class OptionChoice
        {
            /// <summary>
            /// Initializes a new <see cref="OptionChoice"/>.
            /// </summary>
            /// <param name="value">
            /// The value as the machine expects it.
            /// </param>
            /// <param name="description">
            /// The plain-words description; empty when there is none.
            /// </param>
            public OptionChoice(string value, string description)
                : this(value, description, "")
            {
            }

            /// <summary>
            /// Initializes a new <see cref="OptionChoice"/> with a plain-words name.
            /// </summary>
            /// <param name="value">
            /// The value as the machine expects it.
            /// </param>
            /// <param name="description">
            /// The plain-words description; empty when there is none.
            /// </param>
            /// <param name="label">
            /// The plain-words name shown in place of the value; empty to show the value.
            /// </param>
            public OptionChoice(string value, string description, string label)
            {
                Value = value;
                Description = description ?? "";
                Label = label ?? "";
            }

            /// <summary>
            /// The value as the machine expects it.
            /// </summary>
            public string Value { get; }

            /// <summary>
            /// The plain-words description; empty when there is none.
            /// </summary>
            public string Description { get; }

            /// <summary>
            /// The plain-words name shown in place of the value; empty, or the value itself, when
            /// there is none.
            /// </summary>
            public string Label { get; }

            /// <summary>
            /// Returns the value, so anything that prints the entry prints what the machine reads.
            /// </summary>
            /// <returns>
            /// <see cref="Value"/>.
            /// </returns>
            public override string ToString()
            {
                return Value;
            }
        }
    }
}
