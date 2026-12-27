//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// One transfer in a <see cref="BusTransferList"/>: a table row, with its steps below it while it is
    /// the chosen one.
    /// </summary>
    public sealed class BusTransferRowView : StackPanel
    {
        /// <summary>The columns, the same for the headings: number, time, what, device, channel, bytes, took, how, result.</summary>
        internal const string Columns = "28,64,*,48,52,52,80,88,0.8*";

        // A transfer of a drive that is read block by block can have thousands; bus.transfer prints them all.
        private const int MostSteps = 40;

        private readonly BusTransferRow _row;
        private readonly BusMemberColours _colours;
        private ListBoxItem? _item;
        private Control? _steps;

        /// <summary>Builds the row.</summary>
        /// <param name="row">The transfer.</param>
        /// <param name="colours">The colours of the members.</param>
        public BusTransferRowView(BusTransferRow row, BusMemberColours colours)
        {
            _row = row;
            _colours = colours;
            Children.Add(Row(row));
        }

        /// <summary>Builds the headings.</summary>
        /// <returns>The headings.</returns>
        internal static Grid Headings()
        {
            string[] words = { "#", "Time (s)", "What", "Device", "Channel", "Bytes", "Took", "How", "Result" };
            Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Height = 24, Margin = new Thickness(8, 0, 8, 0) };
            for (int i = 0; i < words.Length; i++)
            {
                Put(grid, i, UiParts.Text(words[i], "SecondaryTextBrush", 11));
            }
            return grid;
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _item = this.FindAncestorOfType<ListBoxItem>();
            if (_item != null)
            {
                _item.PropertyChanged += OnItemChanged;
                ShowSteps(_item.IsSelected);
            }
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (_item != null)
            {
                _item.PropertyChanged -= OnItemChanged;
                _item = null;
            }
            base.OnDetachedFromVisualTree(e);
        }

        private static Border Row(BusTransferRow row)
        {
            Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), MinHeight = 28, Margin = new Thickness(8, 0, 8, 0) };
            Put(grid, 0, UiParts.Text(row.Id.ToString(CultureInfo.InvariantCulture)));
            Put(grid, 1, UiParts.Text(row.Time));
            Put(grid, 2, Wrapping(row.What, "PrimaryTextBrush"));
            Put(grid, 3, UiParts.Text(row.Member < 0 ? string.Empty : row.Member.ToString(CultureInfo.InvariantCulture)));
            Put(grid, 4, UiParts.Text(row.Channel < 0 ? string.Empty : row.Channel.ToString(CultureInfo.InvariantCulture)));
            Put(grid, 5, UiParts.Text(row.Bytes.ToString("N0", CultureInfo.InvariantCulture)));
            Put(grid, 6, UiParts.Text(row.Took));
            Put(grid, 7, UiParts.Text(row.How));
            if (row.IsFailed)
            {
                Grid result = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                TextBlock words = Wrapping(row.Result, "ErrorPanelTextBrush");
                Grid.SetColumn(words, 1);
                result.Children.Add(UiParts.Icon(LineIcons.WarningSign, "ErrorPanelTextBrush"));
                result.Children.Add(words);
                Put(grid, 8, result);
            }
            else
            {
                Put(grid, 8, Wrapping(row.Result, "PrimaryTextBrush"));
            }

            Border border = new Border { Child = grid };
            if (row.IsFailed)
            {
                UiParts.Themed(border, Border.BackgroundProperty, "ErrorPanelBackgroundBrush");
            }
            ToolTip.SetTip(border, row.What + ": " + row.Result);
            return border;
        }

        // What was done and how it ended are the point of the list: they take a second line, never "...".
        private static TextBlock Wrapping(string words, string brushKey)
        {
            TextBlock text = UiParts.Text(words, brushKey);
            text.TextWrapping = TextWrapping.Wrap;
            return text;
        }

        // Numbers to the right, words to the left with room before them.
        private static void Put(Grid grid, int column, Control control)
        {
            bool words = column == 2 || column >= 7;
            control.HorizontalAlignment = words ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            control.Margin = new Thickness(words ? 16 : 0, 0, 0, 0);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }

        private void OnItemChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ListBoxItem.IsSelectedProperty && _item != null)
            {
                ShowSteps(_item.IsSelected);
            }
        }

        private void ShowSteps(bool show)
        {
            if (show && _steps == null && _row.Steps.Count > 0)
            {
                _steps = Steps();
                Children.Add(_steps);
            }
            if (_steps != null)
            {
                _steps.IsVisible = show;
            }
        }

        private Border Steps()
        {
            StackPanel rows = new StackPanel { Spacing = 4 };
            for (int i = 0; i < _row.Steps.Count && i < MostSteps; i++)
            {
                BusTransferStepRow step = _row.Steps[i];
                Grid line = new Grid { ColumnDefinitions = new ColumnDefinitions("12,88,*,Auto,80"), ColumnSpacing = 8 };
                Border colour = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
                UiParts.Themed(colour, Border.BackgroundProperty, _colours.KeyOf(step.Member));
                TextBlock text = UiParts.Text(step.Text);
                text.TextWrapping = TextWrapping.Wrap;
                TextBlock took = UiParts.Text(step.Took, "SecondaryTextBrush");
                took.HorizontalAlignment = HorizontalAlignment.Right;
                Control[] parts = { colour, UiParts.Text(step.Who, bold: true), text, UiParts.Text(step.Bytes, "SecondaryTextBrush"), took };
                for (int c = 0; c < parts.Length; c++)
                {
                    Grid.SetColumn(parts[c], c);
                    line.Children.Add(parts[c]);
                }
                rows.Children.Add(line);
            }
            if (_row.Steps.Count > MostSteps)
            {
                rows.Children.Add(UiParts.Text("and " + (_row.Steps.Count - MostSteps).ToString("N0", CultureInfo.InvariantCulture)
                    + " more steps; the command bus.transfer iec " + _row.Id.ToString(CultureInfo.InvariantCulture) + " prints them all", "SecondaryTextBrush"));
            }
            Border border = new Border { Child = rows, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(40, 8, 8, 8) };
            UiParts.Themed(border, Border.BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(border, Border.BorderBrushProperty, "AccentBrush");
            return border;
        }
    }
}
