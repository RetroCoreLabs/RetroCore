//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Common;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The licences and copyright notices of the work of others in the program: its parts to the left, the text
    /// of the chosen one to the right.
    /// </summary>
    /// <remarks>
    /// A tool window (house UI guide section 4): one copy, not blocking. The <c>licences</c> command shows the
    /// same texts.
    /// </remarks>
    public sealed class LicencesWindow : Window
    {
        private readonly ThirdPartyNotice[] _notices = ThirdPartyNotices.FindAll();

        private readonly ListBox _list = new ListBox { Name = "LicencesList", Width = 280 };

        private readonly SelectableTextBlock _text = new SelectableTextBlock { Name = "LicencesText", FontFamily = UiParts.MonoFont, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };

        private readonly ScrollViewer _scroller;

        /// <summary>
        /// Initializes a new instance of the <see cref="LicencesWindow"/> class.
        /// </summary>
        public LicencesWindow()
        {
            Title = "Licences - RetroCore";
            Width = 960;
            Height = 640;
            MinWidth = 560;
            MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");
            UiParts.Themed(_text, TextBlock.ForegroundProperty, "PrimaryTextBrush");

            TextBlock heading = new TextBlock
            {
                Text = "RetroCore is under the MIT licence. These parts hold work of others, with licences of their own.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12),
            };
            UiParts.Themed(heading, TextBlock.ForegroundProperty, "PrimaryTextBrush");
            DockPanel.SetDock(heading, global::Avalonia.Controls.Dock.Top);

            Button close = new Button { Content = "Close", MinWidth = 80, Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center };
            close.Click += OnCloseClicked;
            DockPanel.SetDock(close, global::Avalonia.Controls.Dock.Bottom);
            DockPanel.SetDock(_list, global::Avalonia.Controls.Dock.Left);

            for (int i = 0; i < _notices.Length; i++) _list.Items.Add(_notices[i].Title);
            _list.SelectionChanged += OnPartChosen;
            _scroller = new ScrollViewer { Content = _text, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            DockPanel root = new DockPanel();
            root.Children.Add(heading);
            root.Children.Add(close);
            root.Children.Add(_list);
            root.Children.Add(_scroller);
            Content = root;

            KeyDown += OnWindowKey;
            if (_notices.Length > 0) _list.SelectedIndex = 0;
        }

        /// <summary>Gets the part whose text is shown, for <c>ui.state</c>.</summary>
        public string StateText => _list.SelectedIndex < 0 ? "empty" : _notices[_list.SelectedIndex].Title;

        private void OnPartChosen(object? sender, SelectionChangedEventArgs e)
        {
            if (_list.SelectedIndex < 0) return;
            _text.Text = _notices[_list.SelectedIndex].Text;
            _scroller.Offset = default;
        }

        private void OnCloseClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnWindowKey(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        }
    }
}
