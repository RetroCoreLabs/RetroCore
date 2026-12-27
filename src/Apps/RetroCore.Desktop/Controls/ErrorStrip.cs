//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The red strip at the top of a window that says what went wrong (UI style guide, section 7). It
    /// stays until the user closes it or the window says the error is over.
    /// </summary>
    public sealed class ErrorStrip : Border
    {
        private readonly TextBlock _text;

        /// <summary>Builds the strip, hidden.</summary>
        public ErrorStrip()
        {
            IsVisible = false;
            Padding = new Thickness(12, 8);
            CornerRadius = new CornerRadius(6);
            BorderThickness = new Thickness(1);
            UiParts.Themed(this, BackgroundProperty, "ErrorPanelBackgroundBrush");
            UiParts.Themed(this, BorderBrushProperty, "ErrorPanelBorderBrush");

            _text = UiParts.Text(string.Empty, "ErrorPanelTextBrush");
            _text.TextWrapping = TextWrapping.Wrap;
            _text.TextTrimming = TextTrimming.None;
            Button close = new Button { Content = "Close" };
            close.Click += (_, _) => Clear();

            // A drawn sign too, so red is not the only sign of an error.
            Control sign = UiParts.Icon(LineIcons.WarningSign, "ErrorPanelTextBrush");
            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(_text, 1);
            Grid.SetColumn(close, 2);
            row.Children.Add(sign);
            row.Children.Add(_text);
            row.Children.Add(close);
            Child = row;
        }

        /// <inheritdoc/>
        protected override System.Type StyleKeyOverride => typeof(Border);

        /// <summary>Gets what it says; empty when it is hidden.</summary>
        public string Text => IsVisible ? _text.Text ?? string.Empty : string.Empty;

        /// <summary>Gets the text's brush, for checking that it can be read.</summary>
        public IBrush? TextBrush => _text.Foreground;

        /// <summary>Shows an error.</summary>
        /// <param name="text">What went wrong.</param>
        public void Show(string text)
        {
            _text.Text = text;
            IsVisible = true;
        }

        /// <summary>The error is over.</summary>
        public void Clear()
        {
            _text.Text = string.Empty;
            IsVisible = false;
        }
    }
}
