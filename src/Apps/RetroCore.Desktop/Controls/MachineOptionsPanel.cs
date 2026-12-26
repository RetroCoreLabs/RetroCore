//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The options of one page of the machine settings window: one bordered card per option, with
    /// its name, its editor (<see cref="MachineOptionEditors"/>), its description and its default.
    /// </summary>
    /// <remarks>
    /// The window makes one of these for every page that shows options, from the options whose
    /// <see cref="MachineOptionDescriptor.Tab"/> names that page.
    /// </remarks>
    public sealed class MachineOptionsPanel : StackPanel
    {
        // ── Fields ──

        /// <summary>The options shown, in declaration order.</summary>
        private readonly List<MachineOptionDescriptor> _options = new List<MachineOptionDescriptor>();

        /// <summary>Parallel to <see cref="_options"/>: the reader of each option's editor.</summary>
        private readonly List<MachineOptionEditors.ValueReader> _readers = new List<MachineOptionEditors.ValueReader>();

        // ── Constructors ──

        /// <summary>
        /// Builds the panel with the options of one page.
        /// </summary>
        /// <param name="options">
        /// Every option of the machine; only those on <paramref name="tab"/> are shown.
        /// </param>
        /// <param name="tab">
        /// The page this panel is on.
        /// </param>
        /// <param name="savedValues">
        /// The saved values keyed by option name; an option without one shows its default.
        /// </param>
        public MachineOptionsPanel(IReadOnlyList<MachineOptionDescriptor> options, MachineOptionTab tab, IReadOnlyDictionary<string, string> savedValues)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            Spacing = 12;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Tab == tab)
                {
                    _options.Add(options[i]);
                    Children.Add(BuildOptionCard(options[i], savedValues));
                }
            }
        }

        // ── Properties ──

        /// <summary>
        /// Gets the number of options shown.
        /// </summary>
        public int Count => _options.Count;

        // ── Public methods ──

        /// <summary>
        /// Puts the value every editor shows into a map keyed by option name.
        /// </summary>
        /// <param name="values">
        /// The map to fill; an option's entry is replaced.
        /// </param>
        public void ReadInto(Dictionary<string, string> values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            for (int i = 0; i < _options.Count; i++)
            {
                values[_options[i].Name] = _readers[i]() ?? "";
            }
        }

        /// <summary>
        /// Picks the value an editor starts with: the saved value if there is one, else the
        /// option's default.
        /// </summary>
        /// <param name="desc">
        /// The option.
        /// </param>
        /// <param name="savedValues">
        /// The saved values keyed by option name; may be null.
        /// </param>
        /// <returns>
        /// The value to show.
        /// </returns>
        public static string InitialValue(MachineOptionDescriptor desc, IReadOnlyDictionary<string, string>? savedValues)
        {
            if (savedValues != null && savedValues.TryGetValue(desc.Name, out string? saved) && saved != null)
            {
                return saved;
            }
            return desc.Default ?? "";
        }

        /// <summary>Longest description shown under its setting, characters; a longer one is a tooltip.</summary>
        public const int LongestShownDescription = 600;

        // ── Private methods ──

        /// <summary>
        /// Builds one bordered card: option name, the editor control (pre-filled),
        /// and the description + default hint, and keeps the editor's reader.
        /// </summary>
        private Border BuildOptionCard(MachineOptionDescriptor desc, IReadOnlyDictionary<string, string> savedValues)
        {
            Control editor = MachineOptionEditors.Build(desc, InitialValue(desc, savedValues), out MachineOptionEditors.ValueReader reader);
            _readers.Add(reader);

            StackPanel card = new StackPanel { Spacing = 6 };

            StackPanel headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            headerRow.Children.Add(new TextBlock
            {
                Text = desc.Name,
                Foreground = Themes.ThemeBrushes.Accent,
                FontFamily = UiParts.MonoFont,
                FontWeight = FontWeight.Bold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (desc.RequiresReset)
            {
                headerRow.Children.Add(new TextBlock
                {
                    Text = "(reboot)",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            card.Children.Add(headerRow);
            card.Children.Add(editor);

            if (!string.IsNullOrEmpty(desc.Description) && desc.Description.Length > LongestShownDescription)
            {
                // A page of help (the S/370 device list, one text for every device type, 16 times on
                // the page) is not shown under the setting: hover the "?" to read it.
                TextBlock help = new TextBlock
                {
                    Text = "?",
                    Foreground = Themes.ThemeBrushes.Accent,
                    FontWeight = FontWeight.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTip.SetTip(help, new TextBlock { Text = desc.Description, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 });
                headerRow.Children.Add(help);
            }
            else if (!string.IsNullOrEmpty(desc.Description))
            {
                card.Children.Add(new TextBlock
                {
                    Text = desc.Description,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            if (!string.IsNullOrEmpty(desc.Default))
            {
                card.Children.Add(new TextBlock
                {
                    Text = "default: " + desc.Default,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    FontFamily = UiParts.MonoFont,
                });
            }

            // The theme's own section colour (the card used Fluent's CardBackgroundFillColorDefaultBrush
            // before 2026-11-18, which does not follow a RetroCore theme).
            return new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Child = card,
            };
        }
    }
}
