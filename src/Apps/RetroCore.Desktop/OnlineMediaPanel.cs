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
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Text;
using RetroCore.Media.Catalogue;
using RetroCore.Media.Catalogue.Ratings;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Online tab of the media picker: search the web archives the machine declares, narrow
    /// the list with filters (kind, category, publisher, decade), look at a release's picture and
    /// files, and download. It hands the chosen file back through <see cref="FileChosen"/> when the
    /// window's OK button calls <see cref="UseSelected"/>; it never mounts anything itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Layout, redone 2026-10-31 at Ronny's request ("better tabs, grids with columns, filters by
    /// tags, more space, OK and Cancel"): a toolbar (search, site, browse, check for updates,
    /// sites), then three panes side by side with splitters between them: the filter bar, the
    /// release grid (sortable columns: kind, title, year, publisher, category, site), and the
    /// details pane (picture, facts, the release's files, save and download buttons). Status and
    /// progress go to the window's footer through <see cref="StatusChanged"/> and
    /// <see cref="ProgressChanged"/>.
    /// </para>
    /// <para>
    /// Everything about sites, files and filters comes from <see cref="MediaCatalogueService"/> and
    /// <see cref="MediaReleaseFilter"/> in the shared package; this class only lays out controls and
    /// keeps the slow calls off the UI thread. Every site call runs on a worker
    /// <see cref="Thread"/> and reports back through <see cref="Dispatcher.UIThread"/>. One site
    /// call the user asked for runs at a time; a release clicked meanwhile is listed right after.
    /// </para>
    /// </remarks>
    public sealed class OnlineMediaPanel : UserControl
    {
        private const int MaxSearchResults = 500;

        private const int PublishersShown = 14;

        /// <summary>
        /// The sort box's entries, in the same order as <see cref="SortOrders"/>.
        /// </summary>
        private static readonly string[] SortNames =
        {
            "Order: as listed",
            "Order: title",
            "Order: year",
            "Order: rating, best first",
            "Order: category, then rating",
            "Order: publisher",
        };

        private static readonly MediaReleaseSort[] SortOrders =
        {
            MediaReleaseSort.AsListed,
            MediaReleaseSort.Title,
            MediaReleaseSort.Year,
            MediaReleaseSort.Rating,
            MediaReleaseSort.CategoryThenRating,
            MediaReleaseSort.Publisher,
        };

        private readonly MediaCatalogueService _service;

        private readonly MediaPickRequest _request;

        private readonly MediaReleaseFilter _filter;

        private readonly TextBox _searchBox;

        private readonly Button _searchButton;

        private readonly ComboBox _siteBox;

        private readonly ToggleButton _browseToggle;

        private readonly Button _upButton;

        private readonly DataGrid _grid;

        private readonly StackPanel _empty;

        private readonly TextBlock _summary;

        private readonly Button _clearFilters;

        private readonly StackPanel _filterPanel;

        private readonly TextBlock _sitesText;

        private readonly Image _picture;

        private readonly TextBlock _noPicture;

        private readonly TextBlock _releaseTitle;

        private readonly TextBlock _factPublisher = new TextBlock();

        private readonly TextBlock _factYear = new TextBlock();

        private readonly TextBlock _factCategory = new TextBlock();

        private readonly TextBlock _factKind = new TextBlock();

        private readonly TextBlock _factSite = new TextBlock();

        private readonly StackPanel _details;

        private readonly TextBlock _detailsEmpty;

        private readonly DataGrid _fileGrid;

        private readonly ComboBox _memberBox;

        private readonly Button _saveButton;

        private readonly Button _downloadButton;

        private readonly DispatcherTimer _facetTimer;

        /// <summary>
        /// The rows of the current list, before filtering, in the order the site gave them.
        /// </summary>
        private readonly List<OnlineReleaseRow> _allRows = new List<OnlineReleaseRow>();

        /// <summary>
        /// The same rows by site id and path, so a release typed in the background finds its row.
        /// </summary>
        private readonly Dictionary<string, OnlineReleaseRow> _rowByKey = new Dictionary<string, OnlineReleaseRow>(StringComparer.Ordinal);

        /// <summary>
        /// The rows shown after the filters.
        /// </summary>
        private List<OnlineReleaseRow> _shownRows = new List<OnlineReleaseRow>();

        /// <summary>
        /// Site id and path of every release the typer has looked at, touched only by the typer
        /// thread. The list on screen is updated by the UI thread later, so without this the typer
        /// would list the same release again while that update is still queued.
        /// </summary>
        private readonly HashSet<string> _typedKeys = new HashSet<string>(StringComparer.Ordinal);

        private MediaCatalogueItem[] _items = Array.Empty<MediaCatalogueItem>();

        private MediaCatalogueFile[] _browseFiles = Array.Empty<MediaCatalogueFile>();

        private MediaCatalogueRelease? _release;

        private string[] _members = Array.Empty<string>();

        private string _browsePath = string.Empty;

        private MediaReleaseFacets? _facets;

        private bool _facetsDirty;

        private bool _showAllPublishers;

        /// <summary>
        /// The order the sort box asks for; <see cref="MediaReleaseSort.AsListed"/> leaves the order to the column headers.
        /// </summary>
        private MediaReleaseSort _sort = MediaReleaseSort.AsListed;

        /// <summary>
        /// The columns only some sites fill; shown when a release on the list has a value for them.
        /// </summary>
        private DataGridColumn? _ratingColumn;

        private DataGridColumn? _genreColumn;

        private DataGridColumn? _cpuColumn;

        private ComboBox? _sortBox;

        /// <summary>
        /// A release the user clicked while another site call ran; it is listed when that call ends.
        /// </summary>
        private MediaCatalogueItem? _pendingResolve;

        /// <summary>
        /// The background typer: lists untyped releases one at a time and records their media
        /// types in the site index. Null until <see cref="BeginBackgroundWork"/> or a search.
        /// </summary>
        private Thread? _typer;

        /// <summary>
        /// Set when the panel leaves the tree, so the typer stops after its current request.
        /// </summary>
        private volatile bool _stopTyping;

        /// <summary>
        /// True once <see cref="BeginBackgroundWork"/> has run, so it runs once.
        /// </summary>
        private bool _backgroundStarted;

        /// <summary>
        /// True once the ratings fetch has been started, so a restart of the catalogue work does
        /// not start a second one.
        /// </summary>
        private bool _ratingsFetchStarted;

        /// <summary>
        /// True while a site call the user asked for runs; read from the typer thread too, which
        /// waits so only one request at a time goes to a volunteer-run site.
        /// </summary>
        private volatile bool _busy;

        /// <summary>
        /// A file was chosen and is on this computer, ready to use.
        /// </summary>
        /// <param name="localPath">
        /// The local file: the download, or the zip member unpacked from it.
        /// </param>
        public delegate void MediaFileChosen(string localPath);

        /// <summary>
        /// The status line changed.
        /// </summary>
        /// <param name="text">
        /// The new status words.
        /// </param>
        public delegate void PanelStatusChanged(string text);

        /// <summary>
        /// The progress of a download or index walk changed.
        /// </summary>
        /// <param name="visible">
        /// True while there is something to show.
        /// </param>
        /// <param name="fraction">
        /// How far it is, 0 to 1.
        /// </param>
        public delegate void PanelProgressChanged(bool visible, double fraction);

        /// <summary>
        /// Whether OK can use the selection changed.
        /// </summary>
        public delegate void PanelUseStateChanged();

        /// <summary>
        /// Raised on the UI thread when the file chosen by <see cref="UseSelected"/> is on disk.
        /// </summary>
        public event MediaFileChosen? FileChosen;

        /// <summary>
        /// Raised on the UI thread after a file was saved into the machine's media folder, so the
        /// This-computer list can show it.
        /// </summary>
        public event MediaFileChosen? FileSaved;

        /// <summary>
        /// Raised on the UI thread when the status words change; the window shows them in its footer.
        /// </summary>
        public event PanelStatusChanged? StatusChanged;

        /// <summary>
        /// Raised on the UI thread when progress changes; the window shows it in its footer.
        /// </summary>
        public event PanelProgressChanged? ProgressChanged;

        /// <summary>
        /// Raised on the UI thread when <see cref="CanUse"/> may have changed.
        /// </summary>
        public event PanelUseStateChanged? UseStateChanged;

        /// <summary>
        /// Creates the panel.
        /// </summary>
        /// <param name="service">
        /// The catalogue service for the running machine.
        /// </param>
        /// <param name="request">
        /// What the row being filled takes.
        /// </param>
        public OnlineMediaPanel(MediaCatalogueService service, MediaPickRequest request)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _request = request ?? throw new ArgumentNullException(nameof(request));
            _filter = new MediaReleaseFilter(_request);

            _searchBox = new TextBox
            {
                PlaceholderText = "Search titles and publishers…",
                Width = 340,
                MinHeight = 32,
                VerticalContentAlignment = VerticalAlignment.Center,
                InnerLeftContent = new TextBlock { Text = "🔍", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Themes.ThemeBrushes.SecondaryText },
            };
            _searchBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; StartSearch(); } };
            _searchButton = MediaPickerParts.ToolButton("Search", accent: true);
            _searchButton.Click += (_, _) => StartSearch();
            _siteBox = new ComboBox { MinWidth = 210, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
            _browseToggle = new ToggleButton { Content = "Browse folders", Padding = new Thickness(14, 6), MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
            _browseToggle.IsCheckedChanged += (_, _) => OnBrowseToggled();
            _sortBox = BuildSortBox();
            _upButton = MediaPickerParts.ToolButton("↑ Up");
            _upButton.IsEnabled = false;
            _upButton.Click += (_, _) => BrowseUp();

            _grid = BuildReleaseGrid();
            _empty = MediaPickerParts.EmptyMessage("🌐", "Nothing listed yet", "The catalogue is being fetched. Type words and press Enter to search now.");
            _summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Themes.ThemeBrushes.SecondaryText };
            _clearFilters = new Button { Content = "Clear filters", Padding = new Thickness(10, 3), IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right };
            _clearFilters.Click += (_, _) => ClearFilters();
            _filterPanel = new StackPanel();
            _sitesText = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap, FontSize = 11 };

            _picture = new Image { Stretch = Stretch.Uniform, IsVisible = false };
            _noPicture = new TextBlock { Text = "No picture", Foreground = Themes.ThemeBrushes.SecondaryText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _releaseTitle = new TextBlock { FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Themes.ThemeBrushes.PrimaryText, Margin = new Thickness(0, 10, 0, 4) };
            _fileGrid = BuildFileGrid();
            _memberBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
            _saveButton = MediaPickerParts.ToolButton("Save to media folder");
            _saveButton.IsEnabled = false;
            _saveButton.Click += (_, _) => StartDownload(DownloadAim.Save);
            _downloadButton = MediaPickerParts.ToolButton("Download only");
            _downloadButton.IsEnabled = false;
            _downloadButton.Click += (_, _) => StartDownload(DownloadAim.DownloadOnly);
            _details = new StackPanel { Spacing = 2, IsVisible = false };
            _detailsEmpty = new TextBlock
            {
                Text = "Pick a release in the list to see its picture and files.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                Margin = new Thickness(0, 20, 0, 0),
                TextAlignment = TextAlignment.Center,
            };

            _facetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _facetTimer.Tick += (_, _) =>
            {
                if (_facetsDirty)
                {
                    RebuildFacets();
                }
            };

            Content = BuildLayout();
            FillSites();
            AttachedToVisualTree += (_, _) => _facetTimer.Start();
            DetachedFromLogicalTree += (_, _) =>
            {
                _stopTyping = true;
                _facetTimer.Stop();
            };
            RebuildFacets();
            ShowRows();
            SetStatus(_service.Sources.Count == 0
                ? "This machine has no web archive yet. Press Sites… to add one."
                : "Type words and press Enter, or switch to Browse folders.");
        }

        /// <summary>
        /// True when OK can use the selection: a file the row takes is picked in the details pane.
        /// </summary>
        public bool CanUse
        {
            get
            {
                MediaCatalogueFile? file = SelectedFile();
                return !_busy && file != null && IsUsable(file);
            }
        }

        /// <summary>
        /// The search words; setting them does not search, <see cref="StartSearch"/> does.
        /// </summary>
        public string SearchText
        {
            get => _searchBox.Text ?? string.Empty;
            set => _searchBox.Text = value;
        }

        /// <summary>
        /// The rows on screen now, after the filters, in the grid's order before any column sort.
        /// </summary>
        public IReadOnlyList<OnlineReleaseRow> Rows => _shownRows;

        /// <summary>
        /// The filters; a test ticks values here and calls <see cref="ApplyFilters"/>.
        /// </summary>
        public MediaReleaseFilter Filter => _filter;

        /// <summary>
        /// The order of the list, as the sort box sets it; setting it moves the box.
        /// </summary>
        public MediaReleaseSort Sort
        {
            get => _sort;
            set
            {
                int at = Array.IndexOf(SortOrders, value);
                if (_sortBox != null && at >= 0)
                {
                    _sortBox.SelectedIndex = at;
                }
            }
        }

        /// <summary>
        /// The names of the columns on screen now, in order; the Rating, Genre and CPU columns
        /// appear only when a release on the list fills them.
        /// </summary>
        public string[] ShownColumns
        {
            get
            {
                List<string> names = new List<string>(_grid.Columns.Count);
                for (int i = 0; i < _grid.Columns.Count; i++)
                {
                    if (_grid.Columns[i].IsVisible)
                    {
                        names.Add(_grid.Columns[i].Header?.ToString() ?? string.Empty);
                    }
                }
                return names.ToArray();
            }
        }

        /// <summary>
        /// The counted filter values for the current list.
        /// </summary>
        public MediaReleaseFacets? Facets => _facets;

        /// <summary>
        /// The last status words.
        /// </summary>
        public string Status { get; private set; } = string.Empty;

        /// <summary>
        /// Starts the work the picker does on its own when it opens, decided 2026-10-31: build
        /// every site index that is not on disk yet, check a site for changes when its index is
        /// older than <see cref="MediaCatalogueService.IndexCheckIntervalDays"/>, then type the
        /// releases whose media kinds are not known yet, one request at a time.
        /// </summary>
        /// <remarks>
        /// Not called by the constructor, so a panel built in a test touches no network; the
        /// window built for a running machine calls it once.
        /// </remarks>
        public void BeginBackgroundWork()
        {
            if (_backgroundStarted || _service.Sources.Count == 0)
            {
                return;
            }
            _backgroundStarted = true;
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();
            RunOnWorker("Preparing the online catalogue", () =>
            {
                // Every listing the build finishes lands on screen at once; the user never waits
                // for the whole walk, and never has to type a search to see something. A site that
                // fails is skipped and named in the status; the Activity tab has the details.
                _service.BuildIndexes(ReportProgress, soFar => Dispatcher.UIThread.Post(() => ShowWhileLoading(soFar)), failures);
                return _service.IsUpdateCheckDue() ? _service.CheckForUpdates(false, ReportProgress, failures) : -1;
            }, changes =>
            {
                SetStatus((changes < 0
                    ? "Catalogue ready."
                    : "Catalogue checked against the sites: " + changes.ToString(CultureInfo.InvariantCulture) + " release(s) added, removed or changed.")
                    + FailedSites(failures));
                // Ratings come after the indexes, on a thread of their own: the 109 MB download
                // must never hold up the first list.
                StartRatingsFetch();
                // The first full listing: every site, most downloaded first on the archive, so the
                // tab is never empty while the user has typed nothing.
                if (string.IsNullOrEmpty(_searchBox.Text) && _browseToggle.IsChecked != true)
                {
                    StartSearch();
                }
                else
                {
                    StartTyping();
                }
            });
        }

        /// <summary>
        /// The short type word for a release, the same word its badge shows: "Tape", "Disk",
        /// "Cartridge", "zip" for an archive of unknown content, "other" for a kind this row does
        /// not take, "?" when nobody has looked yet.
        /// </summary>
        /// <param name="it">
        /// The release.
        /// </param>
        /// <param name="fits">
        /// True when the row the picker was opened for can take it, or might after unpacking.
        /// </param>
        /// <returns>
        /// The badge text.
        /// </returns>
        public string Badge(MediaCatalogueItem it, out bool fits)
        {
            return MediaReleaseFilter.KindOf(_request, it, out fits);
        }

        /// <summary>
        /// Searches the sites for <see cref="SearchText"/>, the same as pressing Search.
        /// </summary>
        public void StartSearch()
        {
            if (_busy || _service.Sources.Count == 0)
            {
                return;
            }
            if (_browseToggle.IsChecked == true)
            {
                _browseToggle.IsChecked = false;
            }
            string text = _searchBox.Text ?? string.Empty;
            MediaCatalogueSource? only = SelectedSource();
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();
            RunOnWorker("Searching", () => _service.Search(new MediaCatalogueQuery(text, MaxSearchResults), only, ReportProgress, failures),
                hits =>
                {
                    // The ratings may have come after the search filled its releases in; at most
                    // MaxSearchResults releases are looked up again.
                    _items = _service.Enrich(hits);
                    _browseFiles = Array.Empty<MediaCatalogueFile>();
                    ShowItems();
                    SetStatus(hits.Length.ToString("N0", CultureInfo.InvariantCulture) + " release(s) found"
                        + (hits.Length >= MaxSearchResults ? " (the first " + MaxSearchResults.ToString(CultureInfo.InvariantCulture) + "; add words to narrow)" : string.Empty) + "."
                        + FailedSites(failures));
                });
        }

        /// <summary>
        /// Shows the rows that pass the ticked filters, keeping the selected release selected.
        /// </summary>
        public void ApplyFilters()
        {
            ShowRows();
            UpdateFacetChecks();
        }

        /// <summary>
        /// Downloads the file picked in the details pane (a zip is unpacked and its matching member
        /// taken) and raises <see cref="FileChosen"/>; what the window's OK button does on this tab.
        /// </summary>
        public void UseSelected()
        {
            StartDownload(DownloadAim.Use);
        }

        // ── Layout ──────────────────────────────────────────────────────────

        private Control BuildLayout()
        {
            // Toolbar: what to search, where, and how; the site-wide actions on the right.
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            left.Children.Add(_searchBox);
            left.Children.Add(_searchButton);
            left.Children.Add(new Border { Width = 8 });
            left.Children.Add(_siteBox);
            left.Children.Add(_browseToggle);
            left.Children.Add(_upButton);
            if (_sortBox != null)
            {
                left.Children.Add(_sortBox);
            }
            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            Button checkButton = MediaPickerParts.ToolButton("Check for updates");
            checkButton.Click += (_, _) => StartCheckForUpdates();
            ToolTip.SetTip(checkButton, "List every folder of the sites again and pick up what changed.");
            right.Children.Add(checkButton);
            Button sitesButton = MediaPickerParts.ToolButton("Sites…");
            sitesButton.Click += (_, _) => OpenSites();
            ToolTip.SetTip(sitesButton, "Add, switch off or test the web archives this machine uses.");
            right.Children.Add(sitesButton);
            Button metadataButton = MediaPickerParts.ToolButton("Metadata…");
            metadataButton.Click += (_, _) => OpenMetadata();
            ToolTip.SetTip(metadataButton, "Edit the platforms, CPUs and emulator names the list is filled in from, import game ratings, and rebuild the indexes.");
            right.Children.Add(metadataButton);
            Grid toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);
            toolbar.Children.Add(left);
            toolbar.Children.Add(right);

            // Left: the filter bar.
            DockPanel filterHead = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            TextBlock filterTitle = new TextBlock { Text = "Filters", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Themes.ThemeBrushes.PrimaryText };
            filterHead.Children.Add(filterTitle);
            StackPanel filterContent = new StackPanel();
            filterContent.Children.Add(filterHead);
            filterContent.Children.Add(_filterPanel);
            filterContent.Children.Add(MediaPickerParts.GroupHeading("Sites"));
            filterContent.Children.Add(_sitesText);
            Border filterBar = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 12),
                Child = new ScrollViewer { Content = filterContent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };

            // Middle: the count line over the grid, and the grid with its empty message over it.
            Grid countLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6), MinHeight = 28 };
            Grid.SetColumn(_clearFilters, 1);
            countLine.Children.Add(_summary);
            countLine.Children.Add(_clearFilters);
            Panel gridArea = new Panel();
            gridArea.Children.Add(_grid);
            gridArea.Children.Add(_empty);
            DockPanel middle = new DockPanel();
            DockPanel.SetDock(countLine, Avalonia.Controls.Dock.Top);
            middle.Children.Add(countLine);
            middle.Children.Add(gridArea);

            // Right: the details of the selected release.
            Panel pictureFrame = new Panel { Height = 200 };
            pictureFrame.Children.Add(new Border { Background = Themes.ThemeBrushes.PanelBackground, CornerRadius = new CornerRadius(4) });
            pictureFrame.Children.Add(_noPicture);
            pictureFrame.Children.Add(_picture);
            _details.Children.Add(pictureFrame);
            _details.Children.Add(_releaseTitle);
            _details.Children.Add(MediaPickerParts.Fact("Kind", _factKind));
            _details.Children.Add(MediaPickerParts.Fact("Publisher", _factPublisher));
            _details.Children.Add(MediaPickerParts.Fact("Year", _factYear));
            _details.Children.Add(MediaPickerParts.Fact("Category", _factCategory));
            _details.Children.Add(MediaPickerParts.Fact("Site", _factSite));
            _details.Children.Add(MediaPickerParts.GroupHeading("Files"));
            _details.Children.Add(_fileGrid);
            _details.Children.Add(_memberBox);
            WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            _saveButton.Margin = new Thickness(0, 0, 8, 8);
            _downloadButton.Margin = new Thickness(0, 0, 8, 8);
            actions.Children.Add(_saveButton);
            actions.Children.Add(_downloadButton);
            Button openFolder = MediaPickerParts.ToolButton("Open downloads folder");
            openFolder.Margin = new Thickness(0, 0, 8, 8);
            openFolder.Click += (_, _) => OpenFolder(_service.DownloadsRoot);
            actions.Children.Add(openFolder);
            _details.Children.Add(actions);
            _details.Children.Add(new TextBlock
            {
                Text = "OK downloads the file and uses it. Every download stays in " + _service.DownloadsRoot
                    + " exactly as the site sent it; Save to media folder also keeps a copy in this machine's own "
                    + MediaTypeMap.Label(_request.Category).ToLowerInvariant() + " folder.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 0),
            });
            StackPanel detailsContent = new StackPanel();
            detailsContent.Children.Add(_detailsEmpty);
            detailsContent.Children.Add(_details);
            Border detailsPane = new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 12),
                Child = new ScrollViewer { Content = detailsContent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };

            Grid body = new Grid { ColumnDefinitions = new ColumnDefinitions("230,8,*,8,360") };
            body.ColumnDefinitions[0].MinWidth = 160;
            body.ColumnDefinitions[2].MinWidth = 320;
            body.ColumnDefinitions[4].MinWidth = 260;
            GridSplitter split1 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            GridSplitter split2 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(filterBar, 0);
            Grid.SetColumn(split1, 1);
            Grid.SetColumn(middle, 2);
            Grid.SetColumn(split2, 3);
            Grid.SetColumn(detailsPane, 4);
            body.Children.Add(filterBar);
            body.Children.Add(split1);
            body.Children.Add(middle);
            body.Children.Add(split2);
            body.Children.Add(detailsPane);

            DockPanel root = new DockPanel { Margin = new Thickness(16, 14, 16, 12) };
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            root.Children.Add(toolbar);
            root.Children.Add(body);
            return root;
        }

        private DataGrid BuildReleaseGrid()
        {
            DataGrid grid = MediaPickerParts.NewGrid();
            grid.Columns.Add(MediaPickerParts.BadgeColumn<OnlineReleaseRow>("Kind", 110));
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineReleaseRow>("Title", nameof(OnlineReleaseRow.Title), nameof(OnlineReleaseRow.Title), new DataGridLength(3, DataGridLengthUnitType.Star)));
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineReleaseRow>("Year", nameof(OnlineReleaseRow.YearText), nameof(OnlineReleaseRow.Year), new DataGridLength(76)));
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineReleaseRow>("Publisher", nameof(OnlineReleaseRow.Publisher), nameof(OnlineReleaseRow.Publisher), new DataGridLength(2, DataGridLengthUnitType.Star)));
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineReleaseRow>("Category", nameof(OnlineReleaseRow.Category), nameof(OnlineReleaseRow.Category), new DataGridLength(110)));
            // Filled by the ratings and the media metadata; hidden until a release on the list has a value.
            _ratingColumn = MediaPickerParts.TextColumn<OnlineReleaseRow>("Rating", nameof(OnlineReleaseRow.RatingText), nameof(OnlineReleaseRow.RatingScore), new DataGridLength(96), alignRight: true);
            _ratingColumn.IsVisible = false;
            grid.Columns.Add(_ratingColumn);
            _genreColumn = MediaPickerParts.TextColumn<OnlineReleaseRow>("Genre", nameof(OnlineReleaseRow.Genre), nameof(OnlineReleaseRow.Genre), new DataGridLength(1.4, DataGridLengthUnitType.Star));
            _genreColumn.IsVisible = false;
            grid.Columns.Add(_genreColumn);
            _cpuColumn = MediaPickerParts.TextColumn<OnlineReleaseRow>("CPU", nameof(OnlineReleaseRow.Cpu), nameof(OnlineReleaseRow.Cpu), new DataGridLength(150));
            _cpuColumn.IsVisible = false;
            grid.Columns.Add(_cpuColumn);
            if (_service.Sources.Count > 1)
            {
                grid.Columns.Add(MediaPickerParts.TextColumn<OnlineReleaseRow>("Site", nameof(OnlineReleaseRow.Site), nameof(OnlineReleaseRow.Site), new DataGridLength(130)));
            }
            grid.SelectionChanged += (_, _) => OnRowSelected();
            grid.DoubleTapped += (_, _) => OnRowActivated();
            return grid;
        }

        /// <summary>
        /// The sort box: the shared orders of <see cref="MediaReleaseOrder"/>, so "best games first"
        /// and "by category, best first in each" are one pick.
        /// </summary>
        /// <returns>
        /// The box, set to the order the sites listed the releases in.
        /// </returns>
        private ComboBox BuildSortBox()
        {
            ComboBox box = new ComboBox { MinWidth = 190, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
            box.ItemsSource = SortNames;
            box.SelectedIndex = 0;
            ToolTip.SetTip(box, "The order of the list. Clicking a column heading sorts by that column instead.");
            box.SelectionChanged += (_, _) =>
            {
                int at = box.SelectedIndex;
                _sort = at >= 0 && at < SortOrders.Length ? SortOrders[at] : MediaReleaseSort.AsListed;
                // The box's order replaces a column sort the user had clicked.
                if (_grid.ItemsSource is DataGridCollectionView view)
                {
                    view.SortDescriptions.Clear();
                }
                ShowRows();
            };
            return box;
        }

        private DataGrid BuildFileGrid()
        {
            DataGrid grid = MediaPickerParts.NewGrid();
            grid.Height = 170;
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineFileRow>("File", nameof(OnlineFileRow.Name), nameof(OnlineFileRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
            grid.Columns.Add(MediaPickerParts.TextColumn<OnlineFileRow>("Size", nameof(OnlineFileRow.Size), nameof(OnlineFileRow.SizeBytes), new DataGridLength(80), alignRight: true));
            grid.SelectionChanged += (_, _) => UpdateButtons();
            grid.DoubleTapped += (_, _) =>
            {
                if (CanUse)
                {
                    UseSelected();
                }
            };
            return grid;
        }

        private string DescribeSources()
        {
            if (_service.Sources.Count == 0)
            {
                return "No web archive yet. Press Sites… to add one."
                    + (_service.UnknownSiteIds.Count > 0 ? " The list names '" + string.Join("', '", _service.UnknownSiteIds) + "' but no provider exists for that." : string.Empty);
            }
            string s = string.Empty;
            for (int i = 0; i < _service.Sources.Count; i++)
            {
                if (i > 0)
                {
                    s += Environment.NewLine;
                }
                s += "• " + _service.Sources[i].ToDisplayString() + (_service.Sources[i].Origin == MediaCatalogueSourceOrigin.UserFile ? " (yours)" : string.Empty);
            }
            return s;
        }

        private void FillSites()
        {
            List<string> names = new List<string> { "All sites" };
            for (int i = 0; i < _service.Sources.Count; i++)
            {
                names.Add(_service.Sources[i].Provider.DisplayName);
            }
            _siteBox.ItemsSource = names;
            _siteBox.SelectedIndex = 0;
            _sitesText.Text = DescribeSources();
        }

        private MediaCatalogueSource? SelectedSource()
        {
            int index = _siteBox.SelectedIndex - 1;
            return index >= 0 && index < _service.Sources.Count ? _service.Sources[index] : null;
        }

        private MediaCatalogueSource? BrowsableSource()
        {
            MediaCatalogueSource? chosen = SelectedSource();
            if (chosen != null)
            {
                return (chosen.Provider.Capabilities & MediaCatalogueCapabilities.Browse) != 0 ? chosen : null;
            }
            for (int i = 0; i < _service.Sources.Count; i++)
            {
                if ((_service.Sources[i].Provider.Capabilities & MediaCatalogueCapabilities.Browse) != 0)
                {
                    return _service.Sources[i];
                }
            }
            return null;
        }

        private string SiteNameOf(string siteId)
        {
            for (int i = 0; i < _service.Sources.Count; i++)
            {
                if (_service.Sources[i].Provider.SiteId == siteId)
                {
                    return _service.Sources[i].Provider.DisplayName;
                }
            }
            return siteId;
        }

        // ── Filters ─────────────────────────────────────────────────────────

        /// <summary>
        /// Builds the filter bar again from the current list: one group per filter, a tick box per
        /// value with its count, the ticked state read back from <see cref="_filter"/>.
        /// </summary>
        private void RebuildFacets()
        {
            _facetsDirty = false;
            _facets = _filter.Count(_items);
            _filterPanel.Children.Clear();
            AddFacetGroup("Kind", MediaReleaseFacetGroup.Kind, _facets.Kinds, int.MaxValue);
            AddFacetGroup("Category", MediaReleaseFacetGroup.Category, _facets.Categories, int.MaxValue);
            AddFacetGroup("Publisher", MediaReleaseFacetGroup.Publisher, _facets.Publishers, _showAllPublishers ? int.MaxValue : PublishersShown);
            AddFacetGroup("Decade", MediaReleaseFacetGroup.Decade, _facets.Decades, int.MaxValue);
            AddFacetGroup("Rating", MediaReleaseFacetGroup.Rating, _facets.Ratings, int.MaxValue);
            AddFacetGroup("Genre", MediaReleaseFacetGroup.Genre, _facets.Genres, int.MaxValue);
            AddFacetGroup("CPU", MediaReleaseFacetGroup.Cpu, _facets.Cpus, int.MaxValue);
            // A column only some sites fill shows once something on the list fills it.
            if (_ratingColumn != null)
            {
                _ratingColumn.IsVisible = _facets.Ratings.Length > 0;
            }
            if (_genreColumn != null)
            {
                _genreColumn.IsVisible = _facets.Genres.Length > 0;
            }
            if (_cpuColumn != null)
            {
                _cpuColumn.IsVisible = _facets.Cpus.Length > 0;
            }
            if (_items.Length == 0)
            {
                _filterPanel.Children.Add(new TextBlock { Text = "The filters fill in as releases are listed.", Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            }
        }

        private void AddFacetGroup(string title, MediaReleaseFacetGroup group, MediaReleaseFacet[] values, int limit)
        {
            if (values.Length == 0)
            {
                return;
            }
            // A group where every release has the same value, and nothing is ticked, filters nothing.
            if (values.Length == 1 && !_filter.IsSet(group, values[0].Value))
            {
                return;
            }
            _filterPanel.Children.Add(MediaPickerParts.GroupHeading(title));
            int shown = Math.Min(limit, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                MediaReleaseFacet facet = values[i];
                bool ticked = _filter.IsSet(group, facet.Value);
                // Ticked values stay visible even beyond the limit.
                if (i >= shown && !ticked)
                {
                    continue;
                }
                CheckBox box = new CheckBox
                {
                    IsChecked = ticked,
                    Tag = group,
                    Padding = new Thickness(6, 0, 0, 0),
                    MinHeight = 26,
                    Content = FacetContent(facet),
                };
                string value = facet.Value;
                box.IsCheckedChanged += (_, _) =>
                {
                    _filter.Set(group, value, box.IsChecked == true);
                    ShowRows();
                };
                _filterPanel.Children.Add(box);
            }
            if (values.Length > shown)
            {
                Button more = new Button
                {
                    Content = _showAllPublishers ? "Show fewer" : "Show all " + values.Length.ToString(CultureInfo.InvariantCulture),
                    Padding = new Thickness(8, 2),
                    Margin = new Thickness(0, 4, 0, 0),
                    Background = Brushes.Transparent,
                    Foreground = Themes.ThemeBrushes.Accent,
                };
                more.Click += (_, _) =>
                {
                    _showAllPublishers = !_showAllPublishers;
                    RebuildFacets();
                };
                _filterPanel.Children.Add(more);
            }
            else if (_showAllPublishers && group == MediaReleaseFacetGroup.Publisher && values.Length > PublishersShown)
            {
                Button fewer = new Button { Content = "Show fewer", Padding = new Thickness(8, 2), Background = Brushes.Transparent, Foreground = Themes.ThemeBrushes.Accent };
                fewer.Click += (_, _) =>
                {
                    _showAllPublishers = false;
                    RebuildFacets();
                };
                _filterPanel.Children.Add(fewer);
            }
        }

        /// <summary>
        /// The rows in a <see cref="MediaReleaseOrder"/> order: folders and loose files first as they
        /// were, then the releases in the asked order.
        /// </summary>
        /// <param name="rows">
        /// The rows that passed the filters.
        /// </param>
        /// <param name="sort">
        /// The order.
        /// </param>
        /// <returns>
        /// A new list in that order.
        /// </returns>
        private static List<OnlineReleaseRow> SortRows(List<OnlineReleaseRow> rows, MediaReleaseSort sort)
        {
            List<OnlineReleaseRow> result = new List<OnlineReleaseRow>(rows.Count);
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>(rows.Count);
            Dictionary<MediaCatalogueItem, OnlineReleaseRow> rowOf = new Dictionary<MediaCatalogueItem, OnlineReleaseRow>(rows.Count, ReferenceEqualityComparer.Instance);
            for (int i = 0; i < rows.Count; i++)
            {
                OnlineReleaseRow row = rows[i];
                if (row.Item == null || row.IsFolder || rowOf.ContainsKey(row.Item))
                {
                    result.Add(row);
                    continue;
                }
                items.Add(row.Item);
                rowOf.Add(row.Item, row);
            }
            MediaCatalogueItem[] sorted = MediaReleaseOrder.Sort(items.ToArray(), sort);
            for (int i = 0; i < sorted.Length; i++)
            {
                result.Add(rowOf[sorted[i]]);
            }
            return result;
        }

        private static Control FacetContent(MediaReleaseFacet facet)
        {
            Grid line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 150 };
            TextBlock label = new TextBlock { Text = facet.Label, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Themes.ThemeBrushes.PrimaryText, VerticalAlignment = VerticalAlignment.Center };
            TextBlock count = new TextBlock { Text = facet.Count.ToString("N0", CultureInfo.InvariantCulture), Foreground = Themes.ThemeBrushes.SecondaryText, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 1);
            line.Children.Add(label);
            line.Children.Add(count);
            return line;
        }

        private void UpdateFacetChecks()
        {
            RebuildFacets();
        }

        private void ClearFilters()
        {
            _filter.Clear();
            RebuildFacets();
            ShowRows();
        }

        // ── The list ────────────────────────────────────────────────────────

        /// <summary>
        /// Puts the releases an index build has found so far on screen, as long as the user has
        /// not started a search or a browse of their own. Keeps the selected release selected.
        /// </summary>
        private void ShowWhileLoading(MediaCatalogueItem[] soFar)
        {
            if (!string.IsNullOrEmpty(_searchBox.Text) || _browseToggle.IsChecked == true)
            {
                return;
            }
            _items = soFar;
            _browseFiles = Array.Empty<MediaCatalogueFile>();
            ShowItems(keepRelease: true);
            SetStatus(soFar.Length.ToString("N0", CultureInfo.InvariantCulture) + " release(s) so far, still listing the site…");
        }

        /// <summary>
        /// Makes rows for the current list and shows them through the filters.
        /// </summary>
        private void ShowItems(bool keepRelease = false)
        {
            _allRows.Clear();
            _rowByKey.Clear();
            bool browsing = _browseToggle.IsChecked == true;
            for (int i = 0; i < _items.Length; i++)
            {
                MediaCatalogueItem it = _items[i];
                OnlineReleaseRow row = new OnlineReleaseRow(it, browsing && !it.IsSingleFile, SiteNameOf(it.SiteId), _service.CpuFit(it));
                row.Classify(_request);
                _allRows.Add(row);
                _rowByKey[row.Key] = row;
            }
            for (int i = 0; i < _browseFiles.Length; i++)
            {
                OnlineReleaseRow row = new OnlineReleaseRow(_browseFiles[i], SiteNameOf(_browseFiles[i].SiteId));
                row.Classify(_request);
                _allRows.Add(row);
            }
            RebuildFacets();
            ShowRows();
            if (!keepRelease)
            {
                ClearRelease();
            }
            StartTyping();
        }

        /// <summary>
        /// Shows the rows that pass the filters; folders and loose files in browse mode always pass.
        /// Keeps the column sort the user chose and the selected row.
        /// </summary>
        private void ShowRows()
        {
            string? selectedKey = (_grid.SelectedItem as OnlineReleaseRow)?.Key;
            List<OnlineReleaseRow> shown = new List<OnlineReleaseRow>(_allRows.Count);
            for (int i = 0; i < _allRows.Count; i++)
            {
                OnlineReleaseRow row = _allRows[i];
                if (row.Item == null || row.IsFolder || _filter.Matches(row.Item))
                {
                    shown.Add(row);
                }
            }
            if (_sort != MediaReleaseSort.AsListed)
            {
                shown = SortRows(shown, _sort);
            }
            _shownRows = shown;

            DataGridCollectionView view = MediaPickerParts.NewView(shown);
            if (_grid.ItemsSource is DataGridCollectionView old)
            {
                for (int i = 0; i < old.SortDescriptions.Count; i++)
                {
                    view.SortDescriptions.Add(old.SortDescriptions[i]);
                }
            }
            _grid.ItemsSource = view;
            if (selectedKey != null)
            {
                for (int i = 0; i < shown.Count; i++)
                {
                    if (shown[i].Key == selectedKey)
                    {
                        _grid.SelectedItem = shown[i];
                        break;
                    }
                }
            }

            int total = _allRows.Count;
            _summary.Text = total == 0
                ? string.Empty
                : (shown.Count == total
                    ? total.ToString("N0", CultureInfo.InvariantCulture) + " release(s)"
                    : shown.Count.ToString("N0", CultureInfo.InvariantCulture) + " of " + total.ToString("N0", CultureInfo.InvariantCulture) + " release(s) shown")
                  + "  ·  full colour = takes " + MediaTypeMap.Label(_request.Category).ToLowerInvariant() + " images";
            _clearFilters.IsVisible = !_filter.IsEmpty;
            _empty.IsVisible = shown.Count == 0;
            if (shown.Count == 0 && _empty.Children.Count >= 3 && _empty.Children[1] is TextBlock head && _empty.Children[2] is TextBlock hint)
            {
                if (total > 0)
                {
                    head.Text = "No release passes the filters";
                    hint.Text = "Untick a filter on the left, or press Clear filters.";
                }
                else if (_service.Sources.Count == 0)
                {
                    head.Text = "This machine has no web archive";
                    hint.Text = "Press Sites… to add one.";
                }
                else
                {
                    head.Text = _busy ? "Fetching the catalogue…" : "Nothing listed";
                    hint.Text = "Type words and press Enter to search, or Browse folders.";
                }
            }
        }

        /// <summary>
        /// Puts a release typed elsewhere (by a click or by the background typer) back into the
        /// list and redraws its row.
        /// </summary>
        private void ApplyTyped(MediaCatalogueItem typed)
        {
            // The typer took the release from the list before it asked the site. Ratings that came
            // while the site answered are not in it, and it is about to replace the rated one.
            typed = _service.Enrich(new[] { typed })[0];
            for (int i = 0; i < _items.Length; i++)
            {
                if (_items[i].SiteId == typed.SiteId && _items[i].Path == typed.Path)
                {
                    _items[i] = typed;
                    break;
                }
            }
            if (_rowByKey.TryGetValue(typed.SiteId + "|" + typed.Path, out OnlineReleaseRow? row))
            {
                row.Replace(typed, _request);
            }
            // The kind counts changed; the bar is redrawn on the next timer tick, not per release.
            _facetsDirty = true;
        }

        // ── Search and browse ───────────────────────────────────────────────

        private void OnBrowseToggled()
        {
            if (_browseToggle.IsChecked == true)
            {
                MediaCatalogueSource? source = BrowsableSource();
                if (source == null)
                {
                    SetStatus("The chosen site cannot be browsed as folders.");
                    _browseToggle.IsChecked = false;
                    return;
                }
                _browsePath = source.Root;
                StartBrowse(source, _browsePath);
            }
            else
            {
                _upButton.IsEnabled = false;
                _items = Array.Empty<MediaCatalogueItem>();
                _browseFiles = Array.Empty<MediaCatalogueFile>();
                ShowItems();
            }
        }

        private void StartBrowse(MediaCatalogueSource source, string path)
        {
            if (_busy)
            {
                return;
            }
            RunOnWorker("Listing " + path, () => _service.Browse(source, path),
                folder =>
                {
                    _browsePath = folder.Path;
                    _items = folder.Folders;
                    _browseFiles = folder.Files;
                    _upButton.IsEnabled = !string.Equals(folder.Path, source.Root, StringComparison.Ordinal);
                    ShowItems();
                    SetStatus(folder.Path + ": " + folder.Folders.Length.ToString(CultureInfo.InvariantCulture) + " folder(s), " + folder.Files.Length.ToString(CultureInfo.InvariantCulture) + " file(s). Double-click a folder to open it.");
                });
        }

        private void BrowseUp()
        {
            MediaCatalogueSource? source = BrowsableSource();
            if (source == null)
            {
                return;
            }
            int slash = _browsePath.LastIndexOf('/');
            string parent = slash > 0 ? _browsePath.Substring(0, slash) : source.Root;
            if (parent.Length < source.Root.Length)
            {
                parent = source.Root;
            }
            StartBrowse(source, parent);
        }

        /// <summary>
        /// Opens the Sites window; when the user saves there, the sites line and the site box are
        /// redrawn and the catalogue work starts again for the new set.
        /// </summary>
        private void OpenSites()
        {
            MediaSourcesWindow window = new MediaSourcesWindow(_service, string.Empty);
            window.SourcesChanged += () =>
            {
                FillSites();
                RestartCatalogueWork();
            };
            ShowOwned(window);
        }

        /// <summary>
        /// Opens the Metadata window; when the user saves there, imports ratings or rebuilds, the
        /// catalogue work starts again, so every release is filled in from the files as they are now.
        /// </summary>
        private void OpenMetadata()
        {
            MediaMetadataWindow window = new MediaMetadataWindow(_service, string.Empty);
            window.MetadataChanged += RestartCatalogueWork;
            ShowOwned(window);
        }

        /// <summary>
        /// Builds the lists again from the sites: the indexes come back raw from each site and are
        /// filled in fresh, which a release already on screen would not be.
        /// </summary>
        private void RestartCatalogueWork()
        {
            _backgroundStarted = false;
            BeginBackgroundWork();
            if (_service.Sources.Count == 0)
            {
                _items = Array.Empty<MediaCatalogueItem>();
                _browseFiles = Array.Empty<MediaCatalogueFile>();
                ShowItems();
            }
        }

        /// <summary>
        /// Fetches the ratings database when it is due (Ronny, 2026-10-31: "either autodownload or
        /// skip"), on a thread of its own, once per panel and never after the panel has closed.
        /// </summary>
        private void StartRatingsFetch()
        {
            if (_ratingsFetchStarted || _stopTyping)
            {
                return;
            }
            _ratingsFetchStarted = true;
            Thread fetcher = new Thread(FetchRatingsInBackground) { IsBackground = true, Name = "OnlineMedia ratings" };
            fetcher.Start();
        }

        private void FetchRatingsInBackground()
        {
            MediaRatingsFetchResult result;
            try
            {
                result = _service.EnsureRatings(false, null);
            }
            catch (Exception ex)
            {
                // The service logs the failures it knows; anything else is logged here, so the
                // Activity tab says why the ratings did not come.
                _service.Activity.AddError(LaunchBoxRatingsImporter.DatabaseId, string.Empty, "The ratings download stopped", ex);
                Dispatcher.UIThread.Post(() => { if (!_busy) SetStatus("Ratings download failed: " + ex.Message); });
                return;
            }
            if (result != MediaRatingsFetchResult.Imported || _stopTyping)
            {
                return;
            }
            Dispatcher.UIThread.Post(() =>
            {
                // The rows on screen were filled in before the ratings existed; filling them in
                // again adds the ratings and genres, and only those, since enrich adds what is missing.
                _items = _service.Enrich(_items);
                ShowItems();
                if (!_busy)
                {
                    SetStatus("Ratings downloaded.");
                }
            });
        }

        private void ShowOwned(Window window)
        {
            Window? owner = TopLevel.GetTopLevel(this) as Window;
            if (owner != null)
            {
                window.Show(owner);
            }
            else
            {
                window.Show();
            }
        }

        private void StartCheckForUpdates()
        {
            if (_busy || _service.Sources.Count == 0)
            {
                return;
            }
            // Deep: every folder under each root is listed again, so a file replaced inside a
            // release is seen too. Types already recorded for unchanged releases are kept.
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();
            RunOnWorker("Checking the sites for changes", () => _service.CheckForUpdates(true, ReportProgress, failures), changes =>
            {
                SetStatus(changes.ToString(CultureInfo.InvariantCulture) + " release(s) added, removed or changed." + FailedSites(failures));
                if (_items.Length > 0 && _browseToggle.IsChecked != true)
                {
                    StartSearch();
                }
                StartTyping();
            });
        }

        // ── Background typing ───────────────────────────────────────────────

        /// <summary>
        /// Starts the typer unless it is already running: first the releases on screen, then the
        /// rest of every site index, one request at a time, waiting while a user request runs.
        /// </summary>
        private void StartTyping()
        {
            if (_service.Sources.Count == 0 || _stopTyping || (_typer != null && _typer.IsAlive))
            {
                return;
            }
            Thread typer = new Thread(TypeInBackground) { IsBackground = true, Name = "OnlineMedia typer" };
            _typer = typer;
            typer.Start();
        }

        private void TypeInBackground()
        {
            MediaCatalogueItem[] backlog = Array.Empty<MediaCatalogueItem>();
            bool backlogFetched = false;
            int backlogAt = 0;
            int done = 0;
            while (!_stopTyping)
            {
                // What is on screen first, so the user sees badges where they are looking.
                MediaCatalogueItem? next = FirstUntypedOnScreen();
                if (next == null)
                {
                    if (!backlogFetched)
                    {
                        backlog = _service.UntypedBacklog();
                        backlogFetched = true;
                    }
                    while (backlogAt < backlog.Length && (backlog[backlogAt].HasKnownExtensions || _typedKeys.Contains(KeyOf(backlog[backlogAt]))))
                    {
                        backlogAt++;
                    }
                    if (backlogAt >= backlog.Length)
                    {
                        break;
                    }
                    next = backlog[backlogAt++];
                }

                // One request at a time to the site: let the user's own request finish first.
                while (_busy && !_stopTyping)
                {
                    Thread.Sleep(50);
                }
                if (_stopTyping)
                {
                    break;
                }

                MediaCatalogueItem typed;
                _typedKeys.Add(KeyOf(next));
                try
                {
                    typed = _service.TypeRelease(next);
                }
                catch (Exception ex)
                {
                    string message = ex.Message;
                    Dispatcher.UIThread.Post(() => { if (!_busy) SetStatus("Background typing stopped: " + message); });
                    return;
                }
                done++;
                int shown = done;
                int left = backlogFetched ? backlog.Length - backlogAt : 0;
                Dispatcher.UIThread.Post(() =>
                {
                    ApplyTyped(typed);
                    if (!_busy)
                    {
                        SetStatus("Finding out what each release is, in the background: " + shown.ToString(CultureInfo.InvariantCulture) + " done"
                            + (left > 0 ? ", " + left.ToString(CultureInfo.InvariantCulture) + " to go." : "."));
                    }
                });
            }
            int total = done;
            Dispatcher.UIThread.Post(() => { if (!_busy && total > 0) SetStatus("Every release is typed (" + total.ToString(CultureInfo.InvariantCulture) + " looked at)."); });
        }

        /// <summary>
        /// The first release in the current list whose media kinds are not known. Read from the
        /// typer thread; the list is replaced as a whole, never edited in place by another thread.
        /// </summary>
        private MediaCatalogueItem? FirstUntypedOnScreen()
        {
            MediaCatalogueItem[] items = _items;
            for (int i = 0; i < items.Length; i++)
            {
                if (!items[i].HasKnownExtensions && !items[i].IsSingleFile && !_typedKeys.Contains(KeyOf(items[i])))
                {
                    return items[i];
                }
            }
            return null;
        }

        private static string KeyOf(MediaCatalogueItem item)
        {
            return item.SiteId + "|" + item.Path;
        }

        // ── Selection ───────────────────────────────────────────────────────

        private void OnRowSelected()
        {
            if (_grid.SelectedItem is not OnlineReleaseRow row)
            {
                return;
            }
            if (row.File != null)
            {
                // A loose file in a browsed folder: a release of one file.
                MediaCatalogueFile file = row.File;
                MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(file.FileName, stripExtension: true);
                MediaCatalogueItem single = new MediaCatalogueItem(file.SiteId, BrowsableSource()?.Root ?? string.Empty, file.Path, parsed.Title, parsed.Publisher, parsed.Year, parsed.Flags, file);
                ShowRelease(new MediaCatalogueRelease(single, new[] { file }, Array.Empty<MediaCatalogueFile>()));
                return;
            }
            MediaCatalogueItem item = row.Item!;
            if (row.IsFolder)
            {
                // A folder is opened on double-click, not listed on a click.
                ClearRelease();
                return;
            }
            if (_release != null && _release.Item.SiteId == item.SiteId && _release.Item.Path == item.Path)
            {
                return;
            }
            StartResolve(item);
        }

        private void OnRowActivated()
        {
            if (_grid.SelectedItem is not OnlineReleaseRow row)
            {
                return;
            }
            if (row.IsFolder && row.Item != null)
            {
                MediaCatalogueSource? source = BrowsableSource();
                if (source != null)
                {
                    StartBrowse(source, row.Item.Path);
                }
                return;
            }
            if (CanUse)
            {
                UseSelected();
            }
        }

        private void StartResolve(MediaCatalogueItem item)
        {
            if (_busy)
            {
                _pendingResolve = item;
                return;
            }
            ShowReleaseHeader(item);
            RunOnWorker("Listing the files of " + item.Title, () => _service.ResolveFilesAndRecordTypes(item), release =>
            {
                ApplyTyped(release.Item);
                ShowRelease(release);
            });
        }

        // ── Details pane ────────────────────────────────────────────────────

        private void ClearRelease()
        {
            _release = null;
            _details.IsVisible = false;
            _detailsEmpty.IsVisible = true;
            _picture.IsVisible = false;
            _picture.Source = null;
            _fileGrid.ItemsSource = null;
            ClearMembers();
            UpdateButtons();
        }

        private void ClearMembers()
        {
            _members = Array.Empty<string>();
            _memberBox.ItemsSource = null;
            _memberBox.IsVisible = false;
        }

        /// <summary>
        /// Fills the facts at once from the list, while the files are still being fetched.
        /// </summary>
        private void ShowReleaseHeader(MediaCatalogueItem item)
        {
            _detailsEmpty.IsVisible = false;
            _details.IsVisible = true;
            _releaseTitle.Text = item.Title + (item.Flags.Length > 0 ? "  " + item.Flags : string.Empty);
            string kind = Badge(item, out bool fits);
            _factKind.Text = MediaReleaseFilter.KindLabel(kind) + (fits ? string.Empty : "  (not for " + _request.Description + ")");
            _factPublisher.Text = item.Publisher.Length > 0 ? item.Publisher : "Not stated";
            _factYear.Text = item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : "Not stated";
            _factCategory.Text = item.Category.Length > 0 ? item.Category : "Not stated";
            _factSite.Text = SiteNameOf(item.SiteId);
            _picture.IsVisible = false;
            _picture.Source = null;
            _noPicture.Text = "Looking for a picture…";
            _fileGrid.ItemsSource = null;
            ClearMembers();
            UpdateButtons();
        }

        private void ShowRelease(MediaCatalogueRelease release)
        {
            _release = release;
            ShowReleaseHeader(release.Item);

            List<OnlineFileRow> rows = new List<OnlineFileRow>(release.Files.Length);
            int firstUsable = -1;
            for (int i = 0; i < release.Files.Length; i++)
            {
                MediaCatalogueFile f = release.Files[i];
                bool usable = IsUsable(f);
                rows.Add(new OnlineFileRow(f, usable, f.IsZip ? "zip, opened on download" : (!usable ? "not for " + _request.Description : f.Extension == MediaArchiveExtractor.GzipExtension ? "gzip, unpacked on download" : string.Empty)));
                if (usable && firstUsable < 0)
                {
                    firstUsable = i;
                }
            }
            _fileGrid.ItemsSource = rows;
            // Pre-select the first file the row can take, so OK does the common case at once.
            if (firstUsable >= 0)
            {
                _fileGrid.SelectedItem = rows[firstUsable];
            }
            UpdateButtons();
            SetStatus(release.Files.Length.ToString(CultureInfo.InvariantCulture) + " file(s), " + release.Pictures.Length.ToString(CultureInfo.InvariantCulture) + " picture(s)."
                + (firstUsable >= 0 ? " Press OK to use " + release.Files[firstUsable].FileName + "." : string.Empty));

            if (release.Pictures.Length == 0)
            {
                _noPicture.Text = "No picture";
                return;
            }
            MediaCatalogueFile first = PickCover(release.Pictures);
            RunOnWorker("Fetching the picture", () => _service.Download(first, null), path =>
            {
                if (!ReferenceEquals(_release, release))
                {
                    return;
                }
                try
                {
                    _picture.Source = new Bitmap(path);
                    _picture.IsVisible = true;
                }
                catch (Exception ex)
                {
                    _noPicture.Text = "No picture";
                    SetStatus("The picture could not be shown: " + ex.Message);
                }
            }, quiet: true);
        }

        private bool IsUsable(MediaCatalogueFile file)
        {
            // A zip's members are known only after the download; it is offered and checked then.
            // A gzip is offered when the file inside it fits (MediaPickRequest.AcceptsDownload).
            return _request.AcceptsDownload(file);
        }

        private static MediaCatalogueFile PickCover(MediaCatalogueFile[] pictures)
        {
            // World of Dragon names the cover scan folder.jpg, the Internet Archive
            // 00_coverscreenshot.jpg; otherwise the first picture.
            for (int i = 0; i < pictures.Length; i++)
            {
                string name = pictures[i].FileName;
                if (string.Equals(name, "folder.jpg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "00_coverscreenshot.jpg", StringComparison.OrdinalIgnoreCase))
                {
                    return pictures[i];
                }
            }
            return pictures[0];
        }

        private MediaCatalogueFile? SelectedFile()
        {
            return _release != null && _fileGrid.SelectedItem is OnlineFileRow row ? row.File : null;
        }

        private void UpdateButtons()
        {
            MediaCatalogueFile? file = SelectedFile();
            bool usable = !_busy && file != null && IsUsable(file);
            _saveButton.IsEnabled = usable;
            _downloadButton.IsEnabled = !_busy && file != null;
            if (file == null || !file.IsZip)
            {
                ClearMembers();
            }
            UseStateChanged?.Invoke();
        }

        // ── Download, use and save ──────────────────────────────────────────

        private void StartDownload(DownloadAim aim)
        {
            MediaCatalogueFile? file = SelectedFile();
            if (file == null || _busy)
            {
                return;
            }
            // A zip downloaded earlier whose members are listed: the chosen member is used directly.
            if (file.IsZip && _members.Length > 1 && _memberBox.SelectedIndex >= 0 && aim != DownloadAim.DownloadOnly)
            {
                Finish(aim, _members[_memberBox.SelectedIndex]);
                return;
            }
            RunOnWorker("Downloading " + file.FileName, () =>
            {
                string local = _service.Download(file, ReportProgress);
                string[] members = _service.MountableCandidates(local, _request);
                return new DownloadResult(local, members);
            },
            result =>
            {
                if (aim == DownloadAim.DownloadOnly)
                {
                    SetStatus("Downloaded to " + result.LocalPath + (result.Usable.Length == 0 ? " (nothing in it is for " + _request.Description + ")." : "."));
                    return;
                }
                if (result.Usable.Length == 0)
                {
                    SetStatus("Downloaded, but nothing in it is for " + _request.Description + ": " + result.LocalPath);
                    return;
                }
                if (result.Usable.Length > 1)
                {
                    // Several members fit: the user picks one, then presses the same button again.
                    _members = result.Usable;
                    List<string> names = new List<string>(result.Usable.Length);
                    for (int i = 0; i < result.Usable.Length; i++)
                    {
                        names.Add(Path.GetFileName(result.Usable[i]));
                    }
                    _memberBox.ItemsSource = names;
                    _memberBox.SelectedIndex = 0;
                    _memberBox.IsVisible = true;
                    SetStatus("The zip holds " + result.Usable.Length.ToString(CultureInfo.InvariantCulture) + " files for " + _request.Description + ". Pick one under Files and press " + (aim == DownloadAim.Use ? "OK" : "Save to media folder") + " again.");
                    return;
                }
                Finish(aim, result.Usable[0]);
            });
        }

        private void Finish(DownloadAim aim, string localPath)
        {
            if (aim == DownloadAim.Use)
            {
                FileChosen?.Invoke(localPath);
                return;
            }
            try
            {
                string saved = _service.SaveToMediaFolder(localPath, _request.Category);
                SetStatus("Saved to " + saved + ".");
                FileSaved?.Invoke(saved);
            }
            catch (Exception ex)
            {
                SetStatus("Could not save: " + ex.Message);
            }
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
                SetStatus("Could not open the folder: " + ex.Message);
            }
        }

        // ── Worker thread plumbing ──────────────────────────────────────────

        /// <summary>
        /// Runs a blocking catalogue call on a worker thread and hands its result back on the UI
        /// thread. One call at a time; the window footer shows the stage meanwhile.
        /// </summary>
        private void RunOnWorker<T>(string stage, Func<T> work, Action<T> done, bool quiet = false)
        {
            if (!quiet)
            {
                _busy = true;
                SetBusyUi(true);
                SetStatus(stage + "…");
            }
            Thread worker = new Thread(() =>
            {
                T result;
                try
                {
                    result = work();
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!quiet)
                        {
                            _busy = false;
                            SetBusyUi(false);
                        }
                        SetStatus(stage + " failed: " + ex.Message);
                        ResolvePending();
                    });
                    return;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    if (!quiet)
                    {
                        _busy = false;
                        SetBusyUi(false);
                    }
                    done(result);
                    ResolvePending();
                });
            });
            worker.IsBackground = true;
            worker.Name = "OnlineMedia " + stage;
            worker.Start();
        }

        /// <summary>
        /// Lists the release the user clicked while another call ran, unless something else has
        /// started meanwhile.
        /// </summary>
        private void ResolvePending()
        {
            if (_busy || _pendingResolve == null)
            {
                return;
            }
            MediaCatalogueItem next = _pendingResolve;
            _pendingResolve = null;
            if (_grid.SelectedItem is OnlineReleaseRow row && row.Item != null && row.Item.SiteId == next.SiteId && row.Item.Path == next.Path)
            {
                StartResolve(next);
            }
        }

        private void ReportProgress(string stage, long done, long total)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressChanged?.Invoke(total > 0, total > 0 ? Math.Min(1.0, (double)done / total) : 0.0);
                SetStatus(total > 0
                    ? stage + "  " + ByteSizeFormatter.Format(done) + " of " + ByteSizeFormatter.Format(total)
                    : stage);
            });
        }

        private void SetBusyUi(bool busy)
        {
            _searchBox.IsEnabled = !busy;
            _searchButton.IsEnabled = !busy;
            _siteBox.IsEnabled = !busy;
            _browseToggle.IsEnabled = !busy;
            UpdateButtons();
            if (!busy)
            {
                ProgressChanged?.Invoke(false, 0.0);
            }
        }

        /// <summary>
        /// The words added to a status line when sites failed: which ones, and where to read why.
        /// </summary>
        /// <param name="failures">
        /// The error lines the call collected.
        /// </param>
        /// <returns>
        /// Empty when nothing failed.
        /// </returns>
        private static string FailedSites(List<MediaCatalogueActivity> failures)
        {
            if (failures.Count == 0)
            {
                return string.Empty;
            }
            List<string> names = new List<string>(failures.Count);
            for (int i = 0; i < failures.Count; i++)
            {
                if (!names.Contains(failures[i].SiteId))
                {
                    names.Add(failures[i].SiteId);
                }
            }
            return "  " + failures.Count.ToString(CultureInfo.InvariantCulture) + " site(s) failed (" + string.Join(", ", names) + "); the Activity tab says why.";
        }

        private void SetStatus(string text)
        {
            Status = text;
            StatusChanged?.Invoke(text);
        }

        private readonly struct DownloadResult
        {
            public DownloadResult(string localPath, string[] usable)
            {
                LocalPath = localPath;
                Usable = usable;
            }

            public string LocalPath { get; }

            public string[] Usable { get; }
        }

        // What the user pressed: OK (use), Save to media folder, or Download only.
        private enum DownloadAim
        {
            Use,
            Save,
            DownloadOnly,
        }
    }
}
