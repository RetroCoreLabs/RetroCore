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

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The list shown when several setup or machine files are imported at once (File &gt; Import
    /// setup with more than one file picked; house UI guide section 17, Ronny 2026-12-04): one row
    /// per file with a check box (machine and setup, size), all checked to start with; on each row
    /// whose name is taken, a dropdown "New name" or "Overwrite" (overwrite keeps the old one as a
    /// dated copy); a file that cannot be imported says why and cannot be checked. Import and Cancel
    /// at the bottom right (section 6). The import itself runs after the window closes, with the
    /// progress window, through <see cref="MachineArchive.ImportMany"/>, the same code as
    /// <c>machine.import-setup &lt;files&gt;</c>.
    /// </summary>
    /// <remarks>
    /// The window only sets <see cref="MachineArchiveImportItem.Include"/> and
    /// <see cref="MachineArchiveImportItem.Choice"/> on the items it was given. It closes with true for
    /// Import and false for Cancel, Esc or the window's X.
    /// </remarks>
    public sealed class MachineArchiveImportListWindow : Window
    {
        /// <summary>The dropdown's words for a new name.</summary>
        public const string NewNameWords = "New name";

        /// <summary>The dropdown's words for overwrite (the old one is kept as a dated copy).</summary>
        public const string OverwriteWords = "Overwrite";

        /// <summary>The main button's words.</summary>
        public const string ImportWords = "Import";

        /// <summary>The items, one per row.</summary>
        private readonly IReadOnlyList<MachineArchiveImportItem> _items;

        /// <summary>The check box of each row, in the same order as the items.</summary>
        private readonly CheckBox[] _checks;

        /// <summary>The dropdown of each row, or null where the name is free.</summary>
        private readonly ComboBox?[] _choices;

        /// <summary>The Import button.</summary>
        private readonly Button _import;

        /// <summary>"3 of 4 chosen, 12.0 MB".</summary>
        private readonly TextBlock _summary;

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineArchiveImportListWindow"/> class.
        /// </summary>
        /// <param name="items">The files to show, from <see cref="MachineArchive.Inspect"/>.</param>
        public MachineArchiveImportListWindow(IReadOnlyList<MachineArchiveImportItem> items)
        {
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _checks = new CheckBox[items.Count];
            _choices = new ComboBox?[items.Count];

            Title = "RetroCore";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

            StackPanel root = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            root.Children.Add(new TextBlock
            {
                Name = "ImportListHeading",
                Text = "Import " + items.Count.ToString(CultureInfo.InvariantCulture) + " files",
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            });
            root.Children.Add(new TextBlock
            {
                Text = "Uncheck what you do not want. Where a name is taken, choose New name (it is imported as \"Name (2)\"; a whole machine's setups come in as new setups of that machine) or Overwrite (it takes the name; the old one is kept as a dated copy).",
                FontSize = 13,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });

            StackPanel rows = new StackPanel { Spacing = 4 };
            for (int i = 0; i < items.Count; i++) rows.Children.Add(BuildRow(i));
            root.Children.Add(new Border
            {
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Child = new ScrollViewer { MaxHeight = 360, Content = rows },
            });

            _summary = new TextBlock { Name = "ImportListSummary", Foreground = Themes.ThemeBrushes.SecondaryText };
            root.Children.Add(_summary);

            // House UI guide section 6: right-aligned, main action first; Enter imports, Esc cancels.
            _import = new Button { Name = "ImportListImport", Content = ImportWords, MinWidth = 80, IsDefault = true };
            _import.Classes.Add("accent");
            _import.Click += (_, _) => Close(true);
            Button cancel = new Button { Name = "ImportListCancel", Content = "Cancel", MinWidth = 80, IsCancel = true };
            cancel.Click += (_, _) => Close(false);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(_import);
            buttons.Children.Add(cancel);
            root.Children.Add(new Border { BorderBrush = Themes.ThemeBrushes.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = buttons });

            Content = root;
            Refresh();
        }

        /// <summary>Gets the items, as the window has set them (for tests).</summary>
        public IReadOnlyList<MachineArchiveImportItem> Items
        {
            get { return _items; }
        }

        /// <summary>Gets a value indicating whether Import can be pressed: at least one row is checked.</summary>
        public bool CanImport
        {
            get { return _import.IsEnabled; }
        }

        /// <summary>
        /// Checks or unchecks a row, as a click on its check box does (for tests and scripts).
        /// </summary>
        /// <param name="index">The row.</param>
        /// <param name="include">True to import it.</param>
        public void SetIncluded(int index, bool include)
        {
            if (_checks[index].IsEnabled) _checks[index].IsChecked = include;
        }

        /// <summary>
        /// Chooses New name or Overwrite on a row whose name is taken, as the dropdown does (for tests and scripts).
        /// </summary>
        /// <param name="index">The row.</param>
        /// <param name="overwrite">True for Overwrite.</param>
        /// <returns>False when the row has no dropdown (its name is free).</returns>
        public bool SetOverwrite(int index, bool overwrite)
        {
            ComboBox? box = _choices[index];
            if (box == null) return false;
            box.SelectedIndex = overwrite ? 1 : 0;
            return true;
        }

        /// <summary>Presses Import (for tests and scripts).</summary>
        public void PressImport()
        {
            if (_import.IsEnabled) Close(true);
        }

        /// <summary>Presses Cancel (for tests and scripts).</summary>
        public void PressCancel()
        {
            Close(false);
        }

        /// <summary>Builds one row: check box with machine and setup, the size, and the dropdown when the name is taken.</summary>
        private Control BuildRow(int index)
        {
            MachineArchiveImportItem item = _items[index];
            bool usable = item.Problem == null;
            if (!usable) item.Include = false;

            Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,130"), Name = "ImportRow" + index.ToString(CultureInfo.InvariantCulture) };
            CheckBox check = new CheckBox
            {
                Content = item.Label,
                IsChecked = usable && item.Include,
                IsEnabled = usable,
                Foreground = usable ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.DisabledText,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(check, item.File);
            check.IsCheckedChanged += (_, _) =>
            {
                item.Include = check.IsChecked == true;
                Refresh();
            };
            _checks[index] = check;
            grid.Children.Add(check);

            TextBlock size = new TextBlock
            {
                Text = usable ? RetroCoreHome.DescribeSize(item.Size) : string.Empty,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0),
            };
            Grid.SetColumn(size, 1);
            grid.Children.Add(size);

            if (usable && item.NameTaken)
            {
                ComboBox box = new ComboBox { ItemsSource = new[] { NewNameWords, OverwriteWords }, SelectedIndex = item.Choice == MachineArchiveNameChoice.Replace ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                ToolTip.SetTip(box, "The name is taken. New name: imported as \"Name (2)\". Overwrite: it takes the name; the old one is kept as a dated copy.");
                box.SelectionChanged += (_, _) => item.Choice = box.SelectedIndex == 1 ? MachineArchiveNameChoice.Replace : MachineArchiveNameChoice.NewName;
                _choices[index] = box;
                Grid.SetColumn(box, 2);
                grid.Children.Add(box);
            }

            if (usable) return grid;
            StackPanel withProblem = new StackPanel { Spacing = 2 };
            withProblem.Children.Add(grid);
            withProblem.Children.Add(new TextBlock { Text = item.Problem, Foreground = Themes.ThemeBrushes.Error, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 0) });
            return withProblem;
        }

        /// <summary>Updates the summary line and whether Import can be pressed.</summary>
        private void Refresh()
        {
            int chosen = 0;
            long bytes = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                if (!_items[i].Include || _items[i].Problem != null) continue;
                chosen++;
                bytes += _items[i].Size;
            }
            _summary.Text = chosen.ToString(CultureInfo.InvariantCulture) + " of " + _items.Count.ToString(CultureInfo.InvariantCulture) + " chosen, " + RetroCoreHome.DescribeSize(bytes) + ".";
            _import.IsEnabled = chosen > 0;
        }
    }
}
