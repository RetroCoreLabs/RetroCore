//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Threading;

using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Activity tab of the media picker: every line the catalogue writes while it searches,
    /// builds indexes, checks for changes and downloads, with the failures in red.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: "a tab in window in the media for showing the background details, info
    /// and errors so anyone that wants to see what's going on in a refresh can do so." The lines
    /// come from <see cref="MediaCatalogueActivityLog"/> in the shared catalogue package; this
    /// panel only shows them.
    /// </para>
    /// <para>
    /// The log is written from worker threads. The first new line posts one redraw to the UI
    /// thread at background priority; every line that arrives before that redraw runs is folded
    /// into it, so a refresh that writes hundreds of lines a second costs one grid update per UI
    /// pass, and input and drawing still go first. There is no polling timer: an idle log costs
    /// nothing, and the headless test platform, which never fires a DispatcherTimer, sees the
    /// same redraws as the app.
    /// </para>
    /// </remarks>
    public sealed class MediaActivityPanel : UserControl
    {
        private readonly MediaCatalogueActivityLog _log;

        private readonly DataGrid _grid;

        private readonly TextBlock _summary;

        private readonly ToggleButton[] _chips = new ToggleButton[3];

        private readonly CheckBox _follow;

        private readonly StackPanel _empty;

        private List<MediaActivityRow> _rows = new List<MediaActivityRow>();

        // 1 while a redraw is posted to the UI thread and has not run yet. A writing thread sets
        // it and posts only when it was 0, so a burst of lines costs one redraw, not one each.
        private int _dirty;

        // 1 while the panel is on screen; a line that arrives when it is not is read on the next attach.
        private int _attached;

        /// <summary>
        /// The chip ticked: 0 everything, 1 without progress lines, 2 errors only.
        /// </summary>
        private int _show = 1;

        /// <summary>
        /// Creates the panel over a log.
        /// </summary>
        /// <param name="log">
        /// The catalogue's activity log.
        /// </param>
        public MediaActivityPanel(MediaCatalogueActivityLog log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));

            _grid = MediaPickerParts.NewGrid();
            _grid.Columns.Add(MediaPickerParts.TextColumn<MediaActivityRow>("Time", "Time", "Sequence", new DataGridLength(84)));
            _grid.Columns.Add(MediaPickerParts.TextColumn<MediaActivityRow>("Level", "Level", "Level", new DataGridLength(84)));
            _grid.Columns.Add(MediaPickerParts.TextColumn<MediaActivityRow>("Site", "Site", "Site", new DataGridLength(260)));
            _grid.Columns.Add(MediaPickerParts.TextColumn<MediaActivityRow>("What happened", "Message", "Message", new DataGridLength(1, DataGridLengthUnitType.Star)));

            _summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Themes.ThemeBrushes.SecondaryText };
            _follow = new CheckBox { Content = "Follow newest", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            _empty = MediaPickerParts.EmptyMessage("📋", "Nothing has happened yet",
                "Searches, index builds, checks for changes and downloads show here, with every site that failed.");

            Content = BuildLayout();

            AttachedToVisualTree += (_, _) =>
            {
                Interlocked.Exchange(ref _attached, 1);
                _log.OnActivityAdded += OnLine;
                // Lines written while the panel was off screen.
                Refresh();
            };
            DetachedFromVisualTree += (_, _) =>
            {
                Interlocked.Exchange(ref _attached, 0);
                _log.OnActivityAdded -= OnLine;
            };
            Refresh();
        }

        /// <summary>
        /// The rows shown now, after the level chip.
        /// </summary>
        public IReadOnlyList<MediaActivityRow> Rows => _rows;

        /// <summary>
        /// The summary under the toolbar, for example <c>412 line(s) · 2 error(s)</c>.
        /// </summary>
        public string Summary => _summary.Text ?? string.Empty;

        /// <summary>
        /// Shows everything (0), everything but progress lines (1, the default) or errors only (2).
        /// </summary>
        /// <param name="choice">
        /// The chip to tick.
        /// </param>
        public void Show(int choice)
        {
            if (choice < 0 || choice > 2)
            {
                throw new ArgumentOutOfRangeException(nameof(choice));
            }
            _show = choice;
            for (int i = 0; i < _chips.Length; i++)
            {
                _chips[i].IsChecked = i == choice;
            }
            Refresh();
        }

        /// <summary>
        /// Reads the log again and rebuilds the grid. A posted redraw calls it when lines arrive; a test can call it directly.
        /// </summary>
        public void Refresh()
        {
            MediaCatalogueActivity[] lines = _log.Snapshot();
            List<MediaActivityRow> rows = new List<MediaActivityRow>(lines.Length);
            int errors = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                MediaCatalogueActivity line = lines[i];
                if (line.Level == MediaCatalogueActivityLevel.Error)
                {
                    errors++;
                }
                if (_show == 1 && line.Level == MediaCatalogueActivityLevel.Progress)
                {
                    continue;
                }
                if (_show == 2 && line.Level != MediaCatalogueActivityLevel.Error)
                {
                    continue;
                }
                rows.Add(new MediaActivityRow(line, i));
            }
            _rows = rows;
            _grid.ItemsSource = MediaPickerParts.NewView(rows);
            _summary.Text = lines.Length.ToString("N0", CultureInfo.InvariantCulture) + " line(s) kept · "
                + errors.ToString(CultureInfo.InvariantCulture) + " error(s)"
                + (rows.Count == lines.Length ? string.Empty : " · " + rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " shown");
            _empty.IsVisible = rows.Count == 0;
            _grid.IsVisible = rows.Count > 0;
            if (_follow.IsChecked == true && rows.Count > 0)
            {
                _grid.ScrollIntoView(rows[rows.Count - 1], null);
            }
        }

        /// <summary>
        /// The posted redraw: clears the flag first, so a line written while the grid rebuilds posts the next one.
        /// </summary>
        private void RedrawPosted()
        {
            Interlocked.Exchange(ref _dirty, 0);
            if (Volatile.Read(ref _attached) != 0)
            {
                Refresh();
            }
        }

        private void OnLine(MediaCatalogueActivity entry)
        {
            // Any thread: post one redraw to the UI thread unless one is already waiting there.
            if (Interlocked.Exchange(ref _dirty, 1) == 0)
            {
                Dispatcher.UIThread.Post(RedrawPosted, DispatcherPriority.Background);
            }
        }

        private Control BuildLayout()
        {
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            string[] names = { "Everything", "Without progress", "Errors only" };
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                ToggleButton chip = new ToggleButton
                {
                    Content = names[i],
                    Padding = new Thickness(14, 5),
                    MinHeight = 32,
                    CornerRadius = new CornerRadius(16),
                    IsChecked = i == _show,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                chip.Click += (_, _) => Show(index);
                _chips[i] = chip;
                left.Children.Add(chip);
            }
            left.Children.Add(new Border { Width = 8 });
            left.Children.Add(_follow);

            Button copy = MediaPickerParts.ToolButton("Copy");
            ToolTip.SetTip(copy, "Put the lines shown on the clipboard, one per line, to paste into a bug report.");
            copy.Click += (_, _) => CopyShown();
            Button clear = MediaPickerParts.ToolButton("Clear");
            ToolTip.SetTip(clear, "Forget every line kept so far.");
            clear.Click += (_, _) =>
            {
                _log.Clear();
                Refresh();
            };
            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            right.Children.Add(copy);
            right.Children.Add(clear);

            Grid toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 12, 0, 8) };
            Grid.SetColumn(right, 1);
            toolbar.Children.Add(left);
            toolbar.Children.Add(right);

            Panel body = new Panel();
            body.Children.Add(_grid);
            body.Children.Add(_empty);

            DockPanel root = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
            _summary.Margin = new Thickness(2, 0, 0, 8);
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(_summary, Avalonia.Controls.Dock.Top);
            root.Children.Add(toolbar);
            root.Children.Add(_summary);
            root.Children.Add(body);
            return root;
        }

        private void CopyShown()
        {
            StringBuilder sb = new StringBuilder(_rows.Count * 100);
            for (int i = 0; i < _rows.Count; i++)
            {
                sb.AppendLine(_rows[i].Entry.ToDisplayString());
            }
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                // Fire-and-forget, as the log window does: the clipboard API is async and there is
                // nothing to do with its result.
                _ = clipboard.SetTextAsync(sb.ToString());
            }
        }
    }
}
