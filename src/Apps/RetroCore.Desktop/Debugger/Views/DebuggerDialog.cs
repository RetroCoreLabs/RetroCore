//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// What the debugger window's question windows share: a line for each answer, the red strip that says what is
    /// wrong, and the buttons at the bottom right with the main one first.
    /// </summary>
    public abstract class DebuggerDialog : Window
    {
        private const double DialogWidth = 460;

        private readonly StackPanel _rows = new StackPanel { Spacing = 8 };
        private readonly StackPanel _buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };

        /// <summary>Builds the empty window.</summary>
        /// <param name="title">Its title.</param>
        protected DebuggerDialog(string title)
        {
            Title = title + " - RetroCore";
            Width = DialogWidth;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel all = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
            all.Children.Add(Problem);
            all.Children.Add(_rows);
            all.Children.Add(_buttons);
            Content = all;
        }

        /// <inheritdoc/>
        protected override System.Type StyleKeyOverride => typeof(Window);

        /// <summary>Gets the strip that says what is wrong.</summary>
        public ErrorStrip Problem { get; } = new ErrorStrip();

        /// <summary>Adds a line: a caption and the control for the answer.</summary>
        /// <param name="caption">The caption.</param>
        /// <param name="answer">The control.</param>
        /// <returns>The line, for showing and hiding it.</returns>
        protected Grid AddRow(string caption, Control answer)
        {
            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") };
            TextBlock name = UiParts.Text(caption, "SecondaryTextBrush");
            name.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(answer, 1);
            row.Children.Add(name);
            row.Children.Add(answer);
            AutomationProperties.SetName(answer, caption);
            _rows.Children.Add(row);
            return row;
        }

        /// <summary>Adds a line of words over the whole width.</summary>
        /// <param name="words">The words.</param>
        /// <returns>The text.</returns>
        protected TextBlock AddWords(string words)
        {
            TextBlock text = UiParts.Text(words, "SecondaryTextBrush");
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            _rows.Children.Add(text);
            return text;
        }

        /// <summary>Adds a control over the whole width.</summary>
        /// <param name="control">The control.</param>
        protected void AddControl(Control control)
        {
            _rows.Children.Add(control);
        }

        /// <summary>Makes a box for text in which addresses and expressions are written.</summary>
        /// <param name="hint">What it shows while it is empty.</param>
        /// <param name="text">What it holds.</param>
        /// <returns>The box.</returns>
        protected static TextBox Box(string hint, string text)
        {
            return new TextBox { PlaceholderText = hint, Text = text, FontFamily = UiParts.MonoFont, HorizontalAlignment = HorizontalAlignment.Stretch };
        }

        /// <summary>Adds the main button, which Enter presses, and Cancel.</summary>
        /// <param name="words">What the main button does.</param>
        /// <param name="main">What to do then.</param>
        /// <returns>The main button.</returns>
        protected Button AddButtons(string words, System.Action main)
        {
            Button button = new Button { Content = words, IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => main();
            Button cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => Close();
            _buttons.Children.Add(button);
            _buttons.Children.Add(cancel);
            return button;
        }
    }
}
