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
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Hosting.Abstractions;
using RetroCore.Desktop.Hosting.Config;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Raised when the user picks a machine to boot from the gallery.
    /// </summary>
    /// <param name="machineId">
    /// The chosen machine's catalogue id (for example <c>appleiiplus</c> or <c>dragon32</c>).
    /// </param>
    public delegate void MachineChosenHandler(string machineId);

    /// <summary>
    /// Raised when the user stars or unstars a machine, so the shell can refresh anything that
    /// shows favourites.
    /// </summary>
    public delegate void FavouritesChangedHandler();

    /// <summary>
    /// A browsable, filterable gallery of every <c>[Machine]</c>-discovered machine.
    /// </summary>
    /// <remarks>
    /// Sourced entirely from <see cref="IMachineCatalogue.Entries"/>, so any machine the catalogue
    /// finds appears here with no per-machine UI code.
    ///
    /// <para>The catalogue outgrew a plain wall of cards: with the whole collection discovered,
    /// finding one machine meant scrolling past every other. The filter bar narrows by CPU family,
    /// by vendor, by a free-text search, and by the user's own starred and recently booted lists.
    /// Starring is persisted, so it survives a restart.</para>
    ///
    /// <para>Machines whose required files are missing are shown greyed out and cannot be booted,
    /// but they are still LISTED — knowing a machine exists and needs a ROM is more useful than
    /// having it silently absent.</para>
    /// </remarks>
    public sealed class MachineGalleryWindow : Window
    {
        /// <summary>Shown in a filter dropdown to mean "do not filter on this".</summary>
        private const string AnyValue = "(all)";

        /// <summary>Star glyph for a machine the user has marked.</summary>
        private const string StarFilled = "★";

        /// <summary>Star glyph for a machine the user has not marked.</summary>
        private const string StarHollow = "☆";

        /// <summary>Accent colour reused from the shell theme for highlights.</summary>
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;

        /// <summary>Subtle/secondary text.</summary>
        private static IBrush MutedBrush => Themes.ThemeBrushes.SecondaryText;

        /// <summary>Every discovered machine, unfiltered.</summary>
        private readonly List<MachineCatalogueEntry> _all = new List<MachineCatalogueEntry>();

        /// <summary>Where starred machines and the recent list are persisted; null when unavailable.</summary>
        private readonly RetroCoreConfigService? _config;

        /// <summary>The filters kept between openings while the program runs (in memory only).</summary>
        private readonly GalleryFilters _filters;

        /// <summary>How many machines the last rebuild showed.</summary>
        private int _shownCount;

        /// <summary>Panel holding the machine cards.</summary>
        private readonly WrapPanel _cards = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(12),
        };

        /// <summary>CPU-family filter.</summary>
        private readonly ComboBox _cpuFilter = new ComboBox { Name = "gallery-cpu", MinWidth = 130 };

        /// <summary>Vendor filter.</summary>
        private readonly ComboBox _brandFilter = new ComboBox { Name = "gallery-brand", MinWidth = 150 };

        /// <summary>Free-text name/description search.</summary>
        private readonly TextBox _search = new TextBox { Name = "gallery-search", PlaceholderText = "Search…", MinWidth = 170 };

        /// <summary>Show only starred machines.</summary>
        private readonly ToggleButton _favouritesOnly = new ToggleButton { Name = "gallery-favourites", Content = StarFilled + " Favourites" };

        /// <summary>Show only recently booted machines, most recent first.</summary>
        private readonly ToggleButton _recentOnly = new ToggleButton { Name = "gallery-recent", Content = "Recent" };

        /// <summary>Says how many machines the current filter matched.</summary>
        private readonly TextBlock _count = new TextBlock
        {
            Name = "gallery-count",
            Foreground = MutedBrush,
        };

        /// <summary>
        /// Raised when the user chooses a machine to boot.
        /// </summary>
        public event MachineChosenHandler? MachineChosen;

        /// <summary>
        /// Raised after a machine is starred or unstarred.
        /// </summary>
        /// <remarks>
        /// The Machine menu lists favourites as shortcuts at its top. Without this it would keep
        /// showing the old set until the next successful boot happened to rebuild it.
        /// </remarks>
        public event FavouritesChangedHandler? FavouritesChanged;

        /// <summary>
        /// Builds the gallery from the catalogue's discovered machines.
        /// </summary>
        /// <param name="catalogue">
        /// The machine catalogue whose entries populate the gallery.
        /// </param>
        /// <param name="config">
        /// Where starred machines and the recent list live, or <see langword="null"/> to run
        /// without them (the star and the Favourites/Recent filters are then hidden rather than
        /// shown doing nothing).
        /// </param>
        /// <param name="filters">
        /// The filters the gallery starts with and keeps up to date, owned by the main window so
        /// the next gallery opens the same way; <see langword="null"/> for a gallery of its own
        /// that starts with every filter empty.
        /// </param>
        public MachineGalleryWindow(IMachineCatalogue catalogue, RetroCoreConfigService? config = null, GalleryFilters? filters = null)
        {
            Title = "Machine Gallery";
            Width = 900;
            Height = 620;

            _config = config;
            _filters = filters ?? new GalleryFilters();

            IReadOnlyList<MachineCatalogueEntry> entries = catalogue.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                _all.Add(entries[i]);
            }

            DockPanel root = new DockPanel();
            Control bar = BuildFilterBar();
            // Fully qualified: this assembly also references the Dock docking library, whose
            // root namespace is called Dock and shadows Avalonia's enum of the same name.
            DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
            root.Children.Add(bar);

            root.Children.Add(new ScrollViewer
            {
                Content = _cards,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });

            Content = root;
            RestoreFilters();
            Rebuild();
        }

        /// <summary>
        /// Gets the filters this gallery keeps up to date.
        /// </summary>
        public GalleryFilters Filters => _filters;

        /// <summary>
        /// Gets how many machine cards are shown.
        /// </summary>
        public int ShownCount => _shownCount;

        /// <summary>
        /// Puts the kept filters into the controls. A CPU or brand that is no longer in the
        /// catalogue falls back to all.
        /// </summary>
        private void RestoreFilters()
        {
            // Read every value first: setting one control rebuilds the cards, and the rebuild
            // writes all the controls back into the holder.
            string? cpu = _filters.Cpu;
            string? brand = _filters.Brand;
            string search = _filters.Search ?? string.Empty;
            bool favourites = _filters.FavouritesOnly && _config != null;
            bool recent = _filters.RecentOnly && _config != null;

            _cpuFilter.SelectedIndex = IndexOf(_cpuFilter, cpu);
            _brandFilter.SelectedIndex = IndexOf(_brandFilter, brand);
            _search.Text = search;
            _favouritesOnly.IsChecked = favourites;
            _recentOnly.IsChecked = recent;
        }

        /// <summary>
        /// The position of a value in a filter dropdown, or 0 (all) when it is not there.
        /// </summary>
        /// <param name="box">The dropdown.</param>
        /// <param name="value">The value, or null for all.</param>
        /// <returns>The index to select.</returns>
        private static int IndexOf(ComboBox box, string? value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            for (int i = 1; i < box.Items.Count; i++)
            {
                if (string.Equals(box.Items[i] as string, value, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        /// <summary>
        /// Builds the filter bar across the top of the window.
        /// </summary>
        /// <returns>
        /// The bar control.
        /// </returns>
        private Control BuildFilterBar()
        {
            FillDropdown(_cpuFilter, CollectDistinct(true));
            FillDropdown(_brandFilter, CollectDistinct(false));

            _cpuFilter.SelectionChanged += OnFilterChanged;
            _brandFilter.SelectionChanged += OnFilterChanged;
            _search.TextChanged += OnFilterChanged;
            _favouritesOnly.IsCheckedChanged += OnFilterChanged;
            _recentOnly.IsCheckedChanged += OnFilterChanged;

            WrapPanel bar = new WrapPanel
            {
                Name = "gallery-filter-bar",
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(12, 12, 12, 0),
            };

            bar.Children.Add(Label("CPU"));
            bar.Children.Add(_cpuFilter);
            bar.Children.Add(Label("Brand"));
            bar.Children.Add(_brandFilter);
            bar.Children.Add(_search);

            // Without somewhere to persist them, a star and a Recent list would forget everything
            // the moment the window closed. Better to leave them out than to offer a control that
            // quietly does nothing.
            if (_config != null)
            {
                bar.Children.Add(_favouritesOnly);
                bar.Children.Add(_recentOnly);
            }

            Button clear = new Button { Name = "gallery-clear", Content = "Clear" };
            clear.Click += OnClearFilters;
            bar.Children.Add(clear);
            bar.Children.Add(_count);

            // One rule for every item of the bar: the same margin and centred in its row. Items
            // with margins of their own (Clear and the count with a left margin, the
            // captions) used to sit lower than the dropdowns next to them (Ronny, 2026-11-18).
            for (int i = 0; i < bar.Children.Count; i++)
            {
                Control c = bar.Children[i];
                c.Margin = new Thickness(0, 0, 6, 6);
                c.VerticalAlignment = VerticalAlignment.Center;
            }

            return bar;
        }

        /// <summary>Builds a small caption for a filter control.</summary>
        /// <param name="text">Caption text.</param>
        /// <returns>The caption block.</returns>
        private static TextBlock Label(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = MutedBrush,
            };
        }

        /// <summary>
        /// Collects the distinct CPU families or vendors present in the catalogue, sorted.
        /// </summary>
        /// <param name="cpu">
        /// <see langword="true"/> for CPU families, <see langword="false"/> for vendors.
        /// </param>
        /// <returns>
        /// The distinct values, without blanks.
        /// </returns>
        /// <remarks>
        /// Built from what is actually installed rather than a fixed list, so a newly dropped-in
        /// machine package brings its own vendor and CPU along with it.
        /// </remarks>
        private List<string> CollectDistinct(bool cpu)
        {
            List<string> values = new List<string>();
            for (int i = 0; i < _all.Count; i++)
            {
                string v = cpu ? _all[i].Family : _all[i].Vendor;
                if (string.IsNullOrWhiteSpace(v)) continue;

                bool seen = false;
                for (int k = 0; k < values.Count; k++)
                {
                    if (string.Equals(values[k], v, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                }
                if (!seen) values.Add(v);
            }

            values.Sort(delegate (string a, string b)
            {
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            return values;
        }

        /// <summary>Fills a dropdown with the "all" entry followed by the given values.</summary>
        /// <param name="box">The dropdown.</param>
        /// <param name="values">Values to offer.</param>
        private static void FillDropdown(ComboBox box, List<string> values)
        {
            box.Items.Add(AnyValue);
            for (int i = 0; i < values.Count; i++)
            {
                box.Items.Add(values[i]);
            }
            box.SelectedIndex = 0;
        }

        /// <summary>Rebuilds the card list when any filter changes.</summary>
        /// <param name="sender">The filter control.</param>
        /// <param name="e">Event data.</param>
        private void OnFilterChanged(object? sender, EventArgs e)
        {
            Rebuild();
        }

        /// <summary>Resets every filter to its default.</summary>
        /// <param name="sender">The Clear button.</param>
        /// <param name="e">Routed event data.</param>
        private void OnClearFilters(object? sender, RoutedEventArgs e)
        {
            _cpuFilter.SelectedIndex = 0;
            _brandFilter.SelectedIndex = 0;
            _search.Text = string.Empty;
            _favouritesOnly.IsChecked = false;
            _recentOnly.IsChecked = false;
            Rebuild();
        }

        /// <summary>
        /// Applies the current filters and rebuilds the cards.
        /// </summary>
        private void Rebuild()
        {
            _cards.Children.Clear();

            string cpu = _cpuFilter.SelectedItem as string ?? AnyValue;
            string brand = _brandFilter.SelectedItem as string ?? AnyValue;
            string search = (_search.Text ?? string.Empty).Trim();
            bool favesOnly = _favouritesOnly.IsChecked == true;
            bool recentOnly = _recentOnly.IsChecked == true;

            // Kept for the next time the gallery opens while the program runs.
            _filters.Cpu = cpu == AnyValue ? null : cpu;
            _filters.Brand = brand == AnyValue ? null : brand;
            _filters.Search = search;
            _filters.FavouritesOnly = favesOnly;
            _filters.RecentOnly = recentOnly;

            List<MachineCatalogueEntry> shown = new List<MachineCatalogueEntry>();

            if (recentOnly)
            {
                // Recent is an ORDER as much as a filter, so walk the history rather than the
                // catalogue: the most recently booted machine has to come first.
                string[] recent = _config != null ? _config.GetRecentMachines() : Array.Empty<string>();
                for (int i = 0; i < recent.Length; i++)
                {
                    MachineCatalogueEntry? found = FindById(recent[i]);
                    if (found != null && Matches(found, cpu, brand, search, favesOnly)) shown.Add(found);
                }
            }
            else
            {
                for (int i = 0; i < _all.Count; i++)
                {
                    if (Matches(_all[i], cpu, brand, search, favesOnly)) shown.Add(_all[i]);
                }

                shown.Sort(delegate (MachineCatalogueEntry a, MachineCatalogueEntry b)
                {
                    // Starred machines float to the top; everything else by name.
                    bool fa = IsFavourite(a.Id);
                    bool fb = IsFavourite(b.Id);
                    if (fa != fb) return fa ? -1 : 1;
                    return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                });
            }

            for (int i = 0; i < shown.Count; i++)
            {
                _cards.Children.Add(BuildCard(shown[i]));
            }

            if (shown.Count == 0)
            {
                _cards.Children.Add(new TextBlock
                {
                    Text = _all.Count == 0
                        ? "No machines discovered."
                        : "No machines match these filters.",
                    Foreground = MutedBrush,
                    Margin = new Thickness(8),
                });
            }

            _shownCount = shown.Count;
            _count.Text = shown.Count + " of " + _all.Count;
        }

        /// <summary>Finds a catalogue entry by id.</summary>
        /// <param name="id">Catalogue id.</param>
        /// <returns>The entry, or <see langword="null"/> when the machine is no longer installed.</returns>
        private MachineCatalogueEntry? FindById(string id)
        {
            for (int i = 0; i < _all.Count; i++)
            {
                if (string.Equals(_all[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _all[i];
            }
            return null;
        }

        /// <summary>
        /// Does this entry pass the current filters?
        /// </summary>
        /// <param name="entry">The entry to test.</param>
        /// <param name="cpu">Selected CPU family, or the "all" marker.</param>
        /// <param name="brand">Selected vendor, or the "all" marker.</param>
        /// <param name="search">Free-text search, possibly empty.</param>
        /// <param name="favesOnly">Whether only starred machines pass.</param>
        /// <returns><see langword="true"/> when the entry should be shown.</returns>
        private bool Matches(MachineCatalogueEntry entry, string cpu, string brand, string search, bool favesOnly)
        {
            if (cpu != AnyValue && !string.Equals(entry.Family, cpu, StringComparison.OrdinalIgnoreCase)) return false;
            if (brand != AnyValue && !string.Equals(entry.Vendor, brand, StringComparison.OrdinalIgnoreCase)) return false;
            if (favesOnly && !IsFavourite(entry.Id)) return false;

            if (search.Length > 0)
            {
                // Name, id, vendor, family and description all count: people look for "Commodore"
                // as readily as for "c64", and for "80-column" as readily as either.
                bool hit = Contains(entry.DisplayName, search)
                        || Contains(entry.Id, search)
                        || Contains(entry.Vendor, search)
                        || Contains(entry.Family, search)
                        || Contains(entry.ShortDescription, search);
                if (!hit) return false;
            }

            return true;
        }

        /// <summary>Case-insensitive substring test that tolerates nulls.</summary>
        /// <param name="haystack">Text to search.</param>
        /// <param name="needle">Text to find.</param>
        /// <returns><see langword="true"/> on a match.</returns>
        private static bool Contains(string? haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack)
                && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Is this machine starred?</summary>
        /// <param name="id">Catalogue id.</param>
        /// <returns><see langword="true"/> when starred.</returns>
        private bool IsFavourite(string id)
        {
            return _config != null && _config.IsFavouriteMachine(id);
        }

        /// <summary>
        /// Builds one machine card.
        /// </summary>
        /// <param name="entry">
        /// The catalogue entry to render.
        /// </param>
        /// <returns>
        /// A bordered card control for <paramref name="entry"/>.
        /// </returns>
        private Border BuildCard(MachineCatalogueEntry entry)
        {
            bool available = entry.FilesPresent;

            StackPanel body = new StackPanel { Spacing = 4 };

            // Title row: name on the left, star on the right.
            Grid titleRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            };

            TextBlock title = new TextBlock
            {
                Text = entry.DisplayName,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                Opacity = available ? 1.0 : 0.62,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(title, 0);
            titleRow.Children.Add(title);

            if (_config != null)
            {
                Button star = new Button
                {
                    Content = IsFavourite(entry.Id) ? StarFilled : StarHollow,
                    Tag = entry.Id,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(4, 0, 0, 0),
                    FontSize = 16,
                    Foreground = IsFavourite(entry.Id) ? AccentBrush : MutedBrush,
                    VerticalAlignment = VerticalAlignment.Top,
                };
                ToolTip.SetTip(star, IsFavourite(entry.Id) ? "Remove from favourites" : "Mark as favourite");
                star.Click += OnStarClicked;
                Grid.SetColumn(star, 1);
                titleRow.Children.Add(star);
            }

            body.Children.Add(titleRow);

            // Vendor · Family line.
            string sub = entry.Vendor;
            if (!string.IsNullOrEmpty(entry.Family))
            {
                sub = string.IsNullOrEmpty(sub) ? entry.Family : (sub + " · " + entry.Family);
            }

            if (!string.IsNullOrEmpty(sub))
            {
                body.Children.Add(new TextBlock
                {
                    Text = sub,
                    FontSize = 12,
                    Foreground = AccentBrush,
                });
            }

            if (!string.IsNullOrEmpty(entry.ShortDescription))
            {
                body.Children.Add(new TextBlock
                {
                    Text = entry.ShortDescription,
                    FontSize = 12,
                    Foreground = MutedBrush,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 200,
                });
            }

            if (entry.ScreenWidth > 0 && entry.ScreenHeight > 0)
            {
                body.Children.Add(new TextBlock
                {
                    Text = entry.ScreenWidth + " × " + entry.ScreenHeight,
                    FontSize = 11,
                    Foreground = MutedBrush,
                });
            }

            Button boot = new Button
            {
                Content = available ? "Boot" : "Files missing",
                IsEnabled = available,
                Tag = entry.Id,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            boot.Click += OnBootClicked;
            body.Children.Add(boot);

            Border card = new Border
            {
                Width = 220,
                Margin = new Thickness(6),
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(6),
                Child = body,
                // Double-click anywhere on an available card boots it too.
                Tag = available ? entry.Id : null,
            };
            // Themed card fill so each card follows the app theme variant (Dark/Light/Amber).
            card.Bind(Avalonia.Controls.Border.BackgroundProperty, card.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            card.DoubleTapped += OnCardDoubleTapped;

            return card;
        }

        /// <summary>
        /// Stars or unstars the machine whose star was clicked.
        /// </summary>
        /// <param name="sender">
        /// The star button (its <c>Tag</c> carries the machine id).
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnStarClicked(object? sender, RoutedEventArgs e)
        {
            if (_config == null || sender is not Button button || button.Tag is not string id) return;

            _config.ToggleFavouriteMachine(id);

            // Rebuild rather than repaint the one button: starring changes the ORDER (favourites
            // float to the top) and can remove the card outright when the Favourites filter is on.
            Rebuild();
            FavouritesChanged?.Invoke();
        }

        /// <summary>
        /// Boots the machine whose Boot button was clicked.
        /// </summary>
        /// <param name="sender">
        /// The Boot button (its <c>Tag</c> carries the machine id).
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnBootClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string id)
            {
                Choose(id);
            }
        }

        /// <summary>
        /// Boots the machine whose card was double-clicked.
        /// </summary>
        /// <param name="sender">
        /// The card border (its <c>Tag</c> carries the machine id, or <c>null</c> when unavailable).
        /// </param>
        /// <param name="e">
        /// Tap event data.
        /// </param>
        private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (sender is Border card && card.Tag is string id)
            {
                Choose(id);
            }
        }

        /// <summary>
        /// Raises <see cref="MachineChosen"/> and closes the gallery.
        /// </summary>
        /// <param name="machineId">
        /// The chosen machine id.
        /// </param>
        private void Choose(string machineId)
        {
            MachineChosen?.Invoke(machineId);
            Close();
        }
    }
}
