//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Commands.Help;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The help of the commands: the groups, the commands of a group, the text of a command.
    /// </summary>
    /// <remarks>
    /// A tool window (house UI guide section 4): one copy, not blocking. What is shown and what a key does comes
    /// from <see cref="HelpMenu"/>, the same as in retrocore-cli.
    /// </remarks>
    public sealed class CommandHelpWindow : Window
    {
        // What one press of Page Up or Page Down moves the mark by.
        private const int PageLines = 12;

        // The longest description in a list; the whole text is on the command's own page.
        private const int NoteWidth = 110;

        private readonly TextBlock _heading = new TextBlock { Name = "CommandHelpHeading", FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };

        private readonly ListBox _list = new ListBox { Name = "CommandHelpList" };

        private readonly SelectableTextBlock _text = new SelectableTextBlock { Name = "CommandHelpText", FontFamily = UiParts.MonoFont, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };

        private readonly ScrollViewer _scroller;

        private readonly TextBlock _keys = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

        private readonly Button _back = new Button { Name = "CommandHelpBack", Content = "Back", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };

        private readonly Button _open = new Button { Name = "CommandHelpOpen", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };

        private HelpMenu? _menu;

        private bool _filling;

        /// <summary>
        /// Tells that a command is wanted on the command line.
        /// </summary>
        /// <param name="path">The command, such as <c>device.boot</c>.</param>
        public delegate void CommandTaken(string path);

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandHelpWindow"/> class.
        /// </summary>
        public CommandHelpWindow()
        {
            Title = "Command help - RetroCore";
            Width = 960;
            Height = 640;
            MinWidth = 480;
            MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UiParts.Themed(this, BackgroundProperty, "WindowBackgroundBrush");
            UiParts.Themed(_heading, TextBlock.ForegroundProperty, "PrimaryTextBrush");
            UiParts.Themed(_text, TextBlock.ForegroundProperty, "PrimaryTextBrush");
            UiParts.Themed(_keys, TextBlock.ForegroundProperty, "SecondaryTextBrush");

            Button close = new Button { Content = "Close", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            close.Click += OnCloseClicked;
            _back.Click += OnBackClicked;
            _open.Click += OnOpenClicked;

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(_back);
            buttons.Children.Add(_open);
            buttons.Children.Add(close);
            DockPanel.SetDock(buttons, global::Avalonia.Controls.Dock.Right);

            DockPanel bottom = new DockPanel { Margin = new Thickness(12) };
            bottom.Children.Add(buttons);
            bottom.Children.Add(_keys);
            DockPanel.SetDock(bottom, global::Avalonia.Controls.Dock.Bottom);

            _heading.Margin = new Thickness(12, 12, 12, 8);
            DockPanel.SetDock(_heading, global::Avalonia.Controls.Dock.Top);

            _list.SelectionChanged += OnLineChosen;
            _list.DoubleTapped += OnLineDoubleTapped;
            _scroller = new ScrollViewer { Content = _text, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            Panel page = new Panel();
            page.Children.Add(_list);
            page.Children.Add(_scroller);

            DockPanel root = new DockPanel();
            root.Children.Add(bottom);
            root.Children.Add(_heading);
            root.Children.Add(page);
            Content = root;

            // Before the list and the buttons see them, so the keys mean the same on every page.
            AddHandler(KeyDownEvent, OnMenuKey, RoutingStrategies.Tunnel);
        }

        /// <summary>
        /// Raised when a command is wanted on the command line. The window closes by itself.
        /// </summary>
        public event CommandTaken? OnCommandTaken;

        /// <summary>
        /// Gets the page shown, for <c>ui.state</c>.
        /// </summary>
        public string StateText => _menu == null ? string.Empty : _menu.Title;

        /// <summary>
        /// Shows a help menu on the page it stands on.
        /// </summary>
        /// <param name="menu">The menu.</param>
        public void ShowMenu(HelpMenu menu)
        {
            _menu = menu ?? throw new ArgumentNullException(nameof(menu));
            FillPage();
        }

        /// <inheritdoc/>
        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            FocusPage();
        }

        private static bool TryMap(Key key, out HelpMenuKey menuKey)
        {
            menuKey = HelpMenuKey.Close;
            switch (key)
            {
                case Key.Up: menuKey = HelpMenuKey.Up; return true;
                case Key.Down: menuKey = HelpMenuKey.Down; return true;
                case Key.PageUp: menuKey = HelpMenuKey.PageUp; return true;
                case Key.PageDown: menuKey = HelpMenuKey.PageDown; return true;
                case Key.Home: menuKey = HelpMenuKey.First; return true;
                case Key.End: menuKey = HelpMenuKey.Last; return true;
                case Key.Enter: menuKey = HelpMenuKey.Enter; return true;
                case Key.Escape:
                case Key.Back: menuKey = HelpMenuKey.Back; return true;
                default: return false;
            }
        }

        private static int DigitOf(KeyEventArgs e)
        {
            if (e.KeyModifiers != KeyModifiers.None) return -1;
            if (e.Key >= Key.D0 && e.Key <= Key.D9) return e.Key - Key.D0;
            if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) return e.Key - Key.NumPad0;
            return -1;
        }

        private static ListBoxItem Row(HelpMenuItem item, HelpMenuPage page)
        {
            TextBlock number = new TextBlock { Text = item.Number.ToString(CultureInfo.InvariantCulture), HorizontalAlignment = HorizontalAlignment.Right };
            UiParts.Themed(number, TextBlock.ForegroundProperty, "SecondaryTextBrush");
            TextBlock name = new TextBlock { Text = item.Text, FontWeight = page == HelpMenuPage.Groups ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (page == HelpMenuPage.Commands) name.FontFamily = UiParts.MonoFont;
            TextBlock note = new TextBlock { Text = page == HelpMenuPage.Groups ? item.Note : HelpText.Short(item.Note, NoteWidth), TextTrimming = TextTrimming.CharacterEllipsis };
            UiParts.Themed(note, TextBlock.ForegroundProperty, "SecondaryTextBrush");

            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*,1.4*"), ColumnSpacing = 14 };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(note, 2);
            row.Children.Add(number);
            row.Children.Add(name);
            row.Children.Add(note);
            return new ListBoxItem { Content = row, Tag = item };
        }

        private void FillPage()
        {
            HelpMenu menu = _menu!;
            bool text = menu.Page == HelpMenuPage.Command;
            _heading.Text = menu.Title;
            _keys.Text = menu.Keys;
            _back.IsEnabled = menu.Page != HelpMenuPage.Groups;
            _open.Content = text ? "Put on the command line" : "Open";
            _list.IsVisible = !text;
            _scroller.IsVisible = text;
            _text.Text = menu.Text;
            _scroller.Offset = default;

            _filling = true;
            _list.Items.Clear();
            for (int i = 0; i < menu.Items.Count; i++) _list.Items.Add(Row(menu.Items[i], menu.Page));
            _filling = false;
            MarkLine();
            FocusPage();
        }

        private void MarkLine()
        {
            if (_menu!.Items.Count == 0) return;
            _filling = true;
            _list.SelectedIndex = _menu.Selected;
            _filling = false;
            _list.ScrollIntoView(_menu.Selected);
        }

        // The focus is on the list, or on the text, so a key never lands on a button by chance.
        private void FocusPage()
        {
            if (_list.IsVisible) _list.Focus();
            else _text.Focus();
        }

        private void Do(HelpMenuStep step, HelpMenuPage before)
        {
            string? path = _menu!.Command?.Path;
            switch (step)
            {
                case HelpMenuStep.Closed:
                    Close();
                    break;

                case HelpMenuStep.Taken:
                    Close();
                    OnCommandTaken?.Invoke(path!);
                    break;

                case HelpMenuStep.Changed:
                    if (_menu.Page != before) FillPage();
                    else MarkLine();
                    break;
            }
        }

        private void Press(HelpMenuKey key)
        {
            if (_menu == null) return;
            HelpMenuPage before = _menu.Page;
            HelpMenuStep step = _menu.Handle(key, PageLines);
            if (step == HelpMenuStep.None && before == HelpMenuPage.Command) MoveText(key);
            else Do(step, before);
        }

        private void MoveText(HelpMenuKey key)
        {
            switch (key)
            {
                case HelpMenuKey.Up: _scroller.LineUp(); break;
                case HelpMenuKey.Down: _scroller.LineDown(); break;
                case HelpMenuKey.PageUp: _scroller.PageUp(); break;
                case HelpMenuKey.PageDown: _scroller.PageDown(); break;
                case HelpMenuKey.First: _scroller.ScrollToHome(); break;
                case HelpMenuKey.Last: _scroller.ScrollToEnd(); break;
            }
        }

        private void OnMenuKey(object? sender, KeyEventArgs e)
        {
            if (_menu == null) return;

            // Enter on a button the user went to with Tab presses that button.
            if (e.Key == Key.Enter && FocusManager?.GetFocusedElement() is Button) return;

            int digit = DigitOf(e);
            if (digit >= 0)
            {
                HelpMenuPage before = _menu.Page;
                Do(_menu.HandleDigit(digit), before);
                e.Handled = true;
                return;
            }

            if (e.KeyModifiers != KeyModifiers.None || !TryMap(e.Key, out HelpMenuKey key)) return;
            Press(key);
            e.Handled = true;
        }

        private void OnLineChosen(object? sender, SelectionChangedEventArgs e)
        {
            if (!_filling && _menu != null) _menu.Select(_list.SelectedIndex);
        }

        private void OnLineDoubleTapped(object? sender, TappedEventArgs e)
        {
            Press(HelpMenuKey.Enter);
        }

        private void OnBackClicked(object? sender, RoutedEventArgs e)
        {
            Press(HelpMenuKey.Back);
        }

        private void OnOpenClicked(object? sender, RoutedEventArgs e)
        {
            Press(HelpMenuKey.Enter);
        }

        private void OnCloseClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
