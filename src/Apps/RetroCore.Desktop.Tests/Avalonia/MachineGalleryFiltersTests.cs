//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Hosting.Abstractions;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The machine gallery keeps its filters (CPU, brand, search text, Favourites, Recent) while
    /// the program runs, in memory only, in a holder the main window owns (Ronny, 2026-11-18);
    /// and every item of its filter bar sits on the same line.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineGalleryFiltersTests
    {
        /// <summary>
        /// Filters set in one gallery are there again, with the same cards, when the gallery is
        /// opened again with the same holder.
        /// </summary>
        [AvaloniaTest]
        public void Reopened_ShowsTheSameFilters_AndTheSameCards()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreGalleryFiltersTest");
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);
            GalleryFilters kept = new GalleryFilters();

            MachineGalleryWindow first = new MachineGalleryWindow(new Catalogue(), config, kept);
            first.Show();
            Find<ComboBox>(first, "gallery-cpu").SelectedItem = "Z80";
            Find<ComboBox>(first, "gallery-brand").SelectedItem = "Sinclair";
            Find<TextBox>(first, "gallery-search").Text = "spec";
            // The text box reports a change through the dispatcher.
            Dispatcher.UIThread.RunJobs();
            int shown = first.ShownCount;
            first.Close();
            Assert.That(shown, Is.EqualTo(1), "only the Spectrum is a Z80 by Sinclair named spec…");

            MachineGalleryWindow again = new MachineGalleryWindow(new Catalogue(), config, kept);
            again.Show();
            try
            {
                Assert.That(Find<ComboBox>(again, "gallery-cpu").SelectedItem, Is.EqualTo("Z80"));
                Assert.That(Find<ComboBox>(again, "gallery-brand").SelectedItem, Is.EqualTo("Sinclair"));
                Assert.That(Find<TextBox>(again, "gallery-search").Text, Is.EqualTo("spec"));
                Assert.That(Find<ToggleButton>(again, "gallery-favourites").IsChecked, Is.False);
                Assert.That(again.ShownCount, Is.EqualTo(shown), "the same cards");
            }
            finally
            {
                again.Close();
            }
        }

        /// <summary>
        /// Favourites and Recent are kept too.
        /// </summary>
        [AvaloniaTest]
        public void Reopened_KeepsFavouritesAndRecent()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreGalleryFiltersTest");
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);
            GalleryFilters kept = new GalleryFilters();

            MachineGalleryWindow first = new MachineGalleryWindow(new Catalogue(), config, kept);
            first.Show();
            Find<ToggleButton>(first, "gallery-favourites").IsChecked = true;
            Find<ToggleButton>(first, "gallery-recent").IsChecked = true;
            first.Close();

            MachineGalleryWindow again = new MachineGalleryWindow(new Catalogue(), config, kept);
            again.Show();
            try
            {
                Assert.That(Find<ToggleButton>(again, "gallery-favourites").IsChecked, Is.True);
                Assert.That(Find<ToggleButton>(again, "gallery-recent").IsChecked, Is.True);
            }
            finally
            {
                again.Close();
            }
        }

        /// <summary>
        /// A new holder (a new run of the program) starts with every filter empty and every card
        /// shown, whatever an earlier gallery had set.
        /// </summary>
        [AvaloniaTest]
        public void ANewHolder_StartsWithEveryFilterEmpty()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreGalleryFiltersTest");
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            MachineGalleryWindow first = new MachineGalleryWindow(new Catalogue(), config, new GalleryFilters());
            first.Show();
            Find<ComboBox>(first, "gallery-cpu").SelectedItem = "Z80";
            Find<TextBox>(first, "gallery-search").Text = "spec";
            // The text box reports a change through the dispatcher.
            Dispatcher.UIThread.RunJobs();
            first.Close();

            MachineGalleryWindow fresh = new MachineGalleryWindow(new Catalogue(), config, new GalleryFilters());
            fresh.Show();
            try
            {
                Assert.That(Find<ComboBox>(fresh, "gallery-cpu").SelectedIndex, Is.EqualTo(0), "all");
                Assert.That(Find<ComboBox>(fresh, "gallery-brand").SelectedIndex, Is.EqualTo(0), "all");
                Assert.That(Find<TextBox>(fresh, "gallery-search").Text ?? "", Is.Empty);
                Assert.That(fresh.ShownCount, Is.EqualTo(3), "every machine");
            }
            finally
            {
                fresh.Close();
            }
        }

        /// <summary>
        /// Clear empties the kept filters too, and a kept CPU or brand that is no longer in the
        /// catalogue falls back to all.
        /// </summary>
        [AvaloniaTest]
        public void Clear_EmptiesTheKeptFilters_AndAnUnknownCpuFallsBackToAll()
        {
            GalleryFilters kept = new GalleryFilters { Cpu = "Z80", Brand = "Sinclair", Search = "spec" };
            MachineGalleryWindow gallery = new MachineGalleryWindow(new Catalogue(), null, kept);
            gallery.Show();
            try
            {
                Find<Button>(gallery, "gallery-clear").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(kept.Cpu, Is.Null);
                Assert.That(kept.Brand, Is.Null);
                Assert.That(kept.Search, Is.Empty);
            }
            finally
            {
                gallery.Close();
            }

            GalleryFilters gone = new GalleryFilters { Cpu = "6809", Brand = "Dragon Data" };
            MachineGalleryWindow other = new MachineGalleryWindow(new Catalogue(), null, gone);
            other.Show();
            try
            {
                Assert.That(Find<ComboBox>(other, "gallery-cpu").SelectedIndex, Is.EqualTo(0), "no 6809 machine: all");
                Assert.That(Find<ComboBox>(other, "gallery-brand").SelectedIndex, Is.EqualTo(0), "no such brand: all");
                Assert.That(gone.Cpu, Is.Null);
                Assert.That(other.ShownCount, Is.EqualTo(3));
            }
            finally
            {
                other.Close();
            }
        }

        /// <summary>
        /// Every item of the filter bar (captions, dropdowns, search box, toggles, Clear and the
        /// count) has the same vertical centre, within half a pixel.
        /// </summary>
        [AvaloniaTest]
        public void FilterBar_EveryItemHasTheSameVerticalCentre()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreGalleryFiltersTest");
            MachineGalleryWindow gallery = new MachineGalleryWindow(new Catalogue(), new RetroCoreConfigService(root.Path), new GalleryFilters());
            gallery.Width = 1600;
            gallery.Show();
            try
            {
                gallery.UpdateLayout();
                WrapPanel bar = Find<WrapPanel>(gallery, "gallery-filter-bar");
                Assert.That(bar.Children.Count, Is.GreaterThan(5));
                Control firstItem = bar.Children[0];
                double centre = firstItem.Bounds.Y + firstItem.Bounds.Height / 2;
                for (int i = 1; i < bar.Children.Count; i++)
                {
                    Control c = bar.Children[i];
                    double other = c.Bounds.Y + c.Bounds.Height / 2;
                    Assert.That(Math.Abs(other - centre), Is.LessThanOrEqualTo(0.5),
                        "item " + i + " (" + c.GetType().Name + " " + c.Name + ") centre " + other + " against " + centre);
                }
            }
            finally
            {
                gallery.Close();
            }
        }

        /// <summary>
        /// Three machines: two Z80s and a 6502, two brands.
        /// </summary>
        private sealed class Catalogue : IMachineCatalogue
        {
            /// <summary>The machines.</summary>
            private readonly List<MachineCatalogueEntry> _entries = new List<MachineCatalogueEntry>
            {
                new MachineCatalogueEntry { Id = "spectrum", DisplayName = "ZX Spectrum", Family = "Z80", Vendor = "Sinclair", FilesPresent = true },
                new MachineCatalogueEntry { Id = "zx81", DisplayName = "ZX81", Family = "Z80", Vendor = "Sinclair", FilesPresent = true },
                new MachineCatalogueEntry { Id = "c64", DisplayName = "Commodore 64", Family = "6502", Vendor = "Commodore", FilesPresent = true },
            };

            /// <inheritdoc/>
            public event CatalogueChanged? OnChanged
            {
                add { }
                remove { }
            }

            /// <inheritdoc/>
            public IReadOnlyList<MachineCatalogueEntry> Entries => _entries;

            /// <inheritdoc/>
            public void Rescan()
            {
            }

            /// <inheritdoc/>
            public MachineCatalogueEntry? FindById(string id)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _entries[i];
                }
                return null;
            }

            /// <inheritdoc/>
            public MachineCatalogueEntry? FindByDisplayName(string name)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].DisplayName, name, StringComparison.OrdinalIgnoreCase)) return _entries[i];
                }
                return null;
            }
        }

        /// <summary>Finds a control by name, or fails the test.</summary>
        private static T Find<T>(Window window, string name)
            where T : Control
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name + " in the window");
            return null!;
        }
    }
}
