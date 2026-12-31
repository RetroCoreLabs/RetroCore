//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// One line of text whose numbers stand in boxes of fixed width, so that nothing moves while they change.
    /// </summary>
    /// <remarks>
    /// Spaces before a number are not enough: without a font of equal character widths on the
    /// computer, a space is narrower than a digit and the line still jumps. A box is as wide as the number and
    /// the spaces before it would be if all of them were zeros. The caller keeps the count of characters the
    /// same (see <see cref="SpeedReadout"/>).
    /// </remarks>
    public sealed class SteadyNumbersText : StackPanel
    {
        /// <summary>The line to show.</summary>
        public static readonly StyledProperty<string?> TextProperty =
            AvaloniaProperty.Register<SteadyNumbersText, string?>(nameof(Text));

        /// <summary>The font of the line.</summary>
        public static readonly StyledProperty<FontFamily> FontFamilyProperty =
            TextBlock.FontFamilyProperty.AddOwner<SteadyNumbersText>();

        /// <summary>Initialises an empty line.</summary>
        public SteadyNumbersText()
        {
            Orientation = Orientation.Horizontal;
        }

        /// <summary>Gets or sets the line to show.</summary>
        public string? Text
        {
            get => GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        /// <summary>Gets or sets the font of the line.</summary>
        public FontFamily FontFamily
        {
            get => GetValue(FontFamilyProperty);
            set => SetValue(FontFamilyProperty, value);
        }

        /// <inheritdoc/>
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == TextProperty || change.Property == FontFamilyProperty || change.Property == TextBlock.FontSizeProperty) Fill();
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Fill(); // The font size of the window is known only now.
        }

        private static bool IsNumber(char c) => (c >= '0' && c <= '9') || c == '.' || c == '\u2014';

        /// <summary>Cuts the line into words and numbers, each in a text block of its own.</summary>
        private void Fill()
        {
            string text = Text ?? string.Empty;
            int used = 0;
            int at = 0;
            while (at < text.Length)
            {
                // The spaces before a number belong to its box.
                int end = at;
                while (end < text.Length && text[end] == ' ') end++;
                bool number = end < text.Length && IsNumber(text[end]);
                if (number)
                {
                    while (end < text.Length && IsNumber(text[end])) end++;
                }
                else
                {
                    while (end < text.Length && !IsNumber(text[end])) end++;
                    while (end < text.Length && end > at + 1 && text[end - 1] == ' ') end--;
                }

                TextBlock block = BlockAt(used++);
                block.Text = text.Substring(at, end - at);
                block.TextAlignment = number ? TextAlignment.Right : TextAlignment.Left;
                block.Width = number ? WidthOfZeros(block, end - at) : double.NaN;
                at = end;
            }

            while (Children.Count > used) Children.RemoveAt(Children.Count - 1);
        }

        private TextBlock BlockAt(int index)
        {
            if (index == Children.Count) Children.Add(new TextBlock());
            TextBlock block = (TextBlock)Children[index];
            block.FontFamily = FontFamily;
            return block;
        }

        private static double WidthOfZeros(TextBlock block, int count)
        {
            FormattedText zeros = new FormattedText(new string('0', count), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize, null);
            return Math.Ceiling(zeros.WidthIncludingTrailingWhitespace);
        }
    }
}
