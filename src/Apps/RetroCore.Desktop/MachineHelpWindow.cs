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
using Avalonia.Interactivity;
using Avalonia.Layout;

using RetroCore.Desktop.Controls;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The help of one machine: its chapters on the left, the chosen one on the right.
    /// </summary>
    /// <remarks>
    /// A tool window (house UI guide section 4): one copy, not blocking. The text comes from the machine's
    /// package (<see cref="MachineHelp"/>), so nothing is read from disk and the machine need not run.
    /// </remarks>
    public sealed class MachineHelpWindow : Window
    {
        private readonly ListBox _chapters = new ListBox { Name = "HelpChapters", Width = 250 };

        private readonly HelpDocumentView _page = new HelpDocumentView { Margin = new Thickness(24, 12, 24, 24) };

        private readonly ScrollViewer _scroller;

        private readonly CheckBox _notAgain;

        private MachineHelp? _help;

        /// <summary>
        /// Tells that the box "Do not show again" was ticked or cleared.
        /// </summary>
        /// <param name="notAgain">True when ticked.</param>
        public delegate void NotAgainChanged(bool notAgain);

        /// <summary>
        /// Opens a web address.
        /// </summary>
        /// <param name="address">The address.</param>
        public delegate void WebAddressOpener(Uri address);

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineHelpWindow"/> class.
        /// </summary>
        /// <param name="notAgain">Whether the box "Do not show again" is ticked.</param>
        public MachineHelpWindow(bool notAgain)
        {
            Width = 960;
            Height = 700;
            MinWidth = 560;
            MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");
            OpenWebAddress = OpenInBrowser;

            Button close = new Button { Content = "Close", MinWidth = 80, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            close.Click += OnCloseClicked;
            DockPanel.SetDock(close, global::Avalonia.Controls.Dock.Right);

            _notAgain = new CheckBox { Name = "HelpNotAgain", Content = "Do not show again when a machine is started for the first time", IsChecked = notAgain };
            _notAgain.IsCheckedChanged += OnNotAgainClicked;

            DockPanel bottom = new DockPanel { Margin = new Thickness(12) };
            bottom.Children.Add(close);
            bottom.Children.Add(_notAgain);
            DockPanel.SetDock(bottom, global::Avalonia.Controls.Dock.Bottom);

            _chapters.SelectionChanged += OnChapterChosen;
            DockPanel.SetDock(_chapters, global::Avalonia.Controls.Dock.Left);

            _page.OnLinkClicked += OnLinkClicked;
            _scroller = new ScrollViewer { Content = _page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            DockPanel root = new DockPanel();
            root.Children.Add(bottom);
            root.Children.Add(_chapters);
            root.Children.Add(_scroller);
            Content = root;
        }

        /// <summary>
        /// Raised when the user ticks or clears "Do not show again".
        /// </summary>
        public event NotAgainChanged? OnNotAgainChanged;

        /// <summary>
        /// Gets or sets what opens a web address: the browser. A test puts its own in.
        /// </summary>
        public WebAddressOpener OpenWebAddress { get; set; }

        /// <summary>
        /// Gets the catalogue id of the machine shown.
        /// </summary>
        public string MachineId { get; private set; } = string.Empty;

        /// <summary>
        /// Gets the machine and the chapter shown, for <c>ui.state</c>.
        /// </summary>
        public string StateText
        {
            get { return MachineId + " " + ((_chapters.SelectedItem as ListBoxItem)?.Tag as MachineHelpChapter)?.Key; }
        }

        /// <summary>
        /// Shows a machine's help.
        /// </summary>
        /// <param name="machineId">The catalogue id.</param>
        /// <param name="help">The help.</param>
        /// <param name="chapter">The chapter, or <see langword="null"/> for the first one.</param>
        /// <returns><see langword="false"/> when the machine does not have that chapter; its first one is shown.</returns>
        public bool ShowHelp(string machineId, MachineHelp help, MachineHelpChapter? chapter)
        {
            MachineId = machineId;
            _help = help;
            Title = "Help: " + help.Name + " - RetroCore";
            _chapters.Items.Clear();
            for (int i = 0; i < help.Chapters.Count; i++)
            {
                _chapters.Items.Add(new ListBoxItem { Content = help.Chapters[i].Title, Tag = help.Chapters[i] });
            }

            return Choose(chapter) || chapter == null;
        }

        /// <summary>
        /// Sets the box "Do not show again" as the settings have it, without raising <see cref="OnNotAgainChanged"/>.
        /// </summary>
        /// <param name="notAgain">Whether it is ticked.</param>
        public void SetNotAgain(bool notAgain)
        {
            _notAgain.IsCheckedChanged -= OnNotAgainClicked;
            _notAgain.IsChecked = notAgain;
            _notAgain.IsCheckedChanged += OnNotAgainClicked;
        }

        private bool Choose(MachineHelpChapter? chapter)
        {
            IReadOnlyList<MachineHelpChapter> chapters = _help!.Chapters;
            for (int i = 0; i < chapters.Count; i++)
            {
                if (chapters[i] != chapter) continue;
                _chapters.SelectedIndex = i;
                return true;
            }

            _chapters.SelectedIndex = 0;
            return false;
        }

        private void OnChapterChosen(object? sender, SelectionChangedEventArgs e)
        {
            if (_help == null || _chapters.SelectedItem is not ListBoxItem { Tag: MachineHelpChapter chapter }) return;
            _page.Show(_help.Read(chapter));
            _scroller.Offset = default;
        }

        private void OnLinkClicked(string target)
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out Uri? address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp))
            {
                OpenWebAddress(address);
                return;
            }

            MachineHelpChapter? chapter = MachineHelpChapters.FromLink(target);
            if (chapter != null) Choose(chapter);
            string anchor = HelpAnchor.FromLink(target);
            if (anchor.Length == 0) return;

            // The new page has no size before it is laid out, and the heading no place on it.
            UpdateLayout();
            if (_page.TopOf(anchor) is double top) _scroller.Offset = new Vector(0, top);
        }

        private void OpenInBrowser(Uri address)
        {
            _ = Launcher.LaunchUriAsync(address);
        }

        private void OnNotAgainClicked(object? sender, RoutedEventArgs e)
        {
            OnNotAgainChanged?.Invoke(_notAgain.IsChecked == true);
        }

        private void OnCloseClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
