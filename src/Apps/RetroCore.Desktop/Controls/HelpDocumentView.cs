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
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Machines.Base.Help;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Draws one help page: headings, paragraphs, lists, tables, code blocks with a Copy button, and links.
    /// </summary>
    /// <remarks>
    /// Every colour is bound to a theme resource, so an open page follows a change of theme.
    /// </remarks>
    public sealed class HelpDocumentView : StackPanel
    {
        // House UI guide section 10: 20 for the page heading, 15 for a section, 13 for the text.
        private const double PageHeadingSize = 20;
        private const double SectionHeadingSize = 15;
        private const double TextSize = 13;
        private const double CodeSize = 12;

        private const double BlockGap = 12;
        private const double ItemGap = 4;
        private const double ListIndent = 24;

        // A column whose longest cell is at most this many characters takes the width it needs; the wider ones share the rest.
        private const int NarrowColumnCharacters = 22;

        private readonly Dictionary<string, Control> _headings = new Dictionary<string, Control>(StringComparer.Ordinal);

        /// <summary>
        /// What a click on a link asks for.
        /// </summary>
        /// <param name="target">The link as it stands in the page.</param>
        public delegate void LinkClicked(string target);

        /// <summary>
        /// Raised when a link is clicked.
        /// </summary>
        public event LinkClicked? OnLinkClicked;

        /// <summary>
        /// Shows a page in place of the one before.
        /// </summary>
        /// <param name="blocks">The blocks of the page.</param>
        public void Show(IReadOnlyList<HelpBlock> blocks)
        {
            Children.Clear();
            _headings.Clear();
            for (int i = 0; i < blocks.Count; i++)
            {
                bool isNextItem = blocks[i].Kind == HelpBlockKind.ListItem && i > 0 && blocks[i - 1].Kind == HelpBlockKind.ListItem;
                Control control = Draw(blocks[i]);
                control.Margin = new Thickness(control.Margin.Left, i == 0 ? 0 : isNextItem ? ItemGap : BlockGap, 0, 0);
                Children.Add(control);
            }
        }

        /// <summary>
        /// Finds how far down the page a heading stands. The page must have been laid out.
        /// </summary>
        /// <param name="anchor">The heading's name in a link (<see cref="HelpAnchor"/>).</param>
        /// <returns>The distance from the top, or <see langword="null"/> when the page has no such heading.</returns>
        public double? TopOf(string anchor)
        {
            return _headings.TryGetValue(anchor, out Control? heading) ? heading.Bounds.Top : null;
        }

        private Control Draw(HelpBlock block)
        {
            switch (block.Kind)
            {
                case HelpBlockKind.Heading:
                    return DrawHeading(block);
                case HelpBlockKind.ListItem:
                    return DrawListItem(block);
                case HelpBlockKind.Code:
                    return DrawCode(block);
                case HelpBlockKind.Table:
                    return DrawTable(block);
                default:
                    return DrawText(block.Text);
            }
        }

        private SelectableTextBlock DrawHeading(HelpBlock block)
        {
            SelectableTextBlock heading = DrawText(block.Text);
            heading.FontWeight = FontWeight.SemiBold;
            heading.FontSize = block.Level == 1 ? PageHeadingSize : block.Level == 2 ? SectionHeadingSize : TextSize;
            if (block.Level == 1) UiParts.Themed(heading, TextBlock.ForegroundProperty, "AccentBrush");
            _headings.TryAdd(HelpAnchor.Of(HelpConsoleText.PlainText(block.Text)), heading);
            return heading;
        }

        private Control DrawListItem(HelpBlock block)
        {
            Grid row = new Grid { Margin = new Thickness(block.Level * ListIndent, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition(ListIndent, GridUnitType.Pixel));
            row.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

            TextBlock mark = new TextBlock
            {
                Text = block.Number.Length == 0 ? "\u2022" : block.Number,
                FontSize = TextSize,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 8, 0),
            };
            UiParts.Themed(mark, TextBlock.ForegroundProperty, "SecondaryTextBrush");
            row.Children.Add(mark);

            SelectableTextBlock text = DrawText(block.Text);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            return row;
        }

        private static Control DrawCode(HelpBlock block)
        {
            SelectableTextBlock code = new SelectableTextBlock
            {
                Text = block.Code,
                FontFamily = UiParts.MonoFont,
                FontSize = CodeSize,
                Margin = new Thickness(12, 8),
            };
            UiParts.Themed(code, TextBlock.ForegroundProperty, "PrimaryTextBrush");

            Button copy = new Button
            {
                Content = "Copy",
                FontSize = CodeSize,
                Padding = new Thickness(8, 2),
                Margin = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Top,
                Tag = block.Code,
            };
            copy.Click += OnCopyClicked;

            DockPanel inside = new DockPanel();
            DockPanel.SetDock(copy, global::Avalonia.Controls.Dock.Right);
            inside.Children.Add(copy);
            inside.Children.Add(new ScrollViewer
            {
                Content = code,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });

            Border frame = new Border { Child = inside, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            UiParts.Themed(frame, Border.BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(frame, Border.BorderBrushProperty, "BorderBrush");
            return frame;
        }

        private static void OnCopyClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string code } button) return;
            IClipboard? clipboard = TopLevel.GetTopLevel(button)?.Clipboard;
            if (clipboard == null) return;
            _ = clipboard.SetTextAsync(code);
            button.Content = "Copied";
        }

        private Control DrawTable(HelpBlock block)
        {
            Grid grid = new Grid();
            int columns = block.Rows.Count == 0 ? 0 : block.Rows[0].Count;
            AddColumns(grid, block, columns);
            for (int r = 0; r < block.Rows.Count; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (int c = 0; c < columns; c++)
                {
                    SelectableTextBlock text = DrawText(block.Rows[r][c]);
                    if (r == 0) text.FontWeight = FontWeight.SemiBold;
                    Border cell = new Border
                    {
                        Child = text,
                        Padding = new Thickness(8, 4),
                        BorderThickness = new Thickness(0, 0, c < columns - 1 ? 1 : 0, r < block.Rows.Count - 1 ? 1 : 0),
                    };
                    UiParts.Themed(cell, Border.BorderBrushProperty, "BorderBrush");
                    if (r == 0) UiParts.Themed(cell, Border.BackgroundProperty, "SectionBackgroundBrush");
                    Grid.SetRow(cell, r);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
            }

            Border frame = new Border
            {
                Child = grid,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            UiParts.Themed(frame, Border.BorderBrushProperty, "BorderBrush");
            return frame;
        }

        private static void AddColumns(Grid grid, HelpBlock table, int columns)
        {
            bool hasWide = false;
            for (int c = 0; c < columns; c++)
            {
                int longest = 0;
                for (int r = 0; r < table.Rows.Count; r++)
                {
                    longest = Math.Max(longest, HelpConsoleText.PlainText(table.Rows[r][c]).Length);
                }

                // The last column takes what is left when all are narrow, so the table fills the page.
                bool isWide = longest > NarrowColumnCharacters || (c == columns - 1 && !hasWide);
                hasWide |= isWide;
                grid.ColumnDefinitions.Add(isWide
                    ? new ColumnDefinition(Math.Sqrt(longest), GridUnitType.Star)
                    : new ColumnDefinition(GridLength.Auto));
            }
        }

        private SelectableTextBlock DrawText(IReadOnlyList<HelpInline> text)
        {
            SelectableTextBlock block = new SelectableTextBlock { FontSize = TextSize, TextWrapping = TextWrapping.Wrap };
            UiParts.Themed(block, TextBlock.ForegroundProperty, "PrimaryTextBrush");
            InlineCollection inlines = block.Inlines ??= new InlineCollection();
            for (int i = 0; i < text.Count; i++)
            {
                inlines.Add(DrawInline(text[i]));
            }

            return block;
        }

        private Inline DrawInline(HelpInline piece)
        {
            switch (piece.Kind)
            {
                case HelpInlineKind.Bold:
                    return new Run(piece.Text) { FontWeight = FontWeight.SemiBold };
                case HelpInlineKind.Italic:
                    return new Run(piece.Text) { FontStyle = FontStyle.Italic };
                case HelpInlineKind.Code:
                    return new Run(piece.Text) { FontFamily = UiParts.MonoFont };
                case HelpInlineKind.Link:
                    return DrawLink(piece.Text, piece.Target);
                case HelpInlineKind.Picture:
                    return DrawLink("Picture: " + piece.Text, piece.Target);
                default:
                    return new Run(piece.Text);
            }
        }

        // A button and not coloured text, so a link can be reached and pressed with the keyboard.
        private InlineUIContainer DrawLink(string text, string target)
        {
            TextBlock words = new TextBlock { Text = text, FontSize = TextSize, TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline };
            UiParts.Themed(words, TextBlock.ForegroundProperty, "AccentBrush");
            Button link = new Button
            {
                Content = words,
                Tag = target,
                Padding = new Thickness(0),

                // The button is a little higher than a line of text and would push the lines apart.
                Margin = new Thickness(0, -4, 0, 0),
                MinHeight = 0,
                MinWidth = 0,
                BorderThickness = new Thickness(0),
                Background = null,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            if (target.Contains("://", StringComparison.Ordinal)) ToolTip.SetTip(link, target);
            link.Click += OnLinkButtonClicked;
            return new InlineUIContainer(link) { BaselineAlignment = BaselineAlignment.TextBottom };
        }

        private void OnLinkButtonClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string target }) OnLinkClicked?.Invoke(target);
        }
    }
}
