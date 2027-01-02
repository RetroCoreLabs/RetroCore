//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Text;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// A button that fetches free ROM files, with a link to the project that made them and a line that says
    /// how it goes.
    /// </summary>
    /// <remarks>
    /// Used under the "Required ROM missing" text on the machine's screen and beside a slot in the
    /// ROM window. It is only made where a free file is known
    /// (<see cref="MachineFreeRomAttribute"/>). The name and the licence are on the button, so the
    /// user sees them before the download.
    /// </remarks>
    public sealed class FreeRomOffer : StackPanel
    {
        /// <summary>
        /// Called on the UI thread when the files are in place.
        /// </summary>
        public delegate void FetchedHandler();

        private readonly Type _machineType;

        private readonly IReadOnlyList<MachineFreeRomAttribute> _files;

        private readonly FreeRomDownloader _downloader;

        private readonly FetchedHandler _fetched;

        private readonly Button _download;

        private readonly TextBlock _status;

        /// <summary>
        /// Creates the offer.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="files">
        /// The files to fetch; at least one.
        /// </param>
        /// <param name="downloader">
        /// What fetches them.
        /// </param>
        /// <param name="fetched">
        /// Called when they are in place.
        /// </param>
        public FreeRomOffer(Type machineType, IReadOnlyList<MachineFreeRomAttribute> files, FreeRomDownloader downloader, FetchedHandler fetched)
        {
            _machineType = machineType;
            _files = files;
            _downloader = downloader;
            _fetched = fetched;
            Spacing = 4;

            _download = new Button
            {
                Name = "DownloadFreeRom",
                Content = "Download " + FreeRoms.Describe(files),
            };
            _download.Click += OnDownloadClicked;

            Button project = new Button { Name = "FreeRomProject", Content = "About this free ROM" };
            ToolTip.SetTip(project, "Opens the project's page: " + files[0].ProjectUrl);
            project.Click += OnProjectClicked;

            WrapPanel row = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 };
            row.Children.Add(_download);
            row.Children.Add(project);
            Children.Add(row);

            _status = new TextBlock { Name = "FreeRomStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false };
            Children.Add(_status);
        }

        /// <summary>
        /// Gets the line under the button; empty before the first click.
        /// </summary>
        public string StatusText
        {
            get { return _status.Text ?? string.Empty; }
        }

        private async void OnDownloadClicked(object? sender, RoutedEventArgs e)
        {
            _download.IsEnabled = false;
            Show("Downloading…", Themes.ThemeBrushes.SecondaryText);
            try
            {
                await Task.Run(Fetch);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException
                or InvalidOperationException or UnauthorizedAccessException or InvalidDataException)
            {
                Show("Not downloaded: " + ex.Message, Themes.ThemeBrushes.Error);
                _download.IsEnabled = true;
                return;
            }
            Show("Downloaded. Starting the machine…", Themes.ThemeBrushes.Success);
            _fetched();
        }

        // On a worker thread: the transport waits for its answers.
        private void Fetch()
        {
            _downloader.Download(_machineType, _files, OnProgress);
        }

        private void OnProgress(string stage, long done, long total)
        {
            string text = "Downloading… " + ByteSizeFormatter.Format(done) + (total > 0 ? " of " + ByteSizeFormatter.Format(total) : string.Empty);
            Dispatcher.UIThread.Post(() =>
            {
                // A report that arrives after the end must not write over the result.
                if (_status.Text != null && _status.Text.StartsWith("Downloading", StringComparison.Ordinal)) _status.Text = text;
            });
        }

        private async void OnProjectClicked(object? sender, RoutedEventArgs e)
        {
            TopLevel? top = TopLevel.GetTopLevel(this);
            if (top == null || !await top.Launcher.LaunchUriAsync(new Uri(_files[0].ProjectUrl)))
            {
                Show("The page could not be opened: " + _files[0].ProjectUrl, Themes.ThemeBrushes.Error);
            }
        }

        private void Show(string text, IBrush brush)
        {
            _status.Text = text;
            _status.Foreground = brush;
            _status.IsVisible = true;
        }
    }
}
