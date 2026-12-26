//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections;

using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The building blocks the media picker's two tabs share: grid columns, section headings in
    /// the filter bar, the kind badge, toolbar buttons and the empty-list message.
    /// </summary>
    /// <remarks>
    /// Every brush is read from <see cref="Themes.ThemeBrushes"/> when the control is made, so the
    /// picker follows the theme the user picked. The badge colours are theme brushes too: Accent
    /// for a kind the row takes, the border grey for the rest.
    /// </remarks>
    public static class MediaPickerParts
    {
        /// <summary>
        /// The height of one row in the picker's grids.
        /// </summary>
        public const double RowHeight = 30.0;

        /// <summary>
        /// A grid column that shows one text property of the row, coloured by the row's
        /// <c>TextBrush</c>, and sorts by another property.
        /// </summary>
        /// <typeparam name="TRow">
        /// The row type.
        /// </typeparam>
        /// <param name="header">
        /// The column heading.
        /// </param>
        /// <param name="textPath">
        /// The property shown.
        /// </param>
        /// <param name="sortPath">
        /// The property a click on the heading sorts by (a number for sizes and years).
        /// </param>
        /// <param name="width">
        /// The column width.
        /// </param>
        /// <param name="alignRight">
        /// True for numbers.
        /// </param>
        /// <returns>
        /// The column.
        /// </returns>
        public static DataGridTemplateColumn TextColumn<TRow>(string header, string textPath, string sortPath, DataGridLength width, bool alignRight = false)
        {
            return new DataGridTemplateColumn
            {
                Header = header,
                Width = width,
                SortMemberPath = sortPath,
                CanUserSort = true,
                CanUserResize = true,
                CellTemplate = new FuncDataTemplate<TRow>((_, _) =>
                {
                    TextBlock t = new TextBlock
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(10, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left,
                    };
                    t.Bind(TextBlock.TextProperty, new Binding(textPath));
                    t.Bind(TextBlock.ForegroundProperty, new Binding("TextBrush"));
                    t.Bind(ToolTip.TipProperty, new Binding(textPath));
                    return t;
                }),
            };
        }

        /// <summary>
        /// The kind column: a small rounded badge with the row's <c>Kind</c> word, outlined in the
        /// row's <c>BadgeBrush</c>.
        /// </summary>
        /// <typeparam name="TRow">
        /// The row type.
        /// </typeparam>
        /// <param name="header">
        /// The column heading.
        /// </param>
        /// <param name="width">
        /// The column width.
        /// </param>
        /// <returns>
        /// The column.
        /// </returns>
        public static DataGridTemplateColumn BadgeColumn<TRow>(string header, double width)
        {
            return new DataGridTemplateColumn
            {
                Header = header,
                Width = new DataGridLength(width),
                SortMemberPath = "Kind",
                CanUserSort = true,
                CellTemplate = new FuncDataTemplate<TRow>((_, _) =>
                {
                    TextBlock text = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
                    text.Bind(TextBlock.TextProperty, new Binding("Kind"));
                    text.Bind(TextBlock.ForegroundProperty, new Binding("BadgeText"));
                    Border pill = new Border
                    {
                        CornerRadius = new CornerRadius(9),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(8, 1),
                        Margin = new Thickness(8, 0),
                        MinWidth = 64,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = text,
                    };
                    pill.Bind(Border.BorderBrushProperty, new Binding("BadgeBrush"));
                    pill.Bind(Border.BackgroundProperty, new Binding("BadgeFill"));
                    return pill;
                }),
            };
        }

        /// <summary>
        /// A read-only, single-selection grid with column headings, sortable, with the house row
        /// height and only horizontal lines.
        /// </summary>
        /// <returns>
        /// The grid, with no columns yet.
        /// </returns>
        public static DataGrid NewGrid()
        {
            DataGrid grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserSortColumns = true,
                CanUserResizeColumns = true,
                CanUserReorderColumns = false,
                SelectionMode = DataGridSelectionMode.Single,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                RowHeight = RowHeight,
                HorizontalGridLinesBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                BorderBrush = Themes.ThemeBrushes.Border,
                Background = Themes.ThemeBrushes.PanelBackground,
            };

            // The column headers take the section colour of the theme. Left alone, the dark
            // theme draws them pure black, a hard band above the rows (seen in the 2026-10-31
            // screenshots).
            Style header = new Style(x => x.OfType<DataGridColumnHeader>());
            header.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Themes.ThemeBrushes.SectionBackground));
            header.Setters.Add(new Setter(TemplatedControl.ForegroundProperty, Themes.ThemeBrushes.SecondaryText));
            grid.Styles.Add(header);
            return grid;
        }

        /// <summary>
        /// A sortable view over a grid's rows with no row current, so the grid starts with nothing
        /// selected.
        /// </summary>
        /// <remarks>
        /// A new <see cref="DataGridCollectionView"/> makes its first row current, and the grid
        /// selects the current row when it gets the view. In the picker that would choose a file
        /// the user never clicked (OK enabled at once) and, on the Online tab, ask the site for the
        /// first release's files. Measured 2026-10-31 by the OK-button test.
        /// </remarks>
        /// <param name="rows">
        /// The rows to show.
        /// </param>
        /// <returns>
        /// The view, positioned before its first row.
        /// </returns>
        public static DataGridCollectionView NewView(IEnumerable rows)
        {
            DataGridCollectionView view = new DataGridCollectionView(rows);
            view.MoveCurrentToPosition(-1);
            return view;
        }

        /// <summary>
        /// A small upper-case heading for a group in the filter bar or the details pane.
        /// </summary>
        /// <param name="text">
        /// The heading.
        /// </param>
        /// <returns>
        /// The text block.
        /// </returns>
        public static TextBlock GroupHeading(string text)
        {
            return new TextBlock
            {
                Text = text.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeight.Bold,
                LetterSpacing = 0.8,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                Margin = new Thickness(0, 14, 0, 6),
            };
        }

        /// <summary>
        /// A toolbar button with the house padding.
        /// </summary>
        /// <param name="caption">
        /// The caption.
        /// </param>
        /// <param name="accent">
        /// True for the one main action of a bar, drawn in the accent colour.
        /// </param>
        /// <returns>
        /// The button.
        /// </returns>
        public static Button ToolButton(string caption, bool accent = false)
        {
            Button b = new Button
            {
                Content = caption,
                Padding = new Thickness(14, 6),
                MinHeight = 32,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (accent)
            {
                b.Classes.Add("accent");
            }
            return b;
        }

        /// <summary>
        /// The message shown over an empty grid: a large symbol, a line saying what is missing,
        /// and a line saying what to do.
        /// </summary>
        /// <param name="symbol">
        /// The symbol.
        /// </param>
        /// <param name="headline">
        /// What is missing; can be changed later through the returned panel's first text block.
        /// </param>
        /// <param name="hint">
        /// What to do about it.
        /// </param>
        /// <returns>
        /// The panel, centred.
        /// </returns>
        public static StackPanel EmptyMessage(string symbol, string headline, string hint)
        {
            StackPanel panel = new StackPanel
            {
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 460,
                IsHitTestVisible = false,
            };
            panel.Children.Add(new TextBlock { Text = symbol, FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Themes.ThemeBrushes.SecondaryText });
            panel.Children.Add(new TextBlock { Text = headline, FontSize = 15, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Themes.ThemeBrushes.PrimaryText });
            panel.Children.Add(new TextBlock { Text = hint, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Themes.ThemeBrushes.SecondaryText });
            return panel;
        }

        /// <summary>
        /// A label and value pair for the details pane, on one line.
        /// </summary>
        /// <param name="label">
        /// The label.
        /// </param>
        /// <param name="value">
        /// The value text block, filled in by the caller.
        /// </param>
        /// <returns>
        /// The line.
        /// </returns>
        public static Grid Fact(string label, TextBlock value)
        {
            Grid line = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*"), Margin = new Thickness(0, 2) };
            TextBlock l = new TextBlock { Text = label, Foreground = Themes.ThemeBrushes.SecondaryText };
            value.TextWrapping = TextWrapping.Wrap;
            value.Foreground = Themes.ThemeBrushes.PrimaryText;
            Avalonia.Controls.Grid.SetColumn(value, 1);
            line.Children.Add(l);
            line.Children.Add(value);
            return line;
        }
    }
}
