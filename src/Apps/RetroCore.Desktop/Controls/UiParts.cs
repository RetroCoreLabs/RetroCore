//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The small building blocks every code-built window uses: the monospace font, captions, value
    /// text, section titles, themed cards and label/value grids.
    /// </summary>
    /// <remarks>
    /// One copy, so every window looks the same and a change of font or spacing is made once. Each
    /// brush is read from <see cref="Themes.ThemeBrushes"/> when the part is built, never captured in
    /// a static field, so a part built after a theme change follows the new theme.
    /// </remarks>
    public static class UiParts
    {
        /// <summary>
        /// The monospace font used for addresses, values and dumps.
        /// </summary>
        public static readonly FontFamily MonoFont = new FontFamily("Consolas, Menlo, monospace");

        /// <summary>
        /// Space between a section card and the next one.
        /// </summary>
        public const double SectionSpacing = 10;

        /// <summary>
        /// Builds a dim caption.
        /// </summary>
        /// <param name="text">
        /// The caption text.
        /// </param>
        /// <param name="margin">
        /// A uniform margin; 0 by default.
        /// </param>
        /// <returns>
        /// The text block, centred vertically and in the secondary text colour.
        /// </returns>
        public static TextBlock Caption(string text, double margin = 0)
        {
            return new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                Margin = new Thickness(margin),
            };
        }

        /// <summary>
        /// Builds monospace value text in the primary text colour.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <returns>
        /// The text block.
        /// </returns>
        public static TextBlock Mono(string text)
        {
            return Mono(text, Themes.ThemeBrushes.PrimaryText);
        }

        /// <summary>
        /// Builds monospace value text in a given colour.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="brush">
        /// The text colour.
        /// </param>
        /// <returns>
        /// The text block.
        /// </returns>
        public static TextBlock Mono(string text, IBrush brush)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = MonoFont,
                Foreground = brush,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        /// <summary>
        /// Builds a dim monospace caption, for labels that sit beside hexadecimal values.
        /// </summary>
        /// <param name="text">
        /// The caption text.
        /// </param>
        /// <returns>
        /// The text block in the secondary text colour.
        /// </returns>
        public static TextBlock MonoCaption(string text)
        {
            return Mono(text, Themes.ThemeBrushes.SecondaryText);
        }

        /// <summary>
        /// Builds a section title.
        /// </summary>
        /// <param name="text">
        /// The title.
        /// </param>
        /// <returns>
        /// A semibold text block in the primary text colour.
        /// </returns>
        public static TextBlock SectionTitle(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeight.SemiBold,
                Foreground = Themes.ThemeBrushes.PrimaryText,
                Margin = new Thickness(0, 0, 0, 6),
            };
        }

        /// <summary>
        /// Wraps content in a themed section card.
        /// </summary>
        /// <param name="child">
        /// The card's content.
        /// </param>
        /// <returns>
        /// A rounded border on the section background with the theme's border colour.
        /// </returns>
        public static Border Card(Control child)
        {
            return new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10),
                Margin = new Thickness(0, 0, 0, SectionSpacing),
                Child = child,
            };
        }

        /// <summary>
        /// Puts <paramref name="caption"/> and <paramref name="value"/> in row <paramref name="row"/> of the two-column facts grid <paramref name="grid"/>.
        /// </summary>
        /// <param name="grid">
        /// The grid; it needs a row for <paramref name="row"/> and columns for the pair.
        /// </param>
        /// <param name="row">
        /// The row index.
        /// </param>
        /// <param name="caption">
        /// The caption text.
        /// </param>
        /// <param name="value">
        /// The value control.
        /// </param>
        /// <param name="column">
        /// The caption's column; the value goes in the next one.
        /// </param>
        public static void AddFact(Grid grid, int row, string caption, Control value, int column = 0)
        {
            TextBlock c = Caption(caption);
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, column + 1);
            grid.Children.Add(c);
            grid.Children.Add(value);
        }

        /// <summary>
        /// Builds a label/value grid from <paramref name="details"/>, such as a cartridge's.
        /// </summary>
        /// <param name="details">
        /// The details, in display order.
        /// </param>
        /// <returns>
        /// A grid with the labels on the left and the values wrapped on the right.
        /// </returns>
        public static Grid DetailGrid(IReadOnlyList<CartridgeDetail> details)
        {
            Grid grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowSpacing = 4,
                ColumnSpacing = 14,
            };
            for (int i = 0; i < details.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                TextBlock value = Mono(details[i].Value);
                value.TextWrapping = TextWrapping.Wrap;
                AddFact(grid, i, details[i].Label, value);
            }
            return grid;
        }
    }
}
