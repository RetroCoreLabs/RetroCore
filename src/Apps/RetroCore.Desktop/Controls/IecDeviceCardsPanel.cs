//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>The members of a serial bus as cards, see <see cref="IecDeviceCard"/>.</summary>
    public sealed class IecDeviceCardsPanel : UserControl
    {
        // RetroFrame's icon set has no floppy disk and no printer.
        private const string PrinterIcon = "M4,6 L4,2 L12,2 L12,6 M2,6 L14,6 L14,11 L2,11 Z M4,9.5 L12,9.5 L12,14 L4,14 Z";
        private const string DiskIcon = "M2,2 L14,2 L14,14 L2,14 Z M5,8 A3,3 0 1 1 11,8 A3,3 0 1 1 5,8 Z";

        private readonly BusMemberColours _colours;
        private readonly StackPanel _cards = new StackPanel { Spacing = 8 };
        private readonly List<string> _drawn = new List<string>();

        /// <summary>Builds the panel.</summary>
        /// <param name="colours">The colours of the members.</param>
        public IecDeviceCardsPanel(BusMemberColours colours)
        {
            _colours = colours;
            Content = new ScrollViewer { Content = _cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }

        /// <summary>Gets the words on each card, for tests and for <c>ui.state</c>.</summary>
        public IReadOnlyList<string> Texts => _drawn;

        /// <summary>Shows the members. A card whose words are the same is left alone.</summary>
        /// <param name="cards">The members.</param>
        public void Show(IReadOnlyList<IecDeviceCard> cards)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                string words = cards[i].ToString();
                if (i < _drawn.Count && _drawn[i] == words)
                {
                    continue;
                }
                Control card = Draw(cards[i]);
                if (i < _drawn.Count)
                {
                    _drawn[i] = words;
                    _cards.Children[i] = card;
                }
                else
                {
                    _drawn.Add(words);
                    _cards.Children.Add(card);
                }
            }
            for (int i = _drawn.Count - 1; i >= cards.Count; i--)
            {
                _drawn.RemoveAt(i);
                _cards.Children.RemoveAt(i);
            }
        }

        private Border Draw(IecDeviceCard card)
        {
            string colour = _colours.KeyOf(card.Member);
            string icon = card.Member < 0 ? LineIcons.HomeComputer : card.IsPrinter ? PrinterIcon : DiskIcon;
            Grid title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            TextBlock name = Wrapped(card.Title, "PrimaryTextBrush", 13);
            name.FontWeight = FontWeight.SemiBold;
            Grid.SetColumn(name, 1);
            Control picture = UiParts.Icon(icon, colour);
            picture.VerticalAlignment = VerticalAlignment.Top;
            title.Children.Add(picture);
            title.Children.Add(name);

            StackPanel rows = new StackPanel { Spacing = 4 };
            rows.Children.Add(title);
            Add(rows, card.Detail, "SecondaryTextBrush", 13);
            Add(rows, card.State, "PrimaryTextBrush", 13);
            Add(rows, card.Mechanism, "PrimaryTextBrush", 13);
            if (card.Error.Length > 0)
            {
                Grid error = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                TextBlock words = Wrapped(card.Error, "ErrorPanelTextBrush", 13);
                Grid.SetColumn(words, 1);
                error.Children.Add(UiParts.Icon(LineIcons.WarningSign, "ErrorPanelTextBrush"));
                error.Children.Add(words);
                rows.Children.Add(error);
            }
            Add(rows, card.Holds.Length > 0 ? "pulls " + card.Holds : "pulls no line", "SecondaryTextBrush", 11);

            bool failed = card.Error.Length > 0;
            Border stripe = new Border { Child = rows, BorderThickness = new Thickness(4, 0, 0, 0), CornerRadius = new CornerRadius(8, 0, 0, 8), Padding = new Thickness(8) };
            UiParts.Themed(stripe, Border.BorderBrushProperty, colour);
            Border border = new Border { Child = stripe, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            UiParts.Themed(border, Border.BackgroundProperty, failed ? "ErrorPanelBackgroundBrush" : "PanelBackgroundBrush");
            UiParts.Themed(border, Border.BorderBrushProperty, failed ? "ErrorPanelBorderBrush" : "BorderBrush");
            return border;
        }

        private static void Add(StackPanel rows, string words, string brushKey, double size)
        {
            if (words.Length > 0)
            {
                rows.Children.Add(Wrapped(words, brushKey, size));
            }
        }

        private static TextBlock Wrapped(string words, string brushKey, double size)
        {
            TextBlock text = UiParts.Text(words, brushKey, size);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            return text;
        }
    }
}
