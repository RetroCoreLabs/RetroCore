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
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Media.Catalogue;
using RetroCore.Media.Catalogue.Ratings;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Metadata window: edits the user's <c>Media/media-metadata.json</c> (this machine's
    /// platform, the emulator names sites use, the CPU families), imports the LaunchBox ratings,
    /// and starts the catalogue work again so the picker shows the change at once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: "one common json metadata, editable, maybe even a ui that is user
    /// friendly to maintain this common json, and to trigger testing and refresh." The file is
    /// laid over the metadata the catalogue package ships, entry by entry
    /// (<see cref="MediaMetadata.LayOver"/>), so this window writes only the user's own entries:
    /// a saved entry replaces the shipped one of the same name, and removing it brings the
    /// shipped one back. Lists show both, each marked shipped or yours.
    /// </para>
    /// <para>
    /// All reading, writing and importing is in the catalogue package (<see cref="MediaMetadata"/>,
    /// <see cref="MediaCatalogueService.ImportLaunchBoxRatings"/>); this window only shows it. An
    /// import runs on a worker thread and writes every step to the Activity tab.
    /// </para>
    /// </remarks>
    public sealed class MediaMetadataWindow : Window
    {
        private const double RowSpacing = 8;

        private readonly MediaCatalogueService _service;

        private readonly string _machineId;

        private readonly TextBox _platformName;

        private readonly TextBox _platformMachines;

        private readonly TextBox _platformCpu;

        private readonly TextBox _platformLaunchBox;

        private readonly ListBox _emulatorList;

        private readonly TextBox _emulatorName;

        private readonly TextBox _emulatorModel;

        private readonly TextBox _emulatorCpu;

        private readonly ListBox _familyList;

        private readonly TextBox _familyName;

        private readonly TextBox _familyCpus;

        private readonly TextBlock _ratingsLine;

        private readonly Button _importButton;

        private readonly Button _downloadButton;

        private readonly Button _rebuildButton;

        private readonly TextBlock _status;

        /// <summary>
        /// The user's own entries, as saved in their file.
        /// </summary>
        private MediaMetadata _user;

        private string[] _emulatorKeys = Array.Empty<string>();

        private string[] _familyKeys = Array.Empty<string>();

        private int _busy;

        /// <summary>
        /// The user saved the metadata, imported ratings or asked for the indexes again; the
        /// service has dropped what it had read.
        /// </summary>
        public delegate void MetadataChangedHandler();

        /// <summary>
        /// Raised on the UI thread after each change.
        /// </summary>
        public event MetadataChangedHandler? MetadataChanged;

        /// <summary>
        /// Creates the window for a machine's catalogue service.
        /// </summary>
        /// <param name="service">
        /// The service; its metadata, ratings and activity log are the ones shown.
        /// </param>
        /// <param name="machineName">
        /// The machine's display name, for the title.
        /// </param>
        public MediaMetadataWindow(MediaCatalogueService service, string machineName)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _machineId = MediaCatalogueRegistry.MachineIdOf(service.MachineType);
            string loadError = string.Empty;
            try
            {
                _user = MediaMetadata.LoadUser();
            }
            catch (InvalidDataException ex)
            {
                // Shown, and saving writes a good file over it; never silently ignored.
                _user = new MediaMetadata();
                loadError = ex.Message;
            }

            Title = (string.IsNullOrEmpty(machineName) ? string.Empty : machineName + ": ") + "media metadata";
            Width = 900;
            Height = 720;
            MinWidth = 680;
            MinHeight = 480;
            CanResize = true;
            this.Bind(BackgroundProperty, this.GetResourceObservable("WindowBackgroundBrush"));

            _platformName = new TextBox { PlaceholderText = "Commodore 64", MinWidth = 380 };
            _platformMachines = new TextBox { PlaceholderText = "Machine ids, comma between: c64, c64c", MinWidth = 380 };
            _platformCpu = new TextBox { PlaceholderText = "6510, 68000, 80386 — as a CPU family below names it", MinWidth = 380 };
            _platformLaunchBox = new TextBox { PlaceholderText = "The platform's name in LaunchBox: Commodore 64", MinWidth = 380 };
            _emulatorList = new ListBox { MinHeight = 110, MaxHeight = 180 };
            _emulatorList.SelectionChanged += (_, _) => PickEmulator();
            _emulatorName = new TextBox { PlaceholderText = "pce-macplus", MinWidth = 200 };
            _emulatorModel = new TextBox { PlaceholderText = "Macintosh Plus", MinWidth = 200 };
            _emulatorCpu = new TextBox { PlaceholderText = "68000", MinWidth = 120 };
            _familyList = new ListBox { MinHeight = 80, MaxHeight = 150 };
            _familyList.SelectionChanged += (_, _) => PickFamily();
            _familyName = new TextBox { PlaceholderText = "68k", MinWidth = 120 };
            _familyCpus = new TextBox { PlaceholderText = "Oldest first, comma between: 68000, 68010, 68020", MinWidth = 380 };
            _ratingsLine = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap };
            _importButton = new Button { Content = "Import LaunchBox Metadata.zip…", MinWidth = 220 };
            _importButton.Click += OnImportClicked;
            _downloadButton = new Button { Content = "Download ratings now", MinWidth = 180 };
            _downloadButton.Click += (_, _) => DownloadRatings();
            _rebuildButton = new Button { Content = "Rebuild this machine's indexes", MinWidth = 220 };
            _rebuildButton.Click += (_, _) => Rebuild();
            _status = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap };

            Content = BuildLayout();
            FillAll();
            SetStatus(loadError.Length > 0
                ? loadError + " Saving writes a new file over it."
                : "Your file: " + MediaMetadata.UserFilePath());
        }

        /// <summary>
        /// The emulator rows shown, each marked shipped or yours.
        /// </summary>
        public IReadOnlyList<string> EmulatorRows { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// The CPU family rows shown.
        /// </summary>
        public IReadOnlyList<string> FamilyRows { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// The ratings line: which file this machine is rated from, or why it is not.
        /// </summary>
        public string RatingsText => _ratingsLine.Text ?? string.Empty;

        /// <summary>
        /// The status line under the window.
        /// </summary>
        public string Status => _status.Text ?? string.Empty;

        /// <summary>
        /// True while an import runs on its worker.
        /// </summary>
        public bool IsBusy => Volatile.Read(ref _busy) != 0;

        /// <summary>
        /// Imports the LaunchBox ratings from a downloaded <c>Metadata.zip</c> on a worker thread,
        /// as the Import button does after the file dialog.
        /// </summary>
        /// <param name="zipPath">
        /// The zip.
        /// </param>
        public void ImportRatings(string zipPath)
        {
            if (Interlocked.Exchange(ref _busy, 1) != 0)
            {
                return;
            }
            UpdateButtons();
            SetStatus("Importing " + Path.GetFileName(zipPath) + "… (the Activity tab shows each step)");
            Thread worker = new Thread(() =>
            {
                string result;
                try
                {
                    MediaRatingsImport done = _service.ImportLaunchBoxRatings(zipPath);
                    result = "Imported " + done.Platforms.Count.ToString(CultureInfo.InvariantCulture) + " platform file(s) in "
                        + (done.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s"
                        + (done.Missing.Count > 0 ? "; LaunchBox has no platform named " + string.Join(", ", done.Missing) : string.Empty) + ".";
                }
                catch (Exception ex)
                {
                    // The service already wrote the error to the Activity tab.
                    result = "Import failed: " + ex.Message;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    Interlocked.Exchange(ref _busy, 0);
                    FillRatings();
                    UpdateButtons();
                    SetStatus(result);
                    MetadataChanged?.Invoke();
                });
            })
            { IsBackground = true, Name = "Media ratings import" };
            worker.Start();
        }

        /// <summary>
        /// Downloads the ratings database now and imports it, on a worker thread, as the
        /// "Download ratings now" button does; it fetches even when the copy is new enough.
        /// </summary>
        public void DownloadRatings()
        {
            if (Interlocked.Exchange(ref _busy, 1) != 0)
            {
                return;
            }
            UpdateButtons();
            SetStatus("Downloading the ratings database (about 109 MB)… (the Activity tab shows each step)");
            Thread worker = new Thread(() =>
            {
                string result;
                try
                {
                    MediaRatingsFetchResult done = _service.EnsureRatings(true, null);
                    result = done == MediaRatingsFetchResult.Imported ? "Ratings downloaded and imported."
                        : done == MediaRatingsFetchResult.Busy ? "Another download of the ratings is running; try again when it is done."
                        : done == MediaRatingsFetchResult.Off ? "The media metadata gives no download link for the LaunchBox ratings."
                        : "The ratings download failed; the Activity tab says why.";
                }
                catch (Exception ex)
                {
                    // Anything the service did not log itself is logged here, so the Activity tab has it.
                    _service.Activity.AddError(LaunchBoxRatingsImporter.DatabaseId, string.Empty, "The ratings download stopped", ex);
                    result = "The ratings download failed: " + ex.Message;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    Interlocked.Exchange(ref _busy, 0);
                    FillRatings();
                    UpdateButtons();
                    SetStatus(result);
                    MetadataChanged?.Invoke();
                });
            })
            { IsBackground = true, Name = "Media ratings download" };
            worker.Start();
        }

        // ── Layout ──────────────────────────────────────────────────────────

        private Control BuildLayout()
        {
            StackPanel root = new StackPanel { Spacing = RowSpacing, Margin = new Thickness(12) };
            root.Children.Add(Note("RetroCore ships this metadata; your file is laid over it, entry by entry. "
                + "What you save here replaces the shipped entry of the same name; removing it brings the shipped one back."));

            root.Children.Add(UiParts.Caption("This machine's platform (id " + _machineId + ")"));
            Grid platform = Form(4);
            AddFormRow(platform, 0, "Name", _platformName);
            AddFormRow(platform, 1, "Machines", _platformMachines);
            AddFormRow(platform, 2, "CPU", _platformCpu);
            AddFormRow(platform, 3, "LaunchBox name", _platformLaunchBox);
            root.Children.Add(platform);
            StackPanel platformButtons = Buttons();
            Button savePlatform = new Button { Content = "Save platform", MinWidth = 120 };
            savePlatform.Click += (_, _) => SavePlatform();
            platformButtons.Children.Add(savePlatform);
            Button resetPlatform = new Button { Content = "Use the shipped one", MinWidth = 140 };
            resetPlatform.Click += (_, _) => RemoveUserPlatform();
            platformButtons.Children.Add(resetPlatform);
            root.Children.Add(platformButtons);

            root.Children.Add(UiParts.Caption("Emulator names"));
            root.Children.Add(Note("A site that says which emulator runs a release (the Internet Archive does) gives a name such as pce-macplus; "
                + "this says which machine and CPU that is, so the picker can tell whether it runs here."));
            root.Children.Add(Framed(_emulatorList));
            StackPanel emulatorForm = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            emulatorForm.Children.Add(_emulatorName);
            emulatorForm.Children.Add(_emulatorModel);
            emulatorForm.Children.Add(_emulatorCpu);
            root.Children.Add(emulatorForm);
            StackPanel emulatorButtons = Buttons();
            Button saveEmulator = new Button { Content = "Save emulator name", MinWidth = 140 };
            saveEmulator.Click += (_, _) => SaveEmulator();
            emulatorButtons.Children.Add(saveEmulator);
            Button removeEmulator = new Button { Content = "Remove yours", MinWidth = 120 };
            removeEmulator.Click += (_, _) => RemoveEmulator();
            emulatorButtons.Children.Add(removeEmulator);
            root.Children.Add(emulatorButtons);

            root.Children.Add(UiParts.Caption("CPU families"));
            root.Children.Add(Note("Each family lists its CPUs oldest first: a release made for a later CPU is marked as needing a later CPU, "
                + "and one for another family as another CPU family."));
            root.Children.Add(Framed(_familyList));
            StackPanel familyForm = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            familyForm.Children.Add(_familyName);
            familyForm.Children.Add(_familyCpus);
            root.Children.Add(familyForm);
            StackPanel familyButtons = Buttons();
            Button saveFamily = new Button { Content = "Save CPU family", MinWidth = 140 };
            saveFamily.Click += (_, _) => SaveFamily();
            familyButtons.Children.Add(saveFamily);
            Button removeFamily = new Button { Content = "Remove yours", MinWidth = 120 };
            removeFamily.Click += (_, _) => RemoveFamily();
            familyButtons.Children.Add(removeFamily);
            root.Children.Add(familyButtons);

            root.Children.Add(UiParts.Caption("Ratings and refresh"));
            root.Children.Add(_ratingsLine);
            StackPanel ratingButtons = Buttons();
            ratingButtons.Children.Add(_downloadButton);
            ratingButtons.Children.Add(_importButton);
            ratingButtons.Children.Add(_rebuildButton);
            Button openFile = new Button { Content = "Open your file", MinWidth = 120 };
            openFile.Click += (_, _) => OpenFile();
            ratingButtons.Children.Add(openFile);
            root.Children.Add(ratingButtons);
            root.Children.Add(Note("The LaunchBox download is Metadata.zip from the LaunchBox Games Database (about 110 MB). "
                + "The import keeps only the platforms listed above with a LaunchBox name, and takes a while; it runs in the background."));
            root.Children.Add(_status);
            return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static TextBlock Note(string text)
        {
            return new TextBlock { Text = text, Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap };
        }

        private static Border Framed(Control child)
        {
            return new Border { BorderThickness = new Thickness(1), BorderBrush = Themes.ThemeBrushes.Border, Child = child };
        }

        private static StackPanel Buttons()
        {
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        }

        private static Grid Form(int rows)
        {
            RowDefinitions definitions = new RowDefinitions();
            for (int i = 0; i < rows; i++)
            {
                definitions.Add(new RowDefinition(GridLength.Auto));
            }
            return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = definitions, ColumnSpacing = 10, RowSpacing = 6 };
        }

        private static void AddFormRow(Grid form, int row, string caption, Control control)
        {
            TextBlock label = UiParts.Caption(caption, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            form.Children.Add(label);
            form.Children.Add(control);
        }

        // ── Filling ─────────────────────────────────────────────────────────

        private void FillAll()
        {
            FillPlatform();
            FillEmulators();
            FillFamilies();
            FillRatings();
            UpdateButtons();
        }

        private void FillPlatform()
        {
            MediaPlatform? platform = _service.Metadata.PlatformOf(_machineId);
            if (platform == null)
            {
                _platformName.Text = string.Empty;
                _platformMachines.Text = _machineId;
                _platformCpu.Text = string.Empty;
                _platformLaunchBox.Text = string.Empty;
                return;
            }
            _platformName.Text = platform.Name;
            _platformMachines.Text = string.Join(", ", platform.Machines);
            _platformCpu.Text = platform.Cpu;
            _platformLaunchBox.Text = platform.RatingsName(LaunchBoxRatingsImporter.DatabaseId) ?? string.Empty;
        }

        private void FillEmulators()
        {
            MediaMetadata merged = _service.Metadata;
            string[] keys = SortedKeys(merged.EmulatorNames);
            List<string> rows = new List<string>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                merged.TryGetEmulator(keys[i], out string model, out string cpu);
                rows.Add(keys[i] + "  →  " + model + ", " + cpu + "  [" + (_user.TryGetEmulator(keys[i], out _, out _) ? "yours" : "shipped") + "]");
            }
            _emulatorKeys = keys;
            EmulatorRows = rows;
            _emulatorList.ItemsSource = new List<string>(rows);
        }

        private void FillFamilies()
        {
            MediaMetadata merged = _service.Metadata;
            string[] keys = SortedKeys(merged.CpuFamilies);
            List<string> rows = new List<string>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                rows.Add(keys[i] + ":  " + string.Join(", ", merged.CpusOf(keys[i])) + "  [" + (_user.CpusOf(keys[i]).Length > 0 ? "yours" : "shipped") + "]");
            }
            _familyKeys = keys;
            FamilyRows = rows;
            _familyList.ItemsSource = new List<string>(rows);
        }

        private void FillRatings()
        {
            MediaPlatform? platform = _service.Metadata.PlatformOf(_machineId);
            string? name = platform?.RatingsName(LaunchBoxRatingsImporter.DatabaseId);
            MediaRatingIndex? ratings = _service.Ratings;
            if (name == null)
            {
                _ratingsLine.Text = "This machine's platform names no LaunchBox platform, so its releases are not rated. Fill in the LaunchBox name above.";
            }
            else if (ratings == null)
            {
                _ratingsLine.Text = "No ratings file for " + name + " yet. Download the ratings now, or import a LaunchBox download you already have." + FetchStateText();
            }
            else
            {
                int rated = 0;
                for (int i = 0; i < ratings.Entries.Count; i++)
                {
                    if (ratings.Entries[i].Rating != null)
                    {
                        rated++;
                    }
                }
                _ratingsLine.Text = "Rated from LaunchBox " + name + ": " + rated.ToString("N0", CultureInfo.InvariantCulture) + " of "
                    + ratings.Entries.Count.ToString("N0", CultureInfo.InvariantCulture) + " title(s) have a rating; file made "
                    + ratings.BuiltUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "." + FetchStateText();
            }
        }

        /// <summary>
        /// The last fetch of the ratings database in words, for the ratings line; empty when the
        /// catalogue has no cache folder or never fetched it.
        /// </summary>
        private string FetchStateText()
        {
            string? cache = _service.CacheDirectory;
            if (string.IsNullOrEmpty(cache))
            {
                return string.Empty;
            }
            MediaRatingsFetchState state = MediaRatingsFetchState.Load(cache, LaunchBoxRatingsImporter.DatabaseId);
            string text = string.Empty;
            if (state.LastSuccessUtc.HasValue)
            {
                text += " Last downloaded " + state.LastSuccessUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ".";
            }
            if (state.LastError.Length > 0 && state.LastAttemptUtc.HasValue)
            {
                text += " The try at " + state.LastAttemptUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " failed: " + state.LastError;
            }
            return text;
        }

        private void UpdateButtons()
        {
            bool idle = !IsBusy;
            _importButton.IsEnabled = idle;
            _downloadButton.IsEnabled = idle;
            _rebuildButton.IsEnabled = idle;
        }

        private static string[] SortedKeys(IReadOnlyCollection<string> keys)
        {
            string[] result = new string[keys.Count];
            int n = 0;
            IEnumerator<string> e = keys.GetEnumerator();
            while (e.MoveNext())
            {
                result[n++] = e.Current;
            }
            Array.Sort(result, StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static string[] SplitList(string? text)
        {
            string[] parts = (text ?? string.Empty).Split(',');
            List<string> result = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length > 0)
                {
                    result.Add(part);
                }
            }
            return result.ToArray();
        }

        // ── Actions ─────────────────────────────────────────────────────────

        private void PickEmulator()
        {
            int at = _emulatorList.SelectedIndex;
            if (at < 0 || at >= _emulatorKeys.Length)
            {
                return;
            }
            _service.Metadata.TryGetEmulator(_emulatorKeys[at], out string model, out string cpu);
            _emulatorName.Text = _emulatorKeys[at];
            _emulatorModel.Text = model;
            _emulatorCpu.Text = cpu;
        }

        private void PickFamily()
        {
            int at = _familyList.SelectedIndex;
            if (at < 0 || at >= _familyKeys.Length)
            {
                return;
            }
            _familyName.Text = _familyKeys[at];
            _familyCpus.Text = string.Join(", ", _service.Metadata.CpusOf(_familyKeys[at]));
        }

        private void SavePlatform()
        {
            string name = (_platformName.Text ?? string.Empty).Trim();
            string[] machines = SplitList(_platformMachines.Text);
            if (name.Length == 0 || machines.Length == 0)
            {
                SetStatus("A platform needs a name and at least one machine id.");
                return;
            }
            // The other ratings databases a platform names are kept; this window edits LaunchBox's.
            Dictionary<string, string> ratings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            MediaPlatform? current = _service.Metadata.PlatformOf(_machineId);
            if (current != null)
            {
                IEnumerator<KeyValuePair<string, string>> r = current.Ratings.GetEnumerator();
                while (r.MoveNext())
                {
                    ratings[r.Current.Key] = r.Current.Value;
                }
            }
            string launchBox = (_platformLaunchBox.Text ?? string.Empty).Trim();
            if (launchBox.Length > 0)
            {
                ratings[LaunchBoxRatingsImporter.DatabaseId] = launchBox;
            }
            else
            {
                ratings.Remove(LaunchBoxRatingsImporter.DatabaseId);
            }
            if (current != null && !string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                // Renamed: the old entry of the user's must not keep claiming the machine.
                _user.RemovePlatform(current.Name);
            }
            _user.SetPlatform(new MediaPlatform(name, machines, (_platformCpu.Text ?? string.Empty).Trim(), ratings));
            SaveAndReload("Platform " + name + " saved.");
        }

        private void RemoveUserPlatform()
        {
            MediaPlatform? current = _service.Metadata.PlatformOf(_machineId);
            if (current == null || !_user.RemovePlatform(current.Name))
            {
                SetStatus("Your file has no platform for this machine; the shipped one is in use.");
                return;
            }
            SaveAndReload("Your platform " + current.Name + " removed; the shipped one is in use again.");
        }

        private void SaveEmulator()
        {
            string name = (_emulatorName.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                SetStatus("Type the emulator name the site uses.");
                return;
            }
            _user.SetEmulator(name, (_emulatorModel.Text ?? string.Empty).Trim(), (_emulatorCpu.Text ?? string.Empty).Trim());
            SaveAndReload("Emulator name " + name + " saved.");
        }

        private void RemoveEmulator()
        {
            string name = (_emulatorName.Text ?? string.Empty).Trim();
            if (!_user.RemoveEmulator(name))
            {
                SetStatus("Your file has no emulator name " + name + "; a shipped one cannot be removed, only replaced.");
                return;
            }
            SaveAndReload("Your emulator name " + name + " removed.");
        }

        private void SaveFamily()
        {
            string name = (_familyName.Text ?? string.Empty).Trim();
            string[] cpus = SplitList(_familyCpus.Text);
            if (name.Length == 0 || cpus.Length == 0)
            {
                SetStatus("A CPU family needs a name and at least one CPU.");
                return;
            }
            _user.SetCpuFamily(name, cpus);
            SaveAndReload("CPU family " + name + " saved.");
        }

        private void RemoveFamily()
        {
            string name = (_familyName.Text ?? string.Empty).Trim();
            if (!_user.RemoveCpuFamily(name))
            {
                SetStatus("Your file has no CPU family " + name + "; a shipped one cannot be removed, only replaced.");
                return;
            }
            SaveAndReload("Your CPU family " + name + " removed.");
        }

        private void Rebuild()
        {
            // The picker's background work builds every index again once they are dropped.
            _service.RefreshIndexes();
            _service.ReloadMetadata();
            FillAll();
            SetStatus("Indexes dropped; the picker builds them again now (the Activity tab shows each site).");
            MetadataChanged?.Invoke();
        }

        private void SaveAndReload(string message)
        {
            try
            {
                _user.Save(MediaMetadata.UserFilePath());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Could not save " + MediaMetadata.UserFilePath() + ": " + ex.Message);
                return;
            }
            _service.ReloadMetadata();
            FillAll();
            SetStatus(message + " Written to " + MediaMetadata.UserFilePath() + ".");
            MetadataChanged?.Invoke();
        }

        // The system file dialog is only offered as an awaitable call by Avalonia; this handler
        // follows the pattern the media picker and the Storage window already use for their dialogs.
        private async void OnImportClicked(object? sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose the LaunchBox Metadata.zip",
                AllowMultiple = false,
                FileTypeFilter = FilePickerFilters.Build("LaunchBox metadata", new[] { ".zip" }),
            });
            if (picked.Count == 0)
            {
                return;
            }
            string? path = picked[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                SetStatus("That file is not on this computer's disk.");
                return;
            }
            ImportRatings(path);
        }

        private void OpenFile()
        {
            string path = MediaMetadata.UserFilePath();
            try
            {
                if (!File.Exists(path))
                {
                    _user.Save(path);
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus("Could not open the file: " + ex.Message);
            }
        }

        private void SetStatus(string text)
        {
            _status.Text = text;
        }
    }
}
