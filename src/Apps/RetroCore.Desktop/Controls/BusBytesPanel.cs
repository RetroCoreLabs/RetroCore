//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Styling;

namespace RetroCore.Desktop.Controls
{
    /// <summary>The bytes of the chosen transfer: the data as numbers and letters, or the commands that went with it.</summary>
    public sealed class BusBytesPanel : UserControl
    {
        private readonly TextBlock _title;
        private readonly Button _data;
        private readonly Button _commands;
        private readonly ListBox _list;
        private bool _showCommands;
        private readonly ObservableCollection<string> _lines = new ObservableCollection<string>();

        /// <summary>The user switched between data and commands.</summary>
        public delegate void KindChanged();

        /// <summary>Raised when the user switches between data and commands.</summary>
        public event KindChanged? Switched;

        /// <summary>Builds the panel.</summary>
        public BusBytesPanel()
        {
            _title = UiParts.Text("Bytes", bold: true);
            _data = Choice("Data", "The data bytes, as numbers and as the device's letters");
            _data.Click += (_, _) => ShowCommands = false;
            _commands = Choice("Commands", "The command bytes that went with this transfer");
            _commands.Click += (_, _) => ShowCommands = true;
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 28 };
            head.Children.Add(_title);
            head.Children.Add(_data);
            head.Children.Add(_commands);

            _list = new ListBox
            {
                ItemsSource = _lines,
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<string>((line, _) => UiParts.Text(line ?? string.Empty, size: 11, mono: true)),
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
            Style tight = new Style(x => x.OfType<ListBoxItem>());
            tight.Setters.Add(new Setter(PaddingProperty, new Thickness(0, 1)));
            tight.Setters.Add(new Setter(MinHeightProperty, 0.0));
            _list.Styles.Add(tight);

            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
            Grid.SetRow(_list, 1);
            root.Children.Add(head);
            root.Children.Add(_list);
            Content = root;
            MarkChoice();
        }

        /// <summary>Gets or sets a value indicating whether the commands are shown and not the data.</summary>
        public bool ShowCommands
        {
            get => _showCommands;
            set
            {
                if (_showCommands != value)
                {
                    _showCommands = value;
                    MarkChoice();
                    Switched?.Invoke();
                }
            }
        }

        /// <summary>
        /// Sets whether this bus has command bytes of its own beside the data; without, the choice is not there.
        /// </summary>
        public bool HasCommands
        {
            set
            {
                _data.IsVisible = value;
                _commands.IsVisible = value;
            }
        }

        /// <summary>Gets the lines shown.</summary>
        public IReadOnlyList<string> Lines => _lines;

        /// <summary>Shows lines.</summary>
        /// <param name="title">The heading.</param>
        /// <param name="lines">The lines.</param>
        public void Show(string title, IReadOnlyList<string> lines)
        {
            _title.Text = title;
            // Only what differs is changed, so a transfer that grows does not throw the list back to its top.
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == _lines.Count)
                {
                    _lines.Add(lines[i]);
                }
                else if (_lines[i] != lines[i])
                {
                    _lines[i] = lines[i];
                }
            }
            while (_lines.Count > lines.Count)
            {
                _lines.RemoveAt(_lines.Count - 1);
            }
        }

        private static Button Choice(string words, string tip)
        {
            Button button = new Button { Content = words, MinWidth = 0, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            button.Classes.Add("list-choice");
            ToolTip.SetTip(button, tip);
            return button;
        }

        private void MarkChoice()
        {
            _data.Classes.Set("chosen", !_showCommands);
            _commands.Classes.Set("chosen", _showCommands);
        }
    }
}
