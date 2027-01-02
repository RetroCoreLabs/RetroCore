//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The bar under the machine's screen while a required ROM is missing: a button that fetches the
    /// free ROM, where one is known, and one that opens the ROM window to choose a file.
    /// </summary>
    public sealed class MissingRomBar : Border
    {
        /// <summary>
        /// Called when the user wants to choose a file.
        /// </summary>
        public delegate void ChooseHandler();

        private readonly FreeRomDownloader _downloader;

        private MachineBase? _machine;

        /// <summary>
        /// Creates the bar, hidden.
        /// </summary>
        /// <param name="downloader">
        /// What fetches free ROMs.
        /// </param>
        public MissingRomBar(FreeRomDownloader downloader)
        {
            _downloader = downloader;
            Padding = new Thickness(12, 8);
            IsVisible = false;
            Bind(BackgroundProperty, this.GetResourceObservable("PanelBackgroundBrush"));
        }

        /// <summary>
        /// Gets or sets what opens the ROM window.
        /// </summary>
        public ChooseHandler? Choose { get; set; }

        /// <summary>
        /// Gets or sets what starts the machine again once its ROMs are there.
        /// </summary>
        public FreeRomOffer.FetchedHandler? Fetched { get; set; }

        /// <summary>
        /// Shows the bar for a machine that misses a required ROM, and hides it for any other.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or null.
        /// </param>
        public void Follow(MachineBase? machine)
        {
            bool missing = machine != null && machine.HasMissingRequiredRoms;
            // Asked again for the same machine: a download may be running in the bar.
            if (ReferenceEquals(machine, _machine) && IsVisible == missing) return;

            _machine = machine;
            Child = null;
            IsVisible = missing;
            if (!IsVisible) return;

            StackPanel content = new StackPanel { Spacing = 8 };
            IReadOnlyList<MachineFreeRomAttribute> free = FreeRoms.ForMissing(machine!.GetType(), machine.RomReport);
            if (free.Count > 0)
            {
                content.Children.Add(new FreeRomOffer(machine.GetType(), free, _downloader, OnFetched));
            }

            Button choose = new Button { Name = "ChooseRomFile", Content = "Choose a file…" };
            choose.Click += OnChooseClicked;
            content.Children.Add(choose);
            Child = content;
        }

        private void OnFetched()
        {
            Fetched?.Invoke();
        }

        private void OnChooseClicked(object? sender, RoutedEventArgs e)
        {
            Choose?.Invoke();
        }
    }
}
