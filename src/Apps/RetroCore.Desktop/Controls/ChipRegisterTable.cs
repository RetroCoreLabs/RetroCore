//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Chips;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The register table of the Chip Inspector: a heading that stays in place, a section for each bank of registers and a
    /// row for each register.
    /// </summary>
    /// <remarks>
    /// <para>The columns are as wide as the widest value of the chip needs, so an 8-bit chip leaves the room to the
    /// descriptions. Where there is no room for a description column, the description goes under its register instead of
    /// being cut off.</para>
    /// <para>The edge of a heading is dragged to change a width, and a click on a heading sorts. The rows are put in order at
    /// the click only: a value that changes while the machine runs never moves its row.</para>
    /// </remarks>
    public sealed class ChipRegisterTable : UserControl
    {
        /// <summary>
        /// The column of the arrow that opens the bits.
        /// </summary>
        public const int ToggleColumn = 0;

        /// <summary>
        /// The column of the address or number of the register.
        /// </summary>
        public const int AddressColumn = 1;

        /// <summary>
        /// The column of the name.
        /// </summary>
        public const int NameColumn = 2;

        /// <summary>
        /// The column of the value in hex, or in octal on a machine that counts so.
        /// </summary>
        public const int ValueColumn = 3;

        /// <summary>
        /// The column of the value in decimal.
        /// </summary>
        public const int DecimalColumn = 4;

        /// <summary>
        /// The column of the value in binary.
        /// </summary>
        public const int BinaryColumn = 5;

        /// <summary>
        /// The column that says who may read and write.
        /// </summary>
        public const int AccessColumn = 6;

        /// <summary>
        /// The column of the description, which takes the room that is left.
        /// </summary>
        public const int DescriptionColumn = 7;

        /// <summary>
        /// The column of the edit button.
        /// </summary>
        public const int EditColumn = 8;

        /// <summary>
        /// Space at the left and right of a row.
        /// </summary>
        public const double SideMargin = 12;

        /// <summary>
        /// Width of the column with the arrow.
        /// </summary>
        public const double ToggleWidth = 32;

        private const int ColumnCount = 9;
        private const int NoSort = -1;
        private const double EditWidth = 64;
        private const double CellGap = 20;
        private const double MinColumnWidth = 40;
        private const double MinNameWidth = 110;
        private const double MaxNameWidth = 240;
        private const double MinDescriptionWidth = 240;
        private const double EdgeWidth = 8;

        private readonly Grid _heading;
        private readonly TranslateTransform _headingShift = new TranslateTransform();
        private readonly Border _headingBar;
        private readonly TextBlock[] _headingTexts = new TextBlock[ColumnCount];
        private readonly Avalonia.Controls.Shapes.Path[] _sortMarks = new Avalonia.Controls.Shapes.Path[ColumnCount];
        private readonly StackPanel _sectionsPanel;
        private readonly StackPanel _empty;
        private readonly TextBlock _emptyTitle;
        private readonly TextBlock _emptyText;
        private readonly ScrollViewer _scroll;
        private readonly List<Section> _sections = new List<Section>();
        private readonly double[] _widths = new double[ColumnCount];

        private ChipRegisterRow[] _rows = Array.Empty<ChipRegisterRow>();
        private bool _descriptionBeside = true;
        private int _sortColumn = NoSort;
        private bool _sortDown;

        /// <summary>
        /// Builds an empty table.
        /// </summary>
        public ChipRegisterTable()
        {
            _heading = new Grid { Margin = new Thickness(SideMargin, 0), RenderTransform = _headingShift, HorizontalAlignment = HorizontalAlignment.Left };
            AddHeading(AddressColumn, "Address");
            AddHeading(NameColumn, "Register");
            AddHeading(ValueColumn, ChipNumberText.Caption(octal: false));
            AddHeading(DecimalColumn, "Decimal");
            AddHeading(BinaryColumn, "Binary");
            AddHeading(AccessColumn, "Access");
            AddHeading(DescriptionColumn, "Description");
            ToolTip.SetTip(_headingTexts[AddressColumn], "Address from the start of the chip. A # stands before the number of a register that has no address of its own.");

            _headingBar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Height = 30, ClipToBounds = true, Child = _heading };
            UiParts.Themed(_headingBar, BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(_headingBar, BorderBrushProperty, "BorderBrush");

            _sectionsPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };

            _emptyTitle = UiParts.Text(string.Empty, size: 15, bold: true);
            _emptyTitle.TextWrapping = TextWrapping.Wrap;
            _emptyText = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _emptyText.TextWrapping = TextWrapping.Wrap;
            _empty = new StackPanel { Spacing = 8, Margin = new Thickness(24, 32), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center };
            _empty.Children.Add(_emptyTitle);
            _empty.Children.Add(_emptyText);

            _scroll = new ScrollViewer
            {
                Content = _sectionsPanel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            _scroll.PropertyChanged += OnScrollChanged;

            Grid all = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(_scroll, 1);
            Grid.SetRow(_empty, 1);
            all.Children.Add(_headingBar);
            all.Children.Add(_scroll);
            all.Children.Add(_empty);
            Content = all;
            UiParts.Themed(this, BackgroundProperty, "PanelBackgroundBrush");
        }

        /// <summary>
        /// The rows, in the order the chip names its registers, whatever the table is sorted by.
        /// </summary>
        public ChipRegisterRow[] Rows
        {
            get { return _rows; }
        }

        /// <summary>
        /// The names of the banks that have a heading, from the top. Exposed for tests.
        /// </summary>
        public IReadOnlyList<string> SectionTitles
        {
            get
            {
                List<string> titles = new List<string>();
                for (int i = 0; i < _sections.Count; i++)
                {
                    if (_sections[i].Title != null) titles.Add(_sections[i].Title!);
                }
                return titles;
            }
        }

        /// <summary>
        /// True when the descriptions have a column of their own. Exposed for tests.
        /// </summary>
        public bool DescriptionBeside
        {
            get { return _descriptionBeside; }
        }

        /// <summary>
        /// The scrolled part. Exposed for tests.
        /// </summary>
        public ScrollViewer Scroll
        {
            get { return _scroll; }
        }

        /// <summary>
        /// Shows a text instead of registers.
        /// </summary>
        /// <param name="title">
        /// What it is about.
        /// </param>
        /// <param name="text">
        /// One or two plain sentences.
        /// </param>
        public void ShowEmpty(string title, string text)
        {
            Clear();
            _emptyTitle.Text = title;
            _emptyText.Text = text;
            _empty.IsVisible = true;
            _scroll.IsVisible = false;
            _headingBar.IsVisible = false;
        }

        /// <summary>
        /// Shows the registers of a chip.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="registers">
        /// Its registers, at least one.
        /// </param>
        /// <param name="offsetDigits">
        /// Hex digits of an address.
        /// </param>
        /// <param name="octal">
        /// True on a machine that counts in octal.
        /// </param>
        /// <param name="edit">
        /// Called when the user wants to write a register.
        /// </param>
        public void ShowRegisters(object chip, ChipRegisterDescriptor[] registers, int offsetDigits, bool octal, ChipRegisterRow.EditHandler edit)
        {
            Clear();
            _empty.IsVisible = false;
            _scroll.IsVisible = true;
            _headingBar.IsVisible = true;
            _headingTexts[ValueColumn].Text = ChipNumberText.Caption(octal);

            List<ChipRegisterRow> rows = new List<ChipRegisterRow>(registers.Length);
            Section? section = null;
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor register = registers[i];
                if (section == null || section.Title != register.Bank)
                {
                    section = new Section(register.Bank, register.IsIndirect);
                    _sections.Add(section);
                    _sectionsPanel.Children.Add(section.Root);
                }

                // A multi-channel indirect register (SCC channel A and B) gets one row per channel.
                for (int channel = 0; channel < register.ChannelCount; channel++)
                {
                    ChipRegisterRow row = new ChipRegisterRow(chip, register, channel, offsetDigits, octal, edit);
                    rows.Add(row);
                    section.Add(row);
                }
            }

            for (int i = 0; i < _sections.Count; i++) _sections[i].WriteCount();
            _rows = rows.ToArray();
            FitWidths(octal);
            LayOut();
        }

        /// <summary>
        /// Sorts by a column: the first time from low to high, then from high to low, then back to the order of the chip.
        /// The banks stay apart.
        /// </summary>
        /// <param name="column">
        /// The column.
        /// </param>
        public void SortBy(int column)
        {
            if (_sortColumn != column)
            {
                _sortColumn = column;
                _sortDown = false;
            }
            else if (!_sortDown)
            {
                _sortDown = true;
            }
            else
            {
                _sortColumn = NoSort;
                _sortDown = false;
            }

            for (int i = 0; i < _sections.Count; i++) _sections[i].Order(_sortColumn, _sortDown);
            ShowSortMark();
        }

        /// <summary>
        /// The names of the registers from the top of the table, as they are sorted now. Exposed for tests.
        /// </summary>
        /// <returns>
        /// The names.
        /// </returns>
        public string[] ShownNames()
        {
            List<string> names = new List<string>(_rows.Length);
            for (int s = 0; s < _sections.Count; s++)
            {
                for (int i = 0; i < _sections[s].Shown.Count; i++) names.Add(_sections[s].Shown[i].Name);
            }
            return names.ToArray();
        }

        /// <summary>
        /// Width of a column. Exposed for tests.
        /// </summary>
        /// <param name="column">
        /// The column.
        /// </param>
        /// <returns>
        /// The width.
        /// </returns>
        public double WidthOf(int column) => _widths[column];

        /// <summary>
        /// Makes a column wider or narrower.
        /// </summary>
        /// <param name="column">
        /// The column.
        /// </param>
        /// <param name="change">
        /// How much wider; below zero for narrower.
        /// </param>
        public void Widen(int column, double change)
        {
            _widths[column] = Math.Max(MinColumnWidth, _widths[column] + change);
            LayOut();
        }

        /// <summary>
        /// What may be done with a register, in plain words.
        /// </summary>
        /// <param name="access">
        /// The declared access.
        /// </param>
        /// <returns>
        /// The words for the table.
        /// </returns>
        public static string AccessWords(RegisterAccess access)
        {
            switch (access)
            {
                case RegisterAccess.ReadOnly: return "Read only";
                case RegisterAccess.WriteOnly: return "Write only";
                case RegisterAccess.ReadWrite: return "Read, write";
                case RegisterAccess.ReadHasSideEffects: return "Read changes it";
                default: return "—";
            }
        }

        /// <summary>
        /// A sentence that explains <see cref="AccessWords"/>.
        /// </summary>
        /// <param name="access">
        /// The declared access.
        /// </param>
        /// <returns>
        /// The sentence.
        /// </returns>
        public static string AccessTip(RegisterAccess access)
        {
            switch (access)
            {
                case RegisterAccess.ReadOnly: return "The program can only read this register.";
                case RegisterAccess.WriteOnly: return "The program can only write this register.";
                case RegisterAccess.ReadWrite: return "The program can read and write this register.";
                case RegisterAccess.ReadHasSideEffects: return "The chip changes when the program reads this register. Looking at it here changes nothing.";
                default: return "The description of the chip does not say who may read or write this register.";
            }
        }

        /// <summary>
        /// Gives a grid the column widths of the table.
        /// </summary>
        /// <param name="grid">
        /// The grid of a row or of the heading. It gets column definitions of its own: they belong to one grid only.
        /// </param>
        /// <param name="widths">
        /// The widths.
        /// </param>
        internal static void ApplyWidths(Grid grid, double[] widths)
        {
            if (grid.ColumnDefinitions.Count != widths.Length)
            {
                grid.ColumnDefinitions.Clear();
                for (int i = 0; i < widths.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(widths[i], GridUnitType.Pixel));
                return;
            }
            for (int i = 0; i < widths.Length; i++)
            {
                if (grid.ColumnDefinitions[i].Width.Value != widths[i]) grid.ColumnDefinitions[i].Width = new GridLength(widths[i]);
            }
        }

        private void Clear()
        {
            _sectionsPanel.Children.Clear();
            _sections.Clear();
            _rows = Array.Empty<ChipRegisterRow>();
            _sortColumn = NoSort;
            _sortDown = false;
            _scroll.Offset = default;
            ShowSortMark();
        }

        // Each column as wide as the widest thing it can hold on this chip, whatever the values are now.
        private void FitWidths(bool octal)
        {
            int widest = 1;
            bool editable = false;
            double address = 0;
            double name = MinNameWidth;
            double access = WidthOfText("Access", mono: false) + CellGap;
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rows[i].Register.WidthBytes > widest) widest = _rows[i].Register.WidthBytes;
                editable |= _rows[i].IsEditable;
                address = Math.Max(address, WidthOfText(_rows[i].OffsetText, mono: true));
                name = Math.Max(name, WidthOfText(_rows[i].Name, mono: false) + CellGap);
                access = Math.Max(access, WidthOfText(_rows[i].AccessText, mono: false) + CellGap);
            }

            int bits = widest * 8;
            ulong most = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
            string binary = ChipBitList.GroupedBinary(most, bits, octal);
            int line = binary.IndexOf('\n');
            _widths[ToggleColumn] = ToggleWidth;
            _widths[AddressColumn] = Math.Max(address, WidthOfText("Address", mono: false)) + CellGap;
            _widths[NameColumn] = Math.Min(name, MaxNameWidth);
            _widths[ValueColumn] = Math.Max(WidthOfText(ChipNumberText.Format(most, bits, octal), mono: true), WidthOfText("Octal", mono: false)) + CellGap;
            _widths[DecimalColumn] = Math.Max(WidthOfText(most.ToString(CultureInfo.InvariantCulture), mono: true), WidthOfText("Decimal", mono: false)) + CellGap;
            _widths[BinaryColumn] = WidthOfText(line < 0 ? binary : binary.Substring(0, line), mono: true) + CellGap;
            _widths[AccessColumn] = access;
            _widths[EditColumn] = editable ? EditWidth : 0;
        }

        private static double WidthOfText(string text, bool mono)
        {
            TextBlock block = UiParts.Text(text, mono: mono, bold: true);
            block.Measure(Size.Infinity);
            return Math.Ceiling(block.DesiredSize.Width);
        }

        private void LayOut()
        {
            if (_rows.Length == 0) return;
            double needed = 0;
            for (int i = 0; i < ColumnCount; i++)
            {
                if (i != DescriptionColumn) needed += _widths[i];
            }

            double room = _scroll.Viewport.Width - 2 * SideMargin;
            if (room <= 0) return;
            double left = room - needed;
            _descriptionBeside = left >= MinDescriptionWidth;
            _widths[DescriptionColumn] = Math.Max(0, left);

            // The rows get a width of their own: inside a scroller that can go sideways nothing would wrap.
            _sectionsPanel.Width = Math.Max(room, needed) + 2 * SideMargin;
            _heading.Width = Math.Max(room, needed);
            ApplyWidths(_heading, _widths);
            _headingTexts[DescriptionColumn].Text = _descriptionBeside ? "Description" : string.Empty;
            for (int i = 0; i < _rows.Length; i++) _rows[i].Arrange(_widths, _descriptionBeside, room);
        }

        private void OnScrollChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ScrollViewer.OffsetProperty) _headingShift.X = -_scroll.Offset.X;
            else if (e.Property == ScrollViewer.ViewportProperty) LayOut();
        }

        private void AddHeading(int column, string text)
        {
            TextBlock words = UiParts.Text(text, "SecondaryTextBrush", bold: true);
            _headingTexts[column] = words;
            Avalonia.Controls.Shapes.Path mark = UiParts.Icon(LineIcons.ChevronDown, "AccentBrush");
            mark.IsVisible = false;
            mark.RenderTransformOrigin = RelativePoint.Center;
            _sortMarks[column] = mark;

            StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            content.Children.Add(words);
            content.Children.Add(mark);
            // Clear through, so that the click counts beside the word too.
            Border cell = new Border
            {
                Background = Brushes.Transparent,
                Child = content,
                Focusable = true,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            AutomationProperties.SetName(cell, "Sort by " + text);
            cell.PointerPressed += (s, e) => SortBy(column);
            cell.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Space) return;
                SortBy(column);
                e.Handled = true;
            };
            Grid.SetColumn(cell, column);
            _heading.Children.Add(cell);

            // The description takes what is left, so its width follows from the others.
            if (column == DescriptionColumn) return;
            Thumb edge = new Thumb
            {
                Width = EdgeWidth,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = new Cursor(StandardCursorType.SizeWestEast),
                Template = new Avalonia.Controls.Templates.FuncControlTemplate<Thumb>((t, scope) => EdgeLine()),
            };
            edge.DragDelta += (s, e) => Widen(column, e.Vector.X);
            Grid.SetColumn(edge, column);
            _heading.Children.Add(edge);
        }

        private static Border EdgeLine()
        {
            Border line = new Border { Width = 1, Margin = new Thickness(0, 7), HorizontalAlignment = HorizontalAlignment.Center };
            UiParts.Themed(line, BackgroundProperty, "BorderBrush");
            return new Border { Background = Brushes.Transparent, Child = line };
        }

        private void ShowSortMark()
        {
            for (int i = 0; i < ColumnCount; i++)
            {
                if (_sortMarks[i] == null) continue;
                _sortMarks[i].IsVisible = i == _sortColumn;
                _sortMarks[i].RenderTransform = new RotateTransform(_sortDown ? 0 : 180);
            }
        }

        /// <summary>
        /// One bank of registers with its heading. A chip with one bank has no heading.
        /// </summary>
        private sealed class Section
        {
            private readonly StackPanel _panel = new StackPanel();
            private readonly List<ChipRegisterRow> _all = new List<ChipRegisterRow>();
            private readonly TextBlock? _count;
            private readonly bool _byNumber;

            /// <summary>
            /// Makes an empty section.
            /// </summary>
            /// <param name="title">
            /// Name of the bank, or null for no heading.
            /// </param>
            /// <param name="byNumber">
            /// True when the registers are reached by a number instead of an address.
            /// </param>
            public Section(string? title, bool byNumber)
            {
                Title = title;
                _byNumber = byNumber;
                Root = new StackPanel();
                if (title != null)
                {
                    StackPanel words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                    words.Children.Add(UiParts.Text(title, "AccentBrush", bold: true));
                    _count = UiParts.Text(string.Empty, "SecondaryTextBrush", size: 11);
                    words.Children.Add(_count);
                    Border bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(SideMargin, 8, SideMargin, 6), Child = words };
                    UiParts.Themed(bar, Border.BackgroundProperty, "SectionBackgroundBrush");
                    UiParts.Themed(bar, Border.BorderBrushProperty, "BorderBrush");
                    Root.Children.Add(bar);
                }
                Root.Children.Add(_panel);
            }

            /// <summary>
            /// Name of the bank, or null.
            /// </summary>
            public string? Title { get; }

            /// <summary>
            /// Heading and rows.
            /// </summary>
            public StackPanel Root { get; }

            /// <summary>
            /// The rows as they are sorted now.
            /// </summary>
            public List<ChipRegisterRow> Shown { get; } = new List<ChipRegisterRow>();

            /// <summary>
            /// Adds a row at the end.
            /// </summary>
            /// <param name="row">
            /// The row.
            /// </param>
            public void Add(ChipRegisterRow row)
            {
                _all.Add(row);
                Shown.Add(row);
                _panel.Children.Add(row.Root);
            }

            /// <summary>
            /// Writes the number of registers in the heading.
            /// </summary>
            public void WriteCount()
            {
                if (_count == null) return;
                _count.Text = _all.Count.ToString(CultureInfo.InvariantCulture) + (_all.Count == 1 ? " register" : " registers")
                    + (_byNumber ? ", reached by number and not by address" : string.Empty);
            }

            /// <summary>
            /// Puts the rows in order.
            /// </summary>
            /// <param name="column">
            /// The column to sort by, or <see cref="NoSort"/> for the order of the chip.
            /// </param>
            /// <param name="down">
            /// True for high to low.
            /// </param>
            public void Order(int column, bool down)
            {
                Shown.Clear();
                Shown.AddRange(_all);

                // An insertion sort keeps equal rows in the order of the chip, both ways round.
                for (int i = 1; column != NoSort && i < Shown.Count; i++)
                {
                    ChipRegisterRow moving = Shown[i];
                    int at = i;
                    while (at > 0 && (down ? Compare(moving, Shown[at - 1], column) > 0 : Compare(moving, Shown[at - 1], column) < 0))
                    {
                        Shown[at] = Shown[at - 1];
                        at--;
                    }
                    Shown[at] = moving;
                }

                _panel.Children.Clear();
                for (int i = 0; i < Shown.Count; i++) _panel.Children.Add(Shown[i].Root);
            }

            private static int Compare(ChipRegisterRow a, ChipRegisterRow b, int column)
            {
                switch (column)
                {
                    case AddressColumn: return a.Register.Offset.CompareTo(b.Register.Offset);
                    case NameColumn: return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    case AccessColumn: return string.Compare(a.AccessText, b.AccessText, StringComparison.Ordinal);
                    case DescriptionColumn: return string.Compare(a.Register.Description, b.Register.Description, StringComparison.OrdinalIgnoreCase);
                    default: return a.Value.CompareTo(b.Value);
                }
            }
        }
    }
}
