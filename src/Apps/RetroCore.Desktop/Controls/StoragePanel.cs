//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Settings &gt; Storage: where RetroCore keeps its files (house UI guide section 17): the data
    /// folder and the pointer file that names it, each folder with its size and an Open button, and
    /// Move.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny's decision, settled 2026-12-04: the pointer file <c>%USERPROFILE%\RetroCore\data-root.json</c>
    /// names the data folder (the data root), which holds everything RetroCore keeps in its own
    /// layout (config.json, Machines, Themes, Exports, Cache, Downloads, Screenshots); a hidden folder
    /// holds the logs. From RetroFrame's <c>AppFolders</c> through the shared
    /// <see cref="RetroCoreHome"/>, which the <c>storage</c> commands use too.
    /// </para>
    /// <para>
    /// Like every settings page nothing happens until Save: Move only fills the new place in the
    /// field; <see cref="Save"/> moves the whole data folder (RetroFrame checks the free space,
    /// copies, checks the copy, keeps the old folder, then changes the pointer file), off the
    /// window's thread because it can be many gigabytes; Cancel empties the field (<see cref="Refresh"/>).
    /// </para>
    /// </remarks>
    public sealed class StoragePanel : StackPanel
    {
        /// <summary>The name of the new-home field.</summary>
        public const string NewHomeFieldName = "storage-new-home";

        /// <summary>The name of the Move button.</summary>
        public const string MoveButtonName = "storage-move-home";

        /// <summary>The name of the line that shows the pointer file.</summary>
        public const string PointerLineName = "storage-pointer";

        /// <summary>Shows where the data folder is and how it got there.</summary>
        private readonly TextBlock _homeLine;

        /// <summary>Shows where the pointer file is that names the data folder.</summary>
        private readonly TextBlock _pointerLine;

        /// <summary>One row per folder: name, path, size, Open.</summary>
        private readonly Grid _folders;

        /// <summary>The new data folder: empty until Move or typing fills it.</summary>
        private readonly TextBox _newHome;

        /// <summary>Move: picks the new place.</summary>
        private readonly Button _move;

        /// <summary>Shows how the last save ended, or what a save will do.</summary>
        private readonly TextBlock _status;

        /// <summary>True while the page is filled, so that is not taken for a change.</summary>
        private bool _refreshing;

        /// <summary>Counts the fills, so sizes measured for an older fill are dropped.</summary>
        private int _fill;

        /// <summary>Called when the field was changed.</summary>
        public delegate void ChangedHandler();

        /// <summary>Moves the data folder, or says why not.</summary>
        /// <param name="folder">The new data folder, a full path.</param>
        /// <param name="message">What happened, for the user.</param>
        /// <returns>True when the new data folder is in use.</returns>
        public delegate bool MoveRunner(string folder, out string message);

        /// <summary>Called on the window's thread when a save has ended.</summary>
        /// <param name="ok">True when the new data folder is in use.</param>
        /// <param name="message">What happened.</param>
        public delegate void SaveEndedHandler(bool ok, string message);

        /// <summary>
        /// Initializes a new instance of the <see cref="StoragePanel"/> class, filled from where the files are now.
        /// </summary>
        public StoragePanel()
        {
            _refreshing = true;
            Spacing = 6;
            Margin = new Thickness(0, 8, 0, 0);

            Children.Add(new TextBlock
            {
                Text = "Where RetroCore keeps its files",
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = ThemeBrushes.Get("SectionHeader1Brush", Colors.Gold),
            });
            Children.Add(Hint("The data folder holds everything RetroCore keeps: config.json, Machines (one folder per machine with all "
                + "of its files), Themes, Exports, Cache, Downloads and Screenshots. The pointer file in your user folder names it. "
                + "The logs are in a hidden folder that never moves."));

            _homeLine = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.PrimaryText };
            Children.Add(_homeLine);
            _pointerLine = new TextBlock { Name = PointerLineName, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.SecondaryText };
            Children.Add(_pointerLine);

            _folders = new Grid { ColumnSpacing = 10, RowSpacing = 4 };
            _folders.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto");
            Children.Add(_folders);

            Children.Add(new TextBlock
            {
                Text = "Move the data folder",
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = ThemeBrushes.Get("SectionHeader1Brush", Colors.Gold),
            });
            Children.Add(Hint("Moves the whole data folder, for example to a big drive. On Save the free space is checked, everything is copied "
                + "and the copy checked, and only then does the pointer file name the new place. The old folder is kept; delete it yourself later. "
                + "Command: storage.move <folder>."));

            _newHome = new TextBox
            {
                Name = NewHomeFieldName,
                FontSize = 12,
                MinWidth = 360,
                PlaceholderText = "The new data folder (it must not exist yet, or be empty)",
            };
            _newHome.TextChanged += (_, _) => OnFieldChanged();
            _move = new Button { Name = MoveButtonName, Content = "Move…", Padding = new Thickness(12, 3), MinWidth = 80 };
            _move.Click += async (_, _) => await PickNewHomeAsync();

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(_newHome);
            row.Children.Add(_move);
            Children.Add(row);

            _status = Hint(string.Empty);
            _status.Name = "storage-status";
            Children.Add(_status);

            Refresh();
        }

        /// <summary>Gets or sets what is told when the field was changed.</summary>
        public ChangedHandler? Changed { get; set; }

        /// <summary>Gets or sets what is told when a save has ended, or null.</summary>
        public SaveEndedHandler? SaveEnded { get; set; }

        /// <summary>
        /// Gets or sets what moves the data folder; null for <see cref="RetroCoreHome.Current"/> (a test gives its own).
        /// </summary>
        public MoveRunner? Runner { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether a save runs off the window's thread (true, the
        /// default). A test sets false so the save has ended when <see cref="Save"/> returns.
        /// </summary>
        public bool SaveInBackground { get; set; } = true;

        /// <summary>Gets a value indicating whether a new data folder was put in the field and not saved.</summary>
        public bool HasChanges
        {
            get { return Wanted().Length != 0; }
        }

        /// <summary>Gets the new-home field, for tests.</summary>
        public TextBox NewHomeField
        {
            get { return _newHome; }
        }

        /// <summary>Gets the line that says where the data folder is, for tests.</summary>
        public TextBlock HomeLine
        {
            get { return _homeLine; }
        }

        /// <summary>Gets the line that says where the pointer file is, for tests.</summary>
        public TextBlock PointerLine
        {
            get { return _pointerLine; }
        }

        /// <summary>Gets the status line, for tests.</summary>
        public TextBlock StatusLine
        {
            get { return _status; }
        }

        /// <summary>Gets the folder list, for tests.</summary>
        public Grid FolderGrid
        {
            get { return _folders; }
        }

        /// <summary>
        /// Fills the page from where the files are now and empties the field (Cancel).
        /// </summary>
        public void Refresh()
        {
            _refreshing = true;
            _newHome.Text = string.Empty;
            RetroCoreHome? home = RetroCoreHome.Current;
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            if (home == null)
            {
                // A test run that gave its own folders (RetroCorePaths.UseFoldersUntilDisposed): shown,
                // not moved; there is no pointer file.
                _homeLine.Text = "Data folder: " + RetroCorePaths.GetRoot() + " (given by this run itself; it cannot be moved from here).";
                _pointerLine.Text = "Pointer file: none in this run.";
                list.Add(new KeyValuePair<string, string>("Data folder", RetroCorePaths.GetRoot()));
                list.Add(new KeyValuePair<string, string>("Machines", RetroCorePaths.GetMachinesRoot()));
                list.Add(new KeyValuePair<string, string>("Logs (hidden)", RetroCorePaths.GetLogsRoot()));
                _newHome.IsEnabled = false;
                _move.IsEnabled = false;
            }
            else
            {
                // A data folder named for this run only (the environment variable RETROCORE_HOME, or
                // --home) is said to be so, and cannot be moved from here: moving it would write the
                // user's own pointer file, which such a run never touches.
                string? givenBy = home.GivenBy;
                _homeLine.Text = "Data folder: " + home.Home + (home.IsMissing
                    ? " (NOT THERE: a drive unplugged or renamed?)."
                    : givenBy != null
                        ? " (named by " + givenBy + ", for this run only; it cannot be moved from here)."
                        : home.State == RetroFrame.Storage.HomeState.Default
                            ? " (" + home.DefaultHome + " itself; there is no pointer file)."
                            : " (named by the pointer file).");
                _pointerLine.Text = "Pointer file: " + home.DescribePointer();
                list.AddRange(home.FolderList());
                _newHome.IsEnabled = !home.IsMissing && givenBy == null;
                _move.IsEnabled = !home.IsMissing && givenBy == null;
            }
            FillFolders(list);
            _refreshing = false;
        }

        /// <summary>
        /// Moves the home when a new place was put in the field (see the class remarks).
        /// </summary>
        /// <returns>
        /// A sentence for the settings tab when a move was started (it ends later when it runs in the
        /// background), or null when nothing was changed.
        /// </returns>
        public string? Save()
        {
            if (!HasChanges) return null;
            string folder = Wanted();
            MoveRunner run = Runner ?? DefaultRunner;
            _status.Text = "Moving the data folder to " + folder + "; this can take minutes for many disk images…";

            if (!SaveInBackground)
            {
                bool ok = run(folder, out string message);
                Ended(ok, message);
                return message;
            }

            Task.Run(() =>
            {
                bool ok = run(folder, out string message);
                Dispatcher.UIThread.Post(() => Ended(ok, message));
            });
            return "The data folder is being moved; the Storage page says how it ends.";
        }

        /// <summary>The move through the shared home of this process.</summary>
        private static bool DefaultRunner(string folder, out string message)
        {
            RetroCoreHome? home = RetroCoreHome.Current;
            if (home == null)
            {
                message = "This run gave its own data folder (a test); it cannot be moved from here.";
                return false;
            }
            return home.MoveHome(folder, out message);
        }

        /// <summary>Shows how a save ended and fills the page from where the files are now.</summary>
        private void Ended(bool ok, string message)
        {
            Refresh();
            _status.Text = message;
            _status.Foreground = ok ? ThemeBrushes.SecondaryText : ThemeBrushes.Error;
            SaveEnded?.Invoke(ok, message);
        }

        /// <summary>The field as typed, trimmed, quotes taken off.</summary>
        private string Wanted()
        {
            string text = (_newHome.Text ?? string.Empty).Trim();
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"') text = text.Substring(1, text.Length - 2);
            return text;
        }

        /// <summary>Notes a change, unless the page is being filled.</summary>
        private void OnFieldChanged()
        {
            if (_refreshing) return;
            _status.Foreground = ThemeBrushes.SecondaryText;
            _status.Text = HasChanges ? "Save moves the data folder to " + Wanted() + "." : string.Empty;
            Changed?.Invoke();
        }

        /// <summary>
        /// Picks the new place: an empty folder is used as it is; a folder with files in it gets a
        /// RetroCore folder inside it, since the new data folder must be empty.
        /// </summary>
        private async Task PickNewHomeAsync()
        {
            IStorageProvider? storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null) return;
            IReadOnlyList<IStorageFolder> picked = await storage.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { AllowMultiple = false, Title = "Where should the RetroCore data folder go?" });
            if (picked == null || picked.Count == 0) return;
            string? local = picked[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(local)) return;
            bool empty = Directory.Exists(local) && Directory.GetFileSystemEntries(local).Length == 0;
            _newHome.Text = empty ? local : Path.Combine(local, RetroCoreHome.AppName);
        }

        /// <summary>Builds the folder rows, then measures each folder's size off the window's thread.</summary>
        private void FillFolders(List<KeyValuePair<string, string>> list)
        {
            int fill = ++_fill;
            _folders.Children.Clear();
            _folders.RowDefinitions.Clear();
            TextBlock[] sizes = new TextBlock[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                _folders.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                TextBlock name = new TextBlock { Text = list[i].Key, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrushes.PrimaryText };
                TextBlock path = new TextBlock { Text = list[i].Value, FontSize = 12, FontFamily = UiParts.MonoFont, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrushes.SecondaryText };
                sizes[i] = new TextBlock { Text = "…", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrushes.SecondaryText };
                string folder = list[i].Value;
                Button open = new Button { Content = "Open", Padding = new Thickness(10, 2), MinWidth = 80, Name = "storage-open-" + i };
                open.Click += async (_, _) => await OpenFolderAsync(folder);
                Grid.SetRow(name, i);
                Grid.SetRow(path, i);
                Grid.SetColumn(path, 1);
                Grid.SetRow(sizes[i], i);
                Grid.SetColumn(sizes[i], 2);
                Grid.SetRow(open, i);
                Grid.SetColumn(open, 3);
                _folders.Children.Add(name);
                _folders.Children.Add(path);
                _folders.Children.Add(sizes[i]);
                _folders.Children.Add(open);
            }

            // Sizes can take a while (many gigabytes of disk images): measured on a worker thread,
            // shown as each one is ready, dropped when the page was filled again meanwhile.
            string[] paths = new string[list.Count];
            for (int i = 0; i < list.Count; i++) paths[i] = list[i].Value;
            Task.Run(() =>
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    int index = i;
                    string text = Directory.Exists(paths[i]) ? RetroCoreHome.DescribeSize(RetroCoreHome.MeasureFolder(paths[i])) : "not there";
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (fill == _fill) sizes[index].Text = text;
                    });
                }
            });
        }

        /// <summary>Opens a folder in the system's file manager; says so when it is not there.</summary>
        private async Task OpenFolderAsync(string folder)
        {
            if (!Directory.Exists(folder))
            {
                _status.Foreground = ThemeBrushes.Error;
                _status.Text = "The folder " + folder + " is not there.";
                return;
            }
            TopLevel? top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            bool opened = await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
            if (!opened)
            {
                _status.Foreground = ThemeBrushes.Error;
                _status.Text = "The folder " + folder + " could not be opened.";
            }
        }

        /// <summary>A small grey explanation line.</summary>
        private static TextBlock Hint(string text)
        {
            return new TextBlock { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.SecondaryText };
        }
    }
}
