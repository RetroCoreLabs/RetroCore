//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The one window every machine uses to choose media for a storage row or the cartridge port:
    /// a This-computer tab and, when the machine has web archives, an Online tab, with OK and
    /// Cancel at the bottom. The window only chooses a file; the window that opened it mounts or
    /// inserts it, so every machine's media goes in through the same mount code whichever tab the
    /// file came from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Layout, redone 2026-10-31 at Ronny's request: a header saying what is being chosen and for
    /// which machine, two large tabs, and a footer with the status line, a progress bar, Cancel
    /// (Esc) and OK (Enter). OK uses the file selected on the tab in front.
    /// </para>
    /// <para>
    /// This computer is a grid of the files the row takes (kind, name, where, size, changed,
    /// folder; every column sorts), found in the recently used list, the machine's own media folder
    /// for that kind (its <c>[MediaDirectory]</c>) and everything downloaded from the archives,
    /// each file once. Chips above the grid narrow it to one of those places, and a box filters by
    /// name. Browse opens the system file dialog on the media folder; Save to media folder copies
    /// the selected file there and keeps it.
    /// </para>
    /// <para>
    /// Online is the <see cref="OnlineMediaPanel"/>; it is shown when the machine has at least one
    /// web archive (shipped or added by the user).
    /// </para>
    /// </remarks>
    public sealed class MediaPickerWindow : Window
    {
        private readonly MediaCatalogueService _service;

        private readonly MediaPickRequest _request;

        private readonly DataGrid _localGrid;

        private readonly StackPanel _localEmpty;

        private readonly TextBox _localFilter;

        private readonly ToggleButton[] _placeChips = new ToggleButton[4];

        private readonly Button _saveLocalButton;

        private readonly TabControl _tabs;

        private readonly TextBlock _footerStatus;

        private readonly ProgressBar _footerProgress;

        private readonly Button _okButton;

        private readonly OnlineMediaPanel? _online;

        private readonly MediaActivityPanel? _activity;

        private LocalMediaFile[] _localFiles = Array.Empty<LocalMediaFile>();

        private List<LocalMediaRow> _localRows = new List<LocalMediaRow>();

        private string _localStatus = string.Empty;

        private string _onlineStatus = string.Empty;

        /// <summary>
        /// The place chip ticked: 0 all, 1 recently used, 2 media folder, 3 downloaded.
        /// </summary>
        private int _place;

        /// <summary>
        /// The "Fits this drive" chip: on (the default) hides every file the target cannot read; off
        /// shows them greyed with the reason. Null when the request has no check, so nothing to hide.
        /// </summary>
        private ToggleButton? _fitChip;

        /// <summary>
        /// True while only files the target can read are listed.
        /// </summary>
        private bool _onlyFitting = true;

        /// <summary>
        /// A file was chosen.
        /// </summary>
        /// <param name="localPath">
        /// The file on this computer.
        /// </param>
        public delegate void MediaPicked(string localPath);

        /// <summary>
        /// Raised once, on the UI thread, when the user chooses a file; the window closes right after.
        /// </summary>
        public event MediaPicked? Picked;

        /// <summary>
        /// Creates the picker for one row.
        /// </summary>
        /// <param name="service">
        /// The catalogue service for the running machine.
        /// </param>
        /// <param name="request">
        /// What the row takes.
        /// </param>
        /// <param name="machineName">
        /// The machine's display name, for the title.
        /// </param>
        public MediaPickerWindow(MediaCatalogueService service, MediaPickRequest request, string machineName)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _request = request ?? throw new ArgumentNullException(nameof(request));

            Title = (string.IsNullOrEmpty(machineName) ? string.Empty : machineName + ": ") + "choose media for " + request.Description;
            Width = 1320;
            Height = 820;
            MinWidth = 960;
            MinHeight = 560;
            CanResize = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            this.Bind(BackgroundProperty, this.GetResourceObservable("WindowBackgroundBrush"));

            _localGrid = BuildLocalGrid();
            _localEmpty = MediaPickerParts.EmptyMessage("💾", "No files here yet", string.Empty);
            _localFilter = new TextBox
            {
                PlaceholderText = "Filter by name…",
                Width = 260,
                MinHeight = 32,
                VerticalContentAlignment = VerticalAlignment.Center,
                InnerLeftContent = new TextBlock { Text = "🔍", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Themes.ThemeBrushes.SecondaryText },
            };
            _localFilter.TextChanged += (_, _) => ShowLocalRows();
            _saveLocalButton = MediaPickerParts.ToolButton("Save to media folder");
            _saveLocalButton.IsEnabled = false;
            _saveLocalButton.Click += (_, _) => SaveSelectedLocal();
            ToolTip.SetTip(_saveLocalButton, "Copy the selected file into this machine's own media folder and keep it there.");

            _footerStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Themes.ThemeBrushes.SecondaryText };
            _footerProgress = new ProgressBar { Minimum = 0, Maximum = 1, Width = 200, Height = 6, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
            _okButton = MediaPickerParts.ToolButton("OK", accent: true);
            _okButton.MinWidth = 110;
            _okButton.IsDefault = true;
            _okButton.IsEnabled = false;
            _okButton.Click += (_, _) => OnOk();

            if (_service.Sources.Count > 0)
            {
                _online = new OnlineMediaPanel(_service, _request);
                _online.FileChosen += Choose;
                _online.FileSaved += _ => RefreshLocal();
                _online.StatusChanged += text =>
                {
                    _onlineStatus = text;
                    UpdateFooter();
                };
                _online.ProgressChanged += (visible, fraction) =>
                {
                    if (OnlineInFront())
                    {
                        _footerProgress.IsVisible = visible;
                        _footerProgress.Value = fraction;
                    }
                };
                _online.UseStateChanged += UpdateOk;
                _onlineStatus = _online.Status;
                _activity = new MediaActivityPanel(_service.Activity);
            }

            _tabs = new TabControl { Padding = new Thickness(0) };
            Content = BuildLayout(machineName);
            _tabs.SelectionChanged += (_, _) =>
            {
                _footerProgress.IsVisible = false;
                UpdateFooter();
                UpdateOk();
            };
            RefreshLocal();
        }

        /// <summary>
        /// The tabs shown: "This computer", and "Online" when the machine has an archive.
        /// </summary>
        public IReadOnlyList<string> TabNames { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// The files the This-computer tab found, before the place chips and the name filter.
        /// </summary>
        public IReadOnlyList<LocalMediaFile> LocalFiles => _localFiles;

        /// <summary>
        /// The rows the This-computer grid shows now.
        /// </summary>
        public IReadOnlyList<LocalMediaRow> LocalRows => _localRows;

        /// <summary>
        /// The service the picker reads; the opener prepares the chosen file with it
        /// (<see cref="MediaCatalogueService.PrepareForMount"/>) and records it as recently used
        /// (<see cref="MediaCatalogueService.RememberMounted"/>) once the mount worked.
        /// </summary>
        public MediaCatalogueService Service => _service;

        /// <summary>
        /// The kind of media being chosen.
        /// </summary>
        public MediaPickRequest Request => _request;

        /// <summary>
        /// The OK button; enabled when the tab in front has a file selected that the row takes.
        /// </summary>
        public Button OkButton => _okButton;

        /// <summary>
        /// The "Fits this drive" chip, for tests; null when the request carries no check.
        /// </summary>
        public ToggleButton? FitChip => _fitChip;

        /// <summary>
        /// Builds the picker for a machine class with the app's own catalogue (the default sites and
        /// the machine's media home), titled with the machine's display name.
        /// </summary>
        /// <param name="machineType">
        /// The running machine's class.
        /// </param>
        /// <param name="request">
        /// What the row takes.
        /// </param>
        /// <returns>
        /// The window; its <see cref="Service"/> prepares and records the mount.
        /// </returns>
        public static MediaPickerWindow ForMachine(Type machineType, MediaPickRequest request)
        {
            if (machineType == null)
            {
                throw new ArgumentNullException(nameof(machineType));
            }
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(), machineType);
            MediaPickerWindow window = new MediaPickerWindow(service, request, DisplayNameOf(machineType));
            // Decided 2026-10-31: the picker downloads and caches the online catalogue on its own,
            // checks it for changes when it is old, and types the releases in the background.
            window.BeginBackgroundWork();
            return window;
        }

        /// <summary>
        /// Starts the Online tab's own work: build the site indexes that are not on disk, check an
        /// old index against its site, type the releases not yet looked at. Does nothing for a
        /// machine without online sources. The constructor does not call this, so a picker built
        /// in a test touches no network.
        /// </summary>
        public void BeginBackgroundWork()
        {
            _online?.BeginBackgroundWork();
        }

        /// <summary>
        /// The name a machine class shows in the app: its <c>[Machine]</c> display name, or the class
        /// name when it has none.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public static string DisplayNameOf(Type machineType)
        {
            MachineAttribute? attr = (MachineAttribute?)Attribute.GetCustomAttribute(machineType, typeof(MachineAttribute), inherit: false);
            return attr != null && !string.IsNullOrEmpty(attr.DisplayName) ? attr.DisplayName : machineType.Name;
        }

        // ── Layout ──────────────────────────────────────────────────────────

        private Control BuildLayout(string machineName)
        {
            // Header: what is being chosen, for which machine, and what the row takes.
            StackPanel header = new StackPanel { Spacing = 3, Margin = new Thickness(24, 18, 24, 12) };
            header.Children.Add(new TextBlock
            {
                Text = "Choose " + _request.Description,
                FontSize = 22,
                FontWeight = FontWeight.SemiBold,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            });
            header.Children.Add(new TextBlock
            {
                Text = (string.IsNullOrEmpty(machineName) ? string.Empty : machineName + "   ·   ") + "takes " + DescribeExtensions(),
                Foreground = Themes.ThemeBrushes.SecondaryText,
            });

            List<string> names = new List<string>(2);
            _tabs.Items.Add(MakeTab("💾", "This computer", BuildLocalTab()));
            names.Add("This computer");
            if (_online != null)
            {
                _tabs.Items.Add(MakeTab("🌐", "Online", _online));
                names.Add("Online");
            }
            if (_activity != null)
            {
                // What the catalogue does in the background, and every site that failed.
                _tabs.Items.Add(MakeTab("📋", "Activity", _activity));
                names.Add("Activity");
            }
            TabNames = names;
            Border tabFrame = new Border
            {
                Margin = new Thickness(16, 0, 16, 0),
                Child = _tabs,
            };

            // Footer: status on the left, Cancel and OK on the right.
            Button cancel = MediaPickerParts.ToolButton("Cancel");
            cancel.MinWidth = 110;
            cancel.IsCancel = true;
            cancel.Click += (_, _) => Close();
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            buttons.Children.Add(cancel);
            buttons.Children.Add(_okButton);
            Grid footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            Grid.SetColumn(_footerProgress, 1);
            Grid.SetColumn(buttons, 2);
            footerGrid.Children.Add(_footerStatus);
            footerGrid.Children.Add(_footerProgress);
            footerGrid.Children.Add(buttons);
            Border footer = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(24, 12),
                Child = footerGrid,
            };

            DockPanel root = new DockPanel();
            DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
            root.Children.Add(header);
            root.Children.Add(footer);
            root.Children.Add(tabFrame);
            return root;
        }

        private static TabItem MakeTab(string symbol, string name, Control content)
        {
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(new TextBlock { Text = symbol, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            return new TabItem
            {
                Header = head,
                Content = content,
                FontSize = 15,
                MinHeight = 42,
                Padding = new Thickness(16, 6),
            };
        }

        private Control BuildLocalTab()
        {
            // Toolbar: name filter and place chips on the left, file actions on the right.
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            left.Children.Add(_localFilter);
            left.Children.Add(new Border { Width = 8 });
            string[] chipNames = { "All", "Recently used", "Media folder", "Downloaded" };
            for (int i = 0; i < chipNames.Length; i++)
            {
                int index = i;
                ToggleButton chip = new ToggleButton
                {
                    Content = chipNames[i],
                    Padding = new Thickness(14, 5),
                    MinHeight = 32,
                    CornerRadius = new CornerRadius(16),
                    IsChecked = i == 0,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                chip.Click += (_, _) => SelectPlace(index);
                _placeChips[i] = chip;
                left.Children.Add(chip);
            }
            if (_request.FitCheck != null)
            {
                // The machine can say which files its drive reads right now (a 400K drive and an 800K
                // disk). Ronny, 2026-11-02: the window must filter on the disks the machine actually
                // takes at the moment. On by default; off shows the refused files greyed, with why.
                left.Children.Add(new Border { Width = 8 });
                _fitChip = new ToggleButton
                {
                    Content = "Fits this drive",
                    Padding = new Thickness(14, 5),
                    MinHeight = 32,
                    CornerRadius = new CornerRadius(16),
                    IsChecked = true,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTip.SetTip(_fitChip, "On: only files this drive can read. Off: also the files it cannot read, greyed, with the reason.");
                _fitChip.Click += (_, _) =>
                {
                    _onlyFitting = _fitChip.IsChecked ?? false;
                    ShowLocalRows();
                };
                left.Children.Add(_fitChip);
            }
            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            Button browse = MediaPickerParts.ToolButton("Browse…");
            browse.Click += OnBrowseClicked;
            ToolTip.SetTip(browse, "Pick a file anywhere on this computer.");
            right.Children.Add(browse);
            right.Children.Add(_saveLocalButton);
            Button openFolder = MediaPickerParts.ToolButton("Open media folder");
            openFolder.Click += (_, _) => OpenFolder(StartFolder());
            ToolTip.SetTip(openFolder, StartFolder());
            right.Children.Add(openFolder);
            Grid toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);
            toolbar.Children.Add(left);
            toolbar.Children.Add(right);

            TextBlock folderLine = new TextBlock
            {
                Text = (_request.Categories.Length == 1 ? "Media folder for this kind: " : "Media folders for these kinds: ") + string.Join("   ·   ", MediaFolders()),
                Foreground = Themes.ThemeBrushes.SecondaryText,
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            Panel gridArea = new Panel();
            gridArea.Children.Add(_localGrid);
            gridArea.Children.Add(_localEmpty);

            DockPanel panel = new DockPanel { Margin = new Thickness(16, 14, 16, 12) };
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(folderLine, Avalonia.Controls.Dock.Bottom);
            panel.Children.Add(toolbar);
            panel.Children.Add(folderLine);
            panel.Children.Add(gridArea);
            return panel;
        }

        private DataGrid BuildLocalGrid()
        {
            DataGrid grid = MediaPickerParts.NewGrid();
            grid.Columns.Add(MediaPickerParts.BadgeColumn<LocalMediaRow>("Kind", 110));
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Name", nameof(LocalMediaRow.Name), nameof(LocalMediaRow.Name), new DataGridLength(3, DataGridLengthUnitType.Star)));
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Where", nameof(LocalMediaRow.Where), nameof(LocalMediaRow.Where), new DataGridLength(130)));
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Size", nameof(LocalMediaRow.Size), nameof(LocalMediaRow.SizeBytes), new DataGridLength(90), alignRight: true));
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Changed", nameof(LocalMediaRow.Modified), nameof(LocalMediaRow.ModifiedUtc), new DataGridLength(140)));
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Folder", nameof(LocalMediaRow.Folder), nameof(LocalMediaRow.Folder), new DataGridLength(2, DataGridLengthUnitType.Star)));
            // Why the drive cannot read the file, in the machine's own words; empty for a file it takes.
            grid.Columns.Add(MediaPickerParts.TextColumn<LocalMediaRow>("Note", nameof(LocalMediaRow.Problem), nameof(LocalMediaRow.Problem), new DataGridLength(3, DataGridLengthUnitType.Star)));
            grid.SelectionChanged += (_, _) => UpdateLocalButtons();
            grid.DoubleTapped += (_, _) => UseSelectedLocal();
            return grid;
        }

        private string DescribeExtensions()
        {
            if (_request.Extensions.Length == 0)
            {
                return "no file types";
            }
            return "." + string.Join("  .", _request.Extensions);
        }

        // The media folder of each kind the target takes.
        private string[] MediaFolders()
        {
            string[] folders = new string[_request.Categories.Length];
            for (int i = 0; i < folders.Length; i++)
            {
                folders[i] = RetroCorePaths.GetDeclaredMediaPath(_service.MachineType, _request.Categories[i]);
            }
            return folders;
        }

        /// <summary>
        /// The folder Browse… and "Open media folder" start in.
        /// </summary>
        /// <returns>
        /// The media folder of the one kind the target takes, or the machine's Media folder, which holds
        /// them all, for a target that takes several kinds.
        /// </returns>
        public string StartFolder()
        {
            return _request.Categories.Length == 1 ? MediaFolders()[0] : RetroCorePaths.GetMachineMediaRoot(_service.MachineType);
        }

        private bool OnlineInFront()
        {
            return _online != null && _tabs.SelectedIndex == 1;
        }

        private bool ActivityInFront()
        {
            return _activity != null && _tabs.SelectedIndex == 2;
        }

        // ── This computer ───────────────────────────────────────────────────

        private void RefreshLocal()
        {
            _localFiles = _service.ListLocalFiles(_request);
            int[] counts = new int[4];
            counts[0] = _localFiles.Length;
            for (int i = 0; i < _localFiles.Length; i++)
            {
                counts[PlaceIndex(_localFiles[i].Place)]++;
            }
            string[] chipNames = { "All", "Recently used", "Media folder", "Downloaded" };
            for (int i = 0; i < _placeChips.Length; i++)
            {
                _placeChips[i].Content = chipNames[i] + "  " + counts[i].ToString(CultureInfo.InvariantCulture);
            }
            ShowLocalRows();
        }

        private static int PlaceIndex(LocalMediaPlace place)
        {
            switch (place)
            {
                case LocalMediaPlace.Recent: return 1;
                case LocalMediaPlace.MediaFolder: return 2;
                case LocalMediaPlace.Downloads: return 3;
                default: return 0;
            }
        }

        private void SelectPlace(int index)
        {
            _place = index;
            for (int i = 0; i < _placeChips.Length; i++)
            {
                _placeChips[i].IsChecked = i == index;
            }
            ShowLocalRows();
        }

        /// <summary>
        /// Shows the local files that pass the place chip and the name filter.
        /// </summary>
        private void ShowLocalRows()
        {
            string filter = (_localFilter.Text ?? string.Empty).Trim();
            List<LocalMediaRow> rows = new List<LocalMediaRow>(_localFiles.Length);
            int fitting = 0;   // files the target reads, whatever the place and name filters say
            int hidden = 0;    // refused files kept out of the list by the "Fits this drive" chip
            for (int i = 0; i < _localFiles.Length; i++)
            {
                LocalMediaFile f = _localFiles[i];
                // The target (the machine's drive) says whether it can read this file.
                string? problem = _request.ProblemWith(f.Path);
                if (problem == null)
                {
                    fitting++;
                }
                if (_place != 0 && PlaceIndex(f.Place) != _place)
                {
                    continue;
                }
                if (filter.Length > 0 && f.FileName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (problem != null && _onlyFitting)
                {
                    // Filtered out: the drive cannot read it right now. The chip's count and the
                    // footer say how many, so the user knows where the file went.
                    hidden++;
                    continue;
                }
                // With the chip off a refused file stays in the list, greyed, with the reason in
                // its Note column, so the user sees why it is not offered.
                rows.Add(new LocalMediaRow(f, KindOfFile(f.Path), problem));
            }
            if (_fitChip != null)
            {
                _fitChip.Content = "Fits this drive  " + fitting.ToString(CultureInfo.InvariantCulture);
            }
            _localRows = rows;
            _localGrid.ItemsSource = MediaPickerParts.NewView(rows);
            _localEmpty.IsVisible = rows.Count == 0;
            if (_localEmpty.Children.Count >= 3 && _localEmpty.Children[1] is TextBlock head && _localEmpty.Children[2] is TextBlock hint)
            {
                if (_localFiles.Length == 0)
                {
                    head.Text = "No " + _request.Description + " files on this computer yet";
                    hint.Text = "Press Browse… to pick one from anywhere"
                        + (_online != null ? ", or find one on the Online tab." : ".");
                }
                else if (hidden > 0)
                {
                    head.Text = "No file here that this drive can read";
                    hint.Text = "Turn off \"Fits this drive\" to see the " + hidden.ToString(CultureInfo.InvariantCulture)
                        + " file(s) it cannot read, and why.";
                }
                else
                {
                    head.Text = "No file matches";
                    hint.Text = "Clear the name filter, or pick All.";
                }
            }
            if (_localFiles.Length == 0)
            {
                _localStatus = "Nothing found in the media folder, the recent list or the downloads.";
            }
            else
            {
                _localStatus = rows.Count.ToString(CultureInfo.InvariantCulture) + " of " + _localFiles.Length.ToString(CultureInfo.InvariantCulture) + " file(s) shown.";
                if (hidden > 0)
                {
                    _localStatus += " " + hidden.ToString(CultureInfo.InvariantCulture) + " hidden: this drive cannot read them (turn off \"Fits this drive\" to see why).";
                }
                _localStatus += " Double-click one, or select it and press OK.";
            }
            UpdateFooter();
            UpdateLocalButtons();
        }

        private string KindOfFile(string path)
        {
            string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (_request.TypeMap != null && _request.TypeMap.TryClassify(new[] { ext }, out MachineMediaType category))
            {
                return MediaTypeMap.Label(category);
            }
            return MediaTypeMap.Label(_request.CategoryOf(path));
        }

        private LocalMediaFile? SelectedLocal()
        {
            return _localGrid.SelectedItem is LocalMediaRow row ? row.File : null;
        }

        /// <summary>
        /// The selected local file when the target takes it; null when nothing is selected or the
        /// target refuses the selected file.
        /// </summary>
        private LocalMediaFile? SelectedUsableLocal()
        {
            return _localGrid.SelectedItem is LocalMediaRow row && row.Fits ? row.File : null;
        }

        private void UpdateLocalButtons()
        {
            LocalMediaFile? file = SelectedLocal();
            // A file already in the media folder is already kept there.
            _saveLocalButton.IsEnabled = file != null && !IsInMediaFolder(file.Path);
            // A refused file: say why in the footer, in the machine's words, while it is selected.
            if (_localGrid.SelectedItem is LocalMediaRow row && !row.Fits)
            {
                _localStatus = row.Problem;
                UpdateFooter();
            }
            UpdateOk();
        }

        private bool IsInMediaFolder(string path)
        {
            string full = Path.GetFullPath(path);
            string[] folders = MediaFolders();
            for (int i = 0; i < folders.Length; i++)
            {
                string folder = Path.GetFullPath(folders[i]).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (full.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private void UseSelectedLocal()
        {
            LocalMediaFile? file = SelectedUsableLocal();
            if (file != null)
            {
                Choose(file.Path);
            }
        }

        private void SaveSelectedLocal()
        {
            LocalMediaFile? file = SelectedLocal();
            if (file == null)
            {
                return;
            }
            try
            {
                string saved = _service.SaveToMediaFolder(file.Path, _request.CategoryOf(file.Path));
                RefreshLocal();
                _localStatus = "Saved to " + saved + ".";
            }
            catch (Exception ex)
            {
                _localStatus = "Could not save: " + ex.Message;
            }
            UpdateFooter();
        }

        // The system file dialog is only offered as an awaitable call by Avalonia; this handler
        // follows the pattern the Storage and Cartridge windows already use for their dialogs.
        private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
        {
            string[] dotted = new string[_request.Extensions.Length];
            for (int i = 0; i < dotted.Length; i++)
            {
                dotted[i] = "." + _request.Extensions[i];
            }
            FilePickerOpenOptions options = new FilePickerOpenOptions
            {
                Title = "Choose " + _request.Description,
                AllowMultiple = false,
                FileTypeFilter = FilePickerFilters.Build(_request.DescribeKinds() + " images", dotted),
            };
            string folder = StartFolder();
            try
            {
                // A machine's media folders are made when something first needs them. Without the folder
                // the dialog would open somewhere else, and the user would have to look for it.
                Directory.CreateDirectory(folder);
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The dialog still opens, just somewhere else.
                Logger.Log("[Storage] The media folder could not be opened for the file dialog: " + ex.Message, Logger.LogLevel.Warning);
            }
            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(options);
            if (picked.Count == 0)
            {
                return;
            }
            string? path = picked[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                _localStatus = "That file is not on this computer's disk.";
                UpdateFooter();
                return;
            }
            // A browsed file gets the same check as a listed one: the machine says whether its
            // drive can read it, and a refusal is shown here instead of mounted and read as "not a disk".
            string? problem = _request.ProblemWith(path);
            if (problem != null)
            {
                _localStatus = problem;
                UpdateFooter();
                return;
            }
            Choose(path);
        }

        // ── Footer ──────────────────────────────────────────────────────────

        private void OnOk()
        {
            if (OnlineInFront())
            {
                // Downloads first; FileChosen closes the window when the file is on disk.
                _online!.UseSelected();
                return;
            }
            UseSelectedLocal();
        }

        private void UpdateOk()
        {
            // The Activity tab only shows what happened; nothing there can be chosen.
            // A local file the target refuses (an 800K disk for a 400K drive) cannot be chosen.
            _okButton.IsEnabled = !ActivityInFront() && (OnlineInFront() ? _online!.CanUse : SelectedUsableLocal() != null);
        }

        private void UpdateFooter()
        {
            _footerStatus.Text = OnlineInFront() || ActivityInFront() ? _onlineStatus : _localStatus;
        }

        // ── Common ──────────────────────────────────────────────────────────

        private void Choose(string localPath)
        {
            Picked?.Invoke(localPath);
            Close();
        }

        private void OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _localStatus = "Could not open the folder: " + ex.Message;
                UpdateFooter();
            }
        }
    }
}
