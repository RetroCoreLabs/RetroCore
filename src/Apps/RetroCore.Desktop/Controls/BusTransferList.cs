//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Styling;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The transfers of a bus as a table, for any bus that lists them. The chosen one shows its steps;
    /// one that went wrong is red with a sign.
    /// </summary>
    public sealed class BusTransferList : UserControl
    {
        // How many rows are built at first, and with each press of the button for older ones.
        private const int RowsAtOnce = 200;

        private readonly ObservableCollection<BusTransferRow> _shown = new ObservableCollection<BusTransferRow>();
        private readonly List<BusTransferRow> _wanted = new List<BusTransferRow>();
        private readonly ListBox _list;
        private readonly TextBlock _empty;
        private readonly Button _older;
        private int _most = RowsAtOnce;
        private bool _filling;

        /// <summary>The user chose a transfer.</summary>
        /// <param name="id">Its number.</param>
        public delegate void TransferChosen(int id);

        /// <summary>The user wants to see older transfers.</summary>
        public delegate void OlderAsked();

        /// <summary>Raised when more rows may be shown: call <see cref="Show"/> again.</summary>
        public event OlderAsked? OlderWanted;

        /// <summary>Raised when the user, not <see cref="Show"/>, chooses a transfer.</summary>
        public event TransferChosen? Chosen;

        /// <summary>Builds the list.</summary>
        /// <param name="colours">The colours of the members.</param>
        public BusTransferList(BusMemberColours colours)
        {
            _list = new ListBox
            {
                ItemsSource = _shown,
                ItemTemplate = new FuncDataTemplate<BusTransferRow>((row, _) => row == null ? null : new BusTransferRowView(row, colours)),
                // Every row is built, not only those in sight: the open one is much higher than the others,
                // and the standard panel then guesses where the first row is and leaves a hole above it.
                // Building 1,000 rows took 6.7 s in a test run, so the older ones come when asked for.
                ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel()),
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            Style tight = new Style(x => x.OfType<ListBoxItem>());
            tight.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
            tight.Setters.Add(new Setter(MinHeightProperty, 28.0));
            _list.Styles.Add(tight);
            _list.SelectionChanged += OnSelectionChanged;

            _empty = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _empty.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            _empty.VerticalAlignment = VerticalAlignment.Top;
            _empty.Margin = new Thickness(8);

            Border headings = new Border { Child = BusTransferRowView.Headings(), BorderThickness = new Thickness(0, 0, 0, 1) };
            UiParts.Themed(headings, Border.BorderBrushProperty, "BorderBrush");
            _older = new Button { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            _older.Click += (_, _) =>
            {
                _most += RowsAtOnce;
                OlderWanted?.Invoke();
            };
            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            Grid.SetRow(_older, 1);
            Grid.SetRow(_list, 2);
            Grid.SetRow(_empty, 2);
            root.Children.Add(headings);
            root.Children.Add(_older);
            root.Children.Add(_list);
            root.Children.Add(_empty);
            Content = root;
        }

        /// <summary>Gets the transfers shown.</summary>
        public IReadOnlyList<BusTransferRow> Shown => _shown;

        /// <summary>Gets the number of the chosen transfer; 0 when none is.</summary>
        public int ChosenId => _list.SelectedItem is BusTransferRow row ? row.Id : 0;

        /// <summary>
        /// Brings the table up to date. Rows that did not change stay as they are, so the list does not
        /// jump under the mouse.
        /// </summary>
        /// <param name="rows">Every transfer.</param>
        /// <param name="filter">Which are shown.</param>
        /// <param name="chosen">The number of the one to choose; 0 for none.</param>
        /// <param name="scroll">True to bring the chosen one into view.</param>
        /// <param name="whenEmpty">What to say when there is nothing to show.</param>
        public void Show(IReadOnlyList<BusTransferRow> rows, BusTransferFilter filter, int chosen, bool scroll, string whenEmpty)
        {
            _wanted.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                if (filter.Shows(rows[i]))
                {
                    _wanted.Add(rows[i]);
                }
            }

            // The newest are kept, and as many before them as it takes to show the chosen one.
            int left = Math.Max(0, _wanted.Count - _most);
            for (int i = 0; i < left && chosen > 0; i++)
            {
                if (_wanted[i].Id == chosen)
                {
                    left = i;
                }
            }
            _wanted.RemoveRange(0, left);
            _older.IsVisible = left > 0;
            _older.Content = "Show older ones, " + left.ToString("N0", CultureInfo.InvariantCulture) + " more";

            _filling = true;
            int same = 0;
            for (; same < _wanted.Count; same++)
            {
                // What is no longer shown goes out; then the row fits, is new, or has changed.
                while (same < _shown.Count && _shown[same].Id < _wanted[same].Id)
                {
                    _shown.RemoveAt(same);
                }
                if (same == _shown.Count || _shown[same].Id > _wanted[same].Id)
                {
                    _shown.Insert(same, _wanted[same]);
                }
                else if (!ReferenceEquals(_shown[same], _wanted[same]))
                {
                    _shown[same] = _wanted[same];
                }
            }
            while (_shown.Count > _wanted.Count)
            {
                _shown.RemoveAt(_shown.Count - 1);
            }

            BusTransferRow? pick = null;
            for (int i = _shown.Count - 1; i >= 0 && pick == null && chosen > 0; i--)
            {
                pick = _shown[i].Id == chosen ? _shown[i] : null;
            }
            if (!ReferenceEquals(_list.SelectedItem, pick))
            {
                _list.SelectedItem = pick;
            }
            if (scroll && pick != null)
            {
                _list.ScrollIntoView(pick);
            }
            _filling = false;

            _empty.Text = _shown.Count == 0 ? whenEmpty : string.Empty;
            _empty.IsVisible = _shown.Count == 0;
        }

        private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            // Choosing the same row again while the list is refilled must not come back here.
            if (!_filling && _list.SelectedItem is BusTransferRow row)
            {
                Chosen?.Invoke(row.Id);
            }
        }
    }
}
