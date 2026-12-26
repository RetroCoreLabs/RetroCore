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
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Sites window: where the user adds a web archive to a machine, switches a shipped one
    /// off, or removes one of their own, without a rebuild. Writes the same
    /// <c>Media/online-sources.json</c> a person can edit by hand (<see cref="OnlineSourcesFile"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Decided 2026-10-31: sites come and go, so the links are data. A site is a shape the app
    /// knows (a provider: the Internet Archive, World of Dragon, a web folder, a list page) plus
    /// a root for this machine (a collection, a folder, a page) and the shape's settings. The
    /// window lists what the machine has now, built in or from the file, and offers a form.
    /// </para>
    /// <para>
    /// Asked for 2026-11-01: the form works out how to read a site by itself. The user pastes an
    /// address and presses Find; <see cref="MediaSiteFinder"/> (in the catalogue package, not
    /// here) reads it once and picks the shape, the root and the settings, says in words how it
    /// reads the site, and shows the first releases. Every setting of the chosen shape is a
    /// labelled box with its help, so a guess can be corrected and looked at again with Preview
    /// before Add saves it. Find and Preview run on a worker thread and never change the
    /// program's own providers. Saving reloads the service's sources and raises
    /// <see cref="SourcesChanged"/>, so the Online tab follows at once.
    /// </para>
    /// <para>
    /// Also asked for 2026-11-01: a site whose robots.txt forbids programs but which offers
    /// everything as one zip (bbcmicro.co.uk's Links page) is added from that zip. The user
    /// downloads it in a browser and picks it with "Add a downloaded archive"; the catalogue
    /// package unpacks it once (<see cref="MediaArchiveImport"/>) and makes it a source of every
    /// machine of the platform (<see cref="MediaCatalogueService.AddImportedArchive"/>), so it is
    /// ready on every later start with no network.
    /// </para>
    /// </remarks>
    public sealed class MediaSourcesWindow : Window
    {
        private const double RowSpacing = 8;

        private readonly MediaCatalogueService _service;

        private readonly OnlineSourcesFile _file;

        private readonly string _machineId;

        private readonly MediaSiteFinder? _finder;

        private readonly ListBox _list;

        private readonly TextBox _addressBox;

        private readonly Button _findButton;

        private readonly TextBlock _explanation;

        private readonly ComboBox _siteBox;

        private readonly TextBox _rootBox;

        private readonly TextBox _descriptionBox;

        private readonly Grid _settingsGrid;

        private readonly Dictionary<string, TextBox> _settingBoxes = new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);

        private readonly ListBox _previewList;

        private readonly Button _previewButton;

        private readonly Button _addButton;

        private readonly Button _removeButton;

        private readonly Button _switchOffButton;

        private readonly Button _archiveButton;

        private readonly TextBlock _status;

        private bool _busy;

        /// <summary>
        /// The user changed the sources file and the service has reloaded its sources.
        /// </summary>
        public delegate void SourcesChangedHandler();

        /// <summary>
        /// One look at a site, run on the worker thread.
        /// </summary>
        /// <returns>
        /// What the look found.
        /// </returns>
        private delegate MediaSiteProbe ProbeWork();

        /// <summary>
        /// Raised on the UI thread after a save.
        /// </summary>
        public event SourcesChangedHandler? SourcesChanged;

        /// <summary>
        /// Creates the window for a machine's catalogue service.
        /// </summary>
        /// <param name="service">The service; its registry supplies the shapes, the transport and the user's file.</param>
        /// <param name="machineName">The machine's display name, for the title.</param>
        public MediaSourcesWindow(MediaCatalogueService service, string machineName)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _machineId = MediaCatalogueRegistry.MachineIdOf(service.MachineType);
            OnlineSourcesFile? file = service.Registry.UserSources;
            if (file == null)
            {
                // A registry built without the user's file (a test, a host that never read it): read it now.
                file = OnlineSourcesFile.LoadDefault();
                service.Registry.UseUserSources(file);
                service.ReloadSources();
            }
            _file = file;
            // The program's transport, so a look obeys robots.txt like everything else.
            _finder = service.Registry.Transport != null ? new MediaSiteFinder(service.Registry.Transport) : null;

            Title = (string.IsNullOrEmpty(machineName) ? string.Empty : machineName + ": ") + "online sites";
            Width = 900;
            Height = 720;
            MinWidth = 640;
            MinHeight = 480;
            CanResize = true;
            this.Bind(BackgroundProperty, this.GetResourceObservable("WindowBackgroundBrush"));

            _list = new ListBox { MinHeight = 120, MaxHeight = 200 };
            _list.SelectionChanged += (_, _) => UpdateButtons();
            _addressBox = new TextBox { Name = "AddressBox", PlaceholderText = "Paste the address of a page that lists disks, a web folder, a list file or an Internet Archive collection", MinWidth = 420 };
            _findButton = new Button { Content = "Find", MinWidth = 90 };
            _findButton.Click += (_, _) => StartFind();
            _explanation = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Themes.ThemeBrushes.PrimaryText };
            _siteBox = new ComboBox { MinWidth = 280 };
            _siteBox.SelectionChanged += (_, _) => FillSettings(null);
            _rootBox = new TextBox { Name = "RootBox", PlaceholderText = "Filled in by Find; or type the shape's root yourself", MinWidth = 380 };
            _descriptionBox = new TextBox { Name = "DescriptionBox", PlaceholderText = "What it is, for the list", MinWidth = 380 };
            _settingsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 6 };
            _previewList = new ListBox { MinHeight = 80, MaxHeight = 180 };
            _previewButton = new Button { Content = "Preview", MinWidth = 90 };
            _previewButton.Click += (_, _) => StartPreview();
            _addButton = new Button { Content = "Add", MinWidth = 90 };
            _addButton.Click += (_, _) => Add();
            _removeButton = new Button { Content = "Remove", MinWidth = 90, IsEnabled = false };
            _removeButton.Click += (_, _) => RemoveSelected();
            _switchOffButton = new Button { Content = "Switch off", MinWidth = 90, IsEnabled = false };
            _switchOffButton.Click += (_, _) => SwitchOffSelected();
            _archiveButton = new Button { Content = "Add a downloaded archive…", MinWidth = 200 };
            _archiveButton.Click += OnPickArchiveClicked;
            _status = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap };

            Content = BuildLayout();
            FillSites();
            FillList();
            SetStatus(_file.LoadError != null
                ? "The sources file could not be read: " + _file.LoadError + " Saving will overwrite it."
                : "Sites file: " + _file.Path);
        }

        /// <summary>
        /// The rows of the list, one per site the machine has now, as shown to the user.
        /// </summary>
        public IReadOnlyList<string> Rows { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// The rows of the preview: the first releases the last Find or Preview showed.
        /// </summary>
        public IReadOnlyList<string> PreviewRows { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// How the last Find or Preview reads the site, in plain words.
        /// </summary>
        public string Explanation => _explanation.Text ?? string.Empty;

        /// <summary>
        /// True while a Find or Preview runs on its worker thread.
        /// </summary>
        public bool IsBusy => _busy;

        /// <summary>
        /// The id of the shape picked in the form, or empty.
        /// </summary>
        public string SelectedSiteId => SelectedProvider()?.SiteId ?? string.Empty;

        /// <summary>
        /// The text of one setting box of the picked shape.
        /// </summary>
        /// <param name="name">
        /// The setting's name, as the sources file names it.
        /// </param>
        /// <returns>
        /// The text, or null when the picked shape has no such setting.
        /// </returns>
        public string? SettingText(string name)
        {
            return _settingBoxes.TryGetValue(name, out TextBox? box) ? box.Text ?? string.Empty : null;
        }

        // ── Layout ──────────────────────────────────────────────────────────

        private Control BuildLayout()
        {
            StackPanel root = new StackPanel { Spacing = RowSpacing, Margin = new Thickness(12) };
            root.Children.Add(new TextBlock
            {
                Text = "Web archives for this machine (id " + _machineId + "). Shipped ones come from the list built into the program (online-sources.json in the catalogue); "
                    + "yours come from the sites file and win over them.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            root.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Themes.ThemeBrushes.Border, Child = _list });

            StackPanel listButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            listButtons.Children.Add(_switchOffButton);
            listButtons.Children.Add(_removeButton);
            Button openFile = new Button { Content = "Open sites file", MinWidth = 120 };
            openFile.Click += (_, _) => OpenFile();
            listButtons.Children.Add(openFile);
            root.Children.Add(listButtons);

            root.Children.Add(UiParts.Caption("Add a site"));
            Grid find = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            Grid.SetColumn(_findButton, 1);
            find.Children.Add(_addressBox);
            find.Children.Add(_findButton);
            root.Children.Add(find);
            root.Children.Add(_explanation);

            Grid form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 10, RowSpacing = 6 };
            AddFormRow(form, 0, "Shape", _siteBox);
            AddFormRow(form, 1, "Root", _rootBox);
            AddFormRow(form, 2, "Description", _descriptionBox);
            root.Children.Add(form);
            root.Children.Add(UiParts.Caption("Settings of this shape", 0));
            root.Children.Add(_settingsGrid);

            StackPanel formButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            formButtons.Children.Add(_previewButton);
            formButtons.Children.Add(_addButton);
            root.Children.Add(formButtons);
            root.Children.Add(UiParts.Caption("Preview", 0));
            root.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Themes.ThemeBrushes.Border, Child = _previewList });
            root.Children.Add(new TextBlock
            {
                Text = "Find reads the address once and picks the shape and its settings; change any setting and press Preview to look again. "
                    + "Use * as the machine id in the file for a site every machine should see.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });

            root.Children.Add(UiParts.Caption("Add a downloaded archive"));
            root.Children.Add(new TextBlock
            {
                Text = "Some sites do not allow programs to read them, but offer everything as one zip for you to download "
                    + "(bbcmicro.co.uk: its Links page, \"All files with original disc names\"). Download the zip in your browser, then pick it here. "
                    + "RetroCore unpacks it once into " + MediaArchiveImport.ArchivesFolder() + " and lists its games from then on, with no network, "
                    + "for every model of this computer. Pick a newer zip of the same name to update it.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            root.Children.Add(_archiveButton);
            root.Children.Add(_status);
            return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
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

        private void FillSites()
        {
            List<string> names = new List<string>();
            IReadOnlyList<IMediaCatalogueProvider> providers = _service.Registry.Providers;
            for (int i = 0; i < providers.Count; i++)
            {
                names.Add(providers[i].DisplayName + "  (" + providers[i].SiteId + ")");
            }
            _siteBox.ItemsSource = names;
            if (names.Count > 0)
            {
                _siteBox.SelectedIndex = 0;
            }
        }

        // One labelled box per setting of the picked shape, its help as the watermark and the tip;
        // filled from values when given.
        private void FillSettings(IReadOnlyDictionary<string, string>? values)
        {
            _settingsGrid.Children.Clear();
            _settingsGrid.RowDefinitions.Clear();
            _settingBoxes.Clear();
            IMediaCatalogueProvider? provider = SelectedProvider();
            MediaSiteParameter[] parameters = provider != null ? MediaSiteFinder.ParametersOf(provider.SiteId) : Array.Empty<MediaSiteParameter>();
            if (parameters.Length == 0)
            {
                _settingsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                _settingsGrid.Children.Add(new TextBlock { Text = "This shape has no settings.", Foreground = Themes.ThemeBrushes.SecondaryText });
                return;
            }
            for (int i = 0; i < parameters.Length; i++)
            {
                MediaSiteParameter p = parameters[i];
                _settingsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                TextBox box = new TextBox { Name = "Setting_" + p.Name, PlaceholderText = p.Help, MinWidth = 380 };
                ToolTip.SetTip(box, p.Help);
                if (values != null && values.TryGetValue(p.Name, out string? value))
                {
                    box.Text = value;
                }
                _settingBoxes[p.Name] = box;
                AddFormRow(_settingsGrid, i, p.Label, box);
            }
        }

        private void FillList()
        {
            List<string> rows = new List<string>();
            IReadOnlyList<MediaCatalogueSource> sources = _service.Sources;
            for (int i = 0; i < sources.Count; i++)
            {
                MediaCatalogueSource s = sources[i];
                string origin = s.Origin == MediaCatalogueSourceOrigin.UserFile ? "yours" : "shipped";
                rows.Add(s.Provider.DisplayName + "  " + s.Root + (s.Declaration.Description.Length > 0 ? "  —  " + s.Declaration.Description : string.Empty) + "  [" + origin + "]");
            }
            // Switched-off shipped sources are listed too, so they can be found and switched back on.
            OnlineSourcesFile.Entry[] mine = _file.ForMachine(_machineId);
            for (int i = 0; i < mine.Length; i++)
            {
                if (!mine[i].Enabled)
                {
                    rows.Add(mine[i].Site + "  " + mine[i].Root + "  [switched off by you]");
                }
            }
            Rows = rows;
            _list.ItemsSource = new List<string>(rows);
            UpdateButtons();
        }

        private void ShowProbe(MediaSiteProbe probe, bool fromFind)
        {
            if (fromFind && probe.SiteId.Length > 0)
            {
                int index = IndexOfSite(probe.SiteId);
                if (index >= 0)
                {
                    _siteBox.SelectedIndex = index;
                }
                _rootBox.Text = probe.Root;
                FillSettings(probe.Parameters);
            }
            List<string> rows = new List<string>(probe.Sample.Length);
            for (int i = 0; i < probe.Sample.Length; i++)
            {
                MediaCatalogueItem it = probe.Sample[i];
                string file = it.SingleFile != null ? it.SingleFile.FileName : it.Path;
                rows.Add(it.Title + (it.Publisher.Length > 0 ? "  (" + it.Publisher + ")" : string.Empty) + "  —  " + file);
            }
            PreviewRows = rows;
            _previewList.ItemsSource = new List<string>(rows);
            string words = probe.Explanation;
            if (probe.Error.Length > 0)
            {
                words = (words.Length > 0 ? words + " " : string.Empty) + "It failed: " + probe.Error;
            }
            _explanation.Text = words;
            _explanation.Foreground = probe.Found ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.Error;
            SetStatus(probe.Found
                ? (fromFind ? "Found. Check the preview, add a description, then Add." : "Preview updated.")
                : "Nothing to add yet.");
        }

        private void UpdateButtons()
        {
            int index = _list.SelectedIndex;
            IReadOnlyList<MediaCatalogueSource> sources = _service.Sources;
            bool onSource = index >= 0 && index < sources.Count;
            bool onSwitchedOff = index >= sources.Count && index < Rows.Count;
            _switchOffButton.IsEnabled = !_busy && onSource && sources[index].Origin == MediaCatalogueSourceOrigin.BuiltIn;
            _switchOffButton.Content = "Switch off";
            _removeButton.IsEnabled = !_busy && ((onSource && sources[index].Origin == MediaCatalogueSourceOrigin.UserFile) || onSwitchedOff);
            _removeButton.Content = onSwitchedOff ? "Switch back on" : "Remove";
            _findButton.IsEnabled = !_busy && _finder != null;
            _previewButton.IsEnabled = !_busy && _finder != null;
            _addButton.IsEnabled = !_busy;
            _archiveButton.IsEnabled = !_busy;
        }

        // ── Actions ─────────────────────────────────────────────────────────

        private IMediaCatalogueProvider? SelectedProvider()
        {
            int index = _siteBox.SelectedIndex;
            IReadOnlyList<IMediaCatalogueProvider> providers = _service.Registry.Providers;
            return index >= 0 && index < providers.Count ? providers[index] : null;
        }

        private int IndexOfSite(string siteId)
        {
            IReadOnlyList<IMediaCatalogueProvider> providers = _service.Registry.Providers;
            for (int i = 0; i < providers.Count; i++)
            {
                if (string.Equals(providers[i].SiteId, siteId, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private Dictionary<string, string> TypedSettings()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, TextBox>.Enumerator e = _settingBoxes.GetEnumerator();
            while (e.MoveNext())
            {
                string value = (e.Current.Value.Text ?? string.Empty).Trim();
                if (value.Length > 0)
                {
                    map[e.Current.Key] = value;
                }
            }
            return map;
        }

        private void StartFind()
        {
            string address = (_addressBox.Text ?? string.Empty).Trim();
            if (_finder == null || _busy)
            {
                return;
            }
            if (address.Length == 0)
            {
                SetStatus("Paste a web address first.");
                return;
            }
            MediaSiteFinder finder = _finder;
            RunLook("Reading " + address + "…", () => finder.Find(address), true);
        }

        private void StartPreview()
        {
            IMediaCatalogueProvider? provider = SelectedProvider();
            string root = (_rootBox.Text ?? string.Empty).Trim();
            if (_finder == null || _busy)
            {
                return;
            }
            if (provider == null || root.Length == 0)
            {
                SetStatus("Pick a shape and give a root first, or paste an address and press Find.");
                return;
            }
            MediaSiteFinder finder = _finder;
            string siteId = provider.SiteId;
            Dictionary<string, string> settings = TypedSettings();
            RunLook("Looking at " + provider.DisplayName + " " + root + "…", () => finder.Preview(siteId, root, settings), false);
        }

        // Runs one look on a worker thread and shows it on the UI thread.
        private void RunLook(string message, ProbeWork work, bool fromFind)
        {
            _busy = true;
            UpdateButtons();
            SetStatus(message);
            Thread worker = new Thread(() =>
            {
                MediaSiteProbe probe;
                try
                {
                    probe = work();
                }
                catch (Exception ex)
                {
                    probe = new MediaSiteProbe(string.Empty, string.Empty, new Dictionary<string, string>(), string.Empty, Array.Empty<MediaCatalogueItem>(), 0, ex.Message);
                }
                Dispatcher.UIThread.Post(() =>
                {
                    _busy = false;
                    UpdateButtons();
                    ShowProbe(probe, fromFind);
                });
            })
            { IsBackground = true, Name = "MediaSources look" };
            worker.Start();
        }

        /// <summary>
        /// Imports a whole-site zip the user downloaded: unpacks it on a worker thread, then adds
        /// it as a source of every machine of this machine's platform and shows what it lists.
        /// </summary>
        /// <param name="zipPath">
        /// The downloaded zip.
        /// </param>
        /// <remarks>
        /// The button calls this after the file dialog; a test calls it directly.
        /// </remarks>
        public void ImportArchive(string zipPath)
        {
            if (_busy || string.IsNullOrEmpty(zipPath))
            {
                return;
            }
            _busy = true;
            UpdateButtons();
            string zipName = Path.GetFileName(zipPath);
            SetStatus("Unpacking " + zipName + "…");
            string archives = MediaArchiveImport.ArchivesFolder();
            Thread worker = new Thread(() =>
            {
                MediaArchiveImportResult? result = null;
                string error = string.Empty;
                try
                {
                    result = MediaArchiveImport.Import(zipPath, archives, (stage, done, total) =>
                    {
                        // One line in a hundred, not one per file: the BBC zip holds 4 143.
                        if (done == total || done % 100 == 0)
                        {
                            string line = stage.StartsWith("Unpacking", StringComparison.Ordinal)
                                ? "Unpacking " + zipName + ": " + done.ToString("N0", CultureInfo.InvariantCulture) + " of " + total.ToString("N0", CultureInfo.InvariantCulture) + " files…"
                                : stage + "…";
                            Dispatcher.UIThread.Post(() => SetStatus(line));
                        }
                    });
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                Dispatcher.UIThread.Post(() => FinishImport(result, zipName, error));
            })
            { IsBackground = true, Name = "MediaSources archive import" };
            worker.Start();
        }

        // On the UI thread: the import is done, so make it a source and show it.
        private void FinishImport(MediaArchiveImportResult? result, string zipName, string error)
        {
            _busy = false;
            UpdateButtons();
            if (result == null)
            {
                _explanation.Text = "The archive was not imported: " + error;
                _explanation.Foreground = Themes.ThemeBrushes.Error;
                SetStatus("Not imported: " + error);
                return;
            }
            string[] machines;
            try
            {
                machines = _service.AddImportedArchive(result, zipName);
            }
            catch (Exception ex)
            {
                _explanation.Text = result.Explanation + " It could not be added to the sites file: " + ex.Message;
                _explanation.Foreground = Themes.ThemeBrushes.Error;
                SetStatus("The sites file could not be written: " + ex.Message);
                return;
            }
            List<string> rows = new List<string>(Math.Min(MediaSiteFinder.SampleSize, result.Items.Length));
            for (int i = 0; i < result.Items.Length && i < MediaSiteFinder.SampleSize; i++)
            {
                MediaCatalogueItem it = result.Items[i];
                rows.Add(it.Title + (it.Publisher.Length > 0 ? "  (" + it.Publisher + ")" : string.Empty) + "  —  " + it.SingleFile!.FileName);
            }
            PreviewRows = rows;
            _previewList.ItemsSource = new List<string>(rows);
            _explanation.Text = result.Explanation;
            _explanation.Foreground = Themes.ThemeBrushes.PrimaryText;
            FillList();
            SetStatus("Added " + zipName + " for " + string.Join(", ", machines) + ". Saved to " + _file.Path);
            SourcesChanged?.Invoke();
        }

        // The system file dialog is only offered as an awaitable call by Avalonia; this handler
        // follows the pattern the picker and the Storage window already use for their dialogs.
        private async void OnPickArchiveClicked(object? sender, RoutedEventArgs e)
        {
            FilePickerOpenOptions options = new FilePickerOpenOptions
            {
                Title = "Choose the archive zip you downloaded",
                AllowMultiple = false,
                FileTypeFilter = FilePickerFilters.Build("Zip archives", new[] { ".zip" }),
            };
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(downloads))
            {
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(downloads);
            }
            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(options);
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
            ImportArchive(path);
        }

        private void Add()
        {
            IMediaCatalogueProvider? provider = SelectedProvider();
            string root = (_rootBox.Text ?? string.Empty).Trim();
            if (provider == null || root.Length == 0)
            {
                SetStatus("Pick a shape and give a root first, or paste an address and press Find.");
                return;
            }
            Dictionary<string, string> settings = TypedSettings();
            // The shape checks its settings now, so a bad one is said here and not at the next search.
            string? refused = MediaSiteFinder.CheckSettings(provider.SiteId, root, settings);
            if (refused != null)
            {
                SetStatus("Not added: " + refused);
                return;
            }
            _file.Put(new OnlineSourcesFile.Entry(_machineId, provider.SiteId, root, (_descriptionBox.Text ?? string.Empty).Trim(), true, settings));
            SaveAndReload("Added " + provider.DisplayName + " " + root + ".");
        }

        private void RemoveSelected()
        {
            int index = _list.SelectedIndex;
            IReadOnlyList<MediaCatalogueSource> sources = _service.Sources;
            if (index >= 0 && index < sources.Count && sources[index].Origin == MediaCatalogueSourceOrigin.UserFile)
            {
                MediaCatalogueSource s = sources[index];
                // A * entry is removed as such; a machine entry by this machine's id.
                if (!_file.Remove(_machineId, s.SiteId, s.Root))
                {
                    _file.Remove(OnlineSourcesFile.AnyMachine, s.SiteId, s.Root);
                }
                SaveAndReload("Removed " + s.Provider.DisplayName + " " + s.Root + ".");
                return;
            }
            // A switched-off shipped source: removing the disabling entry switches it back on.
            OnlineSourcesFile.Entry[] mine = _file.ForMachine(_machineId);
            int at = sources.Count;
            for (int i = 0; i < mine.Length; i++)
            {
                if (!mine[i].Enabled)
                {
                    if (at == index)
                    {
                        _file.Remove(mine[i].Machine, mine[i].Site, mine[i].Root);
                        SaveAndReload("Switched " + mine[i].Site + " " + mine[i].Root + " back on.");
                        return;
                    }
                    at++;
                }
            }
        }

        private void SwitchOffSelected()
        {
            int index = _list.SelectedIndex;
            IReadOnlyList<MediaCatalogueSource> sources = _service.Sources;
            if (index < 0 || index >= sources.Count || sources[index].Origin != MediaCatalogueSourceOrigin.BuiltIn)
            {
                return;
            }
            MediaCatalogueSource s = sources[index];
            _file.Put(new OnlineSourcesFile.Entry(_machineId, s.SiteId, s.Root, s.Declaration.Description, false));
            SaveAndReload("Switched off " + s.Provider.DisplayName + " " + s.Root + " for this machine.");
        }

        private void SaveAndReload(string message)
        {
            try
            {
                _file.Save();
            }
            catch (Exception ex)
            {
                SetStatus("The sites file could not be written: " + ex.Message);
                return;
            }
            _service.ReloadSources();
            FillList();
            SetStatus(message + " Saved to " + _file.Path);
            SourcesChanged?.Invoke();
        }

        private void OpenFile()
        {
            try
            {
                if (!System.IO.File.Exists(_file.Path))
                {
                    _file.Save();
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_file.Path) { UseShellExecute = true });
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
