//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The busy marker of File &gt; Export machine and File &gt; Import machine (house UI guide
    /// section 7, "work in progress"): what is being done, a progress bar with the bytes done, the
    /// file being worked on, and Cancel. The work itself runs on a worker thread
    /// (<see cref="MachineArchive"/>); this window only shows it, so the main window never stops.
    /// </summary>
    /// <remarks>
    /// Cancel (and Esc, and the window's X) asks the work to stop; the work then removes what it
    /// had written and the main window says so. The window closes itself when the work ends.
    /// </remarks>
    public sealed class MachineArchiveProgressWindow : Window
    {
        /// <summary>Stops the work.</summary>
        private readonly CancellationTokenSource _cancel;

        /// <summary>The progress bar, 0..100.</summary>
        private readonly ProgressBar _bar;

        /// <summary>"12.0 MB of 700.0 MB".</summary>
        private readonly TextBlock _bytes;

        /// <summary>The file being worked on.</summary>
        private readonly TextBlock _file;

        /// <summary>The Cancel button.</summary>
        private readonly Button _cancelButton;

        /// <summary>True once the work has ended, so closing no longer means cancelling.</summary>
        private bool _ended;

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineArchiveProgressWindow"/> class.
        /// </summary>
        /// <param name="heading">What is being done, for example "Exporting C64".</param>
        /// <param name="note">One more line under the heading, or null.</param>
        /// <param name="cancel">Cancelled by the Cancel button.</param>
        public MachineArchiveProgressWindow(string heading, string? note, CancellationTokenSource cancel)
        {
            _cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));

            Title = "RetroCore";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

            TextBlock title = new TextBlock { Name = "ArchiveHeading", Text = heading, FontSize = 15, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = Themes.ThemeBrushes.PrimaryText, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            StackPanel root = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            root.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(note))
            {
                root.Children.Add(new TextBlock { Name = "ArchiveNote", Text = note, Foreground = Themes.ThemeBrushes.SecondaryText, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            }

            _bar = new ProgressBar { Name = "ArchiveProgress", Minimum = 0, Maximum = 100, Height = 8 };
            _bytes = new TextBlock { Name = "ArchiveBytes", Foreground = Themes.ThemeBrushes.PrimaryText };
            _file = new TextBlock { Name = "ArchiveFile", Foreground = Themes.ThemeBrushes.SecondaryText, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            root.Children.Add(_bar);
            root.Children.Add(_bytes);
            root.Children.Add(_file);

            // House UI guide section 6: buttons at the bottom right; Esc is Cancel.
            _cancelButton = new Button { Name = "ArchiveCancel", Content = "Cancel", MinWidth = 80, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            _cancelButton.Click += (_, _) => AskToStop();
            root.Children.Add(_cancelButton);
            Content = root;
        }

        /// <summary>Gets a value indicating whether the user asked the work to stop.</summary>
        public bool CancelAsked
        {
            get { return _cancel.IsCancellationRequested; }
        }

        /// <summary>Gets the progress shown, 0..100 (for tests).</summary>
        public double Percent
        {
            get { return _bar.Value; }
        }

        /// <summary>
        /// Shows how far the work has come. Called on the UI thread.
        /// </summary>
        /// <param name="done">Bytes done.</param>
        /// <param name="total">Bytes in all.</param>
        /// <param name="file">The file being worked on.</param>
        public void ShowProgress(long done, long total, string file)
        {
            _bar.Value = total <= 0 ? 0 : (double)done * 100.0 / total;
            _bytes.Text = RetroCoreHome.DescribeSize(done) + " of " + RetroCoreHome.DescribeSize(total)
                + " (" + ((int)_bar.Value).ToString(CultureInfo.InvariantCulture) + "%)";
            _file.Text = file;
        }

        /// <summary>The work has ended: closes the window without cancelling anything.</summary>
        public void End()
        {
            _ended = true;
            Close();
        }

        /// <inheritdoc/>
        protected override void OnClosing(WindowClosingEventArgs e)
        {
            // The window's X is the same as Cancel (house UI guide section 6). The window stays
            // until the work has removed its half-written files and ended.
            if (!_ended)
            {
                e.Cancel = true;
                AskToStop();
            }
            base.OnClosing(e);
        }

        /// <summary>Asks the work to stop, once.</summary>
        private void AskToStop()
        {
            if (_cancel.IsCancellationRequested) return;
            _cancel.Cancel();
            _cancelButton.IsEnabled = false;
            _bytes.Text = "Stopping...";
        }
    }
}
