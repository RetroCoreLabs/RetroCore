//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// A list that goes on while the machine runs, the newest line first. It moves only while its top is in
    /// sight; further down it stands still and a button tells how many newer lines there are. A line that
    /// changes is changed where it stands, so the chosen line and the place in the list stay.
    /// </summary>
    public sealed class BusLineList : UserControl
    {
        // So near the top counts as the top.
        private const string SecondClass = "second";
        private const double TopEdge = 4;

        private readonly ObservableCollection<Entry> _entries = new ObservableCollection<Entry>();
        private readonly ListBox _list;
        private readonly Button _newer;
        private readonly TextBlock _newerWords;
        private readonly TextBlock _empty;
        private readonly bool _mono;
        private IReadOnlyList<BusListLine> _lines = System.Array.Empty<BusListLine>();
        private bool _syncing;

        /// <summary>A line was chosen.</summary>
        /// <param name="line">The line.</param>
        public delegate void LineChosen(BusListLine line);

        /// <summary>Raised when the user chooses a line with the mouse or the keys.</summary>
        public event LineChosen? Chosen;

        /// <summary>Told which line the user asked a menu for, and where to open it.</summary>
        /// <param name="line">The line.</param>
        /// <param name="at">The control the menu opens at.</param>
        public delegate void LineMenuWanted(BusListLine line, Control at);

        /// <summary>Raised when the user right-clicks a line, or presses the menu key on it.</summary>
        public event LineMenuWanted? MenuWanted;

        /// <summary>Makes an empty list.</summary>
        /// <param name="name">Its name, for a screen reader.</param>
        /// <param name="mono">Whether the words are in a font of one width, for records.</param>
        public BusLineList(string name, bool mono)
        {
            _mono = mono;
            _list = new ListBox
            {
                ItemsSource = _entries,
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<Entry>((entry, _) => entry == null ? null : new Row(entry, _mono)),
            };
            AutomationProperties.SetName(_list, name);
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            Style tight = new Style(x => x.OfType<ListBoxItem>());
            tight.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
            tight.Setters.Add(new Setter(MinHeightProperty, 0.0));
            _list.Styles.Add(tight);
            // The grey words of the chosen line stand on its colour, where grey cannot be read.
            Style second = new Style(x => x.OfType<ListBoxItem>().Descendant().OfType<TextBlock>().Class(SecondClass));
            second.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryTextBrush")));
            _list.Styles.Add(second);
            Style chosen = new Style(x => x.OfType<ListBoxItem>().Class(":selected").Descendant().OfType<TextBlock>().Class(SecondClass));
            chosen.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush")));
            _list.Styles.Add(chosen);
            // The list must not run to the chosen line when newer ones come in above it.
            _list.AutoScrollToSelectedItem = false;
            _list.SelectionChanged += OnSelectionChanged;
            _list.Tapped += OnTapped;
            _list.ContextRequested += OnContextRequested;

            _newerWords = UiParts.Text(string.Empty);
            _newer = new Button { Content = _newerWords, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
            _newer.Classes.Add("list-choice");
            _newer.Classes.Add("chosen");
            ToolTip.SetTip(_newer, "Go to the newest line (Home)");
            _newer.Click += (_, _) => GoToNewest();

            _empty = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _empty.TextWrapping = TextWrapping.Wrap;
            _empty.TextTrimming = TextTrimming.None;
            _empty.TextAlignment = TextAlignment.Center;
            _empty.HorizontalAlignment = HorizontalAlignment.Center;
            _empty.VerticalAlignment = VerticalAlignment.Top;
            _empty.Margin = new Thickness(24, 32, 24, 0);

            Grid root = new Grid();
            root.Children.Add(_list);
            root.Children.Add(_empty);
            root.Children.Add(_newer);
            Content = root;
        }

        /// <summary>Gets the lines in the list, the newest first.</summary>
        public IReadOnlyList<string> Texts
        {
            get
            {
                List<string> texts = new List<string>(_entries.Count);
                for (int i = 0; i < _entries.Count; i++) texts.Add(_entries[i].Line.ToString());
                return texts;
            }
        }

        /// <summary>Gets how many lines are in the list.</summary>
        public int Count => _entries.Count;

        /// <summary>Gets how many newer lines wait because the top is not in sight.</summary>
        public int Newer { get; private set; }

        /// <summary>Gets the chosen line; null for none.</summary>
        public BusListLine? ChosenLine => (_list.SelectedItem as Entry)?.Line;

        /// <summary>Gets how far down the list stands.</summary>
        public double Place => _list.Scroll?.Offset.Y ?? 0;

        /// <summary>Gets why nothing is shown; empty when something is.</summary>
        public string EmptyText => _empty.IsVisible ? _empty.Text ?? string.Empty : string.Empty;

        /// <summary>Gives the line at a place.</summary>
        /// <param name="index">0 for the newest.</param>
        /// <returns>The line.</returns>
        public BusListLine LineAt(int index) => _entries[index].Line;

        /// <summary>Shows lines.</summary>
        /// <param name="lines">The lines, oldest first.</param>
        /// <param name="whyEmpty">What to say when there are none.</param>
        /// <param name="anew">True when something else is listed than before, e.g. another filter: the list then starts at its top.</param>
        public void Show(IReadOnlyList<BusListLine> lines, string whyEmpty, bool anew)
        {
            _lines = lines;
            _empty.Text = whyEmpty;
            _empty.IsVisible = lines.Count == 0;
            _syncing = true;
            bool top = anew || Place <= TopEdge;
            Newer = Merge(lines, top || _entries.Count == 0);
            _syncing = false;
            if (top && _entries.Count > 0 && Place > 0) _list.ScrollIntoView(0);
            _newer.IsVisible = Newer > 0;
            if (Newer > 0) _newerWords.Text = Newer.ToString("N0", CultureInfo.InvariantCulture) + " newer";
        }

        /// <summary>Puts the newest line in and goes to it.</summary>
        public void GoToNewest()
        {
            Show(_lines, _empty.Text ?? string.Empty, true);
            if (_entries.Count > 0) _list.ScrollIntoView(0);
        }

        /// <summary>Marks a line as chosen without telling anybody.</summary>
        /// <param name="index">Which one; -1 for none.</param>
        /// <param name="reveal">Whether to bring it into sight.</param>
        public void Mark(int index, bool reveal)
        {
            if (_list.SelectedIndex != index)
            {
                _syncing = true;
                _list.SelectedIndex = index;
                _syncing = false;
            }
            if (reveal && index >= 0) _list.ScrollIntoView(index);
        }

        /// <summary>Chooses a line as the user would.</summary>
        /// <param name="index">Which one.</param>
        public void Choose(int index)
        {
            Mark(index, true);
            Chosen?.Invoke(_entries[index].Line);
        }

        // Both lists go from new to old, so one walk puts them together. What did not change keeps its entry.
        private int Merge(IReadOnlyList<BusListLine> lines, bool takeNewer)
        {
            int newer = 0;
            int at = 0;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                BusListLine line = lines[i];
                while (at < _entries.Count && _entries[at].Line.CompareTo(line) > 0) _entries.RemoveAt(at);
                if (at < _entries.Count && _entries[at].Line.CompareTo(line) == 0)
                {
                    _entries[at].Line = line;
                    at++;
                }
                else if (at == 0 && !takeNewer)
                {
                    newer++;
                }
                else
                {
                    _entries.Insert(at, new Entry(line));
                    at++;
                }
            }
            while (_entries.Count > at) _entries.RemoveAt(_entries.Count - 1);
            // Nothing of what was shown is left, e.g. after Clear: there is no place to keep.
            return _entries.Count == 0 && newer > 0 ? Merge(lines, true) : newer;
        }

        private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!_syncing && e.AddedItems.Count > 0 && e.AddedItems[0] is Entry entry) Chosen?.Invoke(entry.Line);
        }

        // A click on the line already chosen brings its details back after they were closed.
        // The line under the pointer, or the chosen one when the menu key was pressed.
        private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
        {
            Entry? entry = (e.Source as StyledElement)?.DataContext as Entry ?? _list.SelectedItem as Entry;
            if (entry == null || MenuWanted == null)
            {
                return;
            }
            MenuWanted(entry.Line, _list);
            e.Handled = true;
        }

        private void OnTapped(object? sender, TappedEventArgs e)
        {
            if (_list.SelectedItem is Entry entry) Chosen?.Invoke(entry.Line);
        }

        /// <summary>One place in the list; its line changes while the work goes on.</summary>
        private sealed class Entry
        {
            private BusListLine _line;

            public Entry(BusListLine line) => _line = line;

            public delegate void LineChanged();

            public event LineChanged? Changed;

            public BusListLine Line
            {
                get => _line;
                set
                {
                    bool same = _line.LooksAs(value);
                    _line = value;
                    if (!same) Changed?.Invoke();
                }
            }
        }

        /// <summary>Draws one line.</summary>
        private sealed class Row : Border
        {
            private readonly Entry _entry;
            private readonly bool _mono;
            private readonly TextBlock _time;
            private readonly ContentControl _sign = new ContentControl { Width = 16, VerticalAlignment = VerticalAlignment.Top };
            private readonly TextBlock _bus;
            private readonly TextBlock _words;
            private readonly TextBlock _under;
            private readonly TextBlock _took;
            private readonly Run _lead = new Run();
            private readonly Run _text = new Run();
            private string _shownIcon = "none";
            private string _shownBrush = string.Empty;

            public Row(Entry entry, bool mono)
            {
                _entry = entry;
                _mono = mono;
                Padding = new Thickness(8, mono ? 1 : 5);
                CornerRadius = new CornerRadius(6);
                _time = Second(true);
                _time.MinWidth = mono ? 76 : 48;
                _time.TextAlignment = TextAlignment.Right;
                _time.Margin = new Thickness(0, mono ? 0 : 2, 0, 0);
                _bus = Second(false);
                _bus.Width = 44;
                _bus.Margin = new Thickness(0, mono ? 0 : 2, 0, 0);
                _words = UiParts.Text(string.Empty, size: mono ? 11 : 13, mono: mono);
                _words.TextWrapping = mono ? TextWrapping.NoWrap : TextWrapping.Wrap;
                if (!mono) _words.TextTrimming = TextTrimming.None;
                _words.Inlines!.Add(_lead);
                _words.Inlines!.Add(_text);
                _under = UiParts.Text(string.Empty);
                _under.TextWrapping = TextWrapping.Wrap;
                _under.TextTrimming = TextTrimming.None;
                _took = Second(false);
                _took.Margin = new Thickness(0, 2, 0, 0);

                StackPanel middle = new StackPanel();
                middle.Children.Add(_words);
                middle.Children.Add(_under);
                Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"), ColumnSpacing = 8 };
                Control[] parts = { _time, _sign, _bus, middle, _took };
                for (int i = 0; i < parts.Length; i++)
                {
                    Grid.SetColumn(parts[i], i);
                    grid.Children.Add(parts[i]);
                }
                Child = grid;
                Draw();
            }

            protected override System.Type StyleKeyOverride => typeof(Border);

            protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
            {
                base.OnAttachedToVisualTree(e);
                _entry.Changed += Draw;
                Draw();
            }

            protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
            {
                _entry.Changed -= Draw;
                base.OnDetachedFromVisualTree(e);
            }

            private void Draw()
            {
                BusListLine line = _entry.Line;
                bool problem = line.Kind == BusListLineKind.Problem;
                _time.Text = line.Time;
                _bus.Text = line.BusId;
                _bus.IsVisible = line.BusId.Length > 0;
                _lead.FontWeight = _mono ? FontWeight.Normal : FontWeight.SemiBold;
                _lead.Text = line.Lead + (line.Lead.Length > 0 && !line.Text.StartsWith(' ') ? " " : string.Empty);
                _text.Text = line.Text;
                _text.FontWeight = line.Kind == BusListLineKind.Mark ? FontWeight.SemiBold : FontWeight.Normal;
                _under.Text = line.Under;
                _under.IsVisible = line.Under.Length > 0;
                _took.Text = line.Took;
                _took.IsVisible = line.Took.Length > 0;
                string text = problem ? "ErrorPanelTextBrush" : "PrimaryTextBrush";
                UiParts.Themed(_words, TextBlock.ForegroundProperty, text);
                UiParts.Themed(_under, TextBlock.ForegroundProperty, text);
                if (problem) UiParts.Themed(this, BackgroundProperty, "ErrorPanelBackgroundBrush");
                else Background = null;
                if (_shownIcon != line.Icon || _shownBrush != line.BrushKey)
                {
                    _shownIcon = line.Icon;
                    _shownBrush = line.BrushKey;
                    _sign.Content = Sign(line);
                }
                AutomationProperties.SetName(this, line.ToString());
            }

            // Grey, or the normal colour in the chosen line: the styles of the list say which.
            private static TextBlock Second(bool mono)
            {
                TextBlock text = UiParts.Text(string.Empty, size: 11, mono: mono);
                text.ClearValue(TextBlock.ForegroundProperty);
                text.Classes.Add(SecondClass);
                text.VerticalAlignment = VerticalAlignment.Top;
                return text;
            }

            private static Control Sign(BusListLine line)
            {
                if (line.Icon.Length > 0) return UiParts.Icon(line.Icon, line.BrushKey);
                // The bar is never the only sign: the line names its bus or its kind.
                Border bar = new Border { Width = 4, Height = 13, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center };
                UiParts.Themed(bar, BackgroundProperty, line.BrushKey);
                return bar;
            }
        }
    }
}
