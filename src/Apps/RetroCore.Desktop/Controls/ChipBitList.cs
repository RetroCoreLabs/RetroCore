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
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Chips;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The bits of one register, one line each: which bits, what they hold, their name and what they mean.
    /// </summary>
    /// <remarks>
    /// The lines are made once. A new value only changes texts and colours, so the list never jumps while the machine runs.
    /// The highest bit is on top, which is the order in which the binary value beside the register is read.
    /// </remarks>
    public sealed class ChipBitList : Border
    {
        private const double MarkSize = 8;

        private readonly BitLine[] _lines;
        private readonly bool _octal;

        /// <summary>
        /// Builds the list for the bits that <paramref name="bitsEnum"/> names.
        /// </summary>
        /// <param name="bitsEnum">
        /// The enum that names the bits.
        /// </param>
        /// <param name="octal">
        /// True to write a field of several bits in octal.
        /// </param>
        public ChipBitList(Type bitsEnum, bool octal)
        {
            _octal = octal;
            ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(0, bitsEnum);
            SortHighestFirst(bits);

            Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,*"), ColumnSpacing = 12, RowSpacing = 4 };
            _lines = new BitLine[bits.Length];
            for (int i = 0; i < bits.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                _lines[i] = AddLine(grid, i, bits[i]);
            }

            Child = grid;
            CornerRadius = new CornerRadius(6);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(12, 8);
            UiParts.Themed(this, BackgroundProperty, "SectionBackgroundBrush");
            UiParts.Themed(this, BorderBrushProperty, "BorderBrush");
        }

        /// <summary>
        /// How many lines there are. Exposed for tests.
        /// </summary>
        public int LineCount
        {
            get { return _lines.Length; }
        }

        /// <summary>
        /// The bits, the value and the name on one line, as they are shown. Exposed for tests.
        /// </summary>
        /// <param name="line">
        /// Line number from the top.
        /// </param>
        /// <returns>
        /// The three texts with a space between.
        /// </returns>
        public string LineText(int line)
        {
            BitLine l = _lines[line];
            return l.Bits.Text + " " + l.Value.Text + " " + l.Name.Text;
        }

        /// <summary>
        /// Shows the bits of <paramref name="value"/>, with the ones that differ from <paramref name="baseline"/> marked.
        /// </summary>
        /// <param name="value">
        /// What the register holds.
        /// </param>
        /// <param name="baseline">
        /// What it held when the change tracking began.
        /// </param>
        public void Show(ulong value, ulong baseline)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                BitLine line = _lines[i];
                ulong field = (value & line.Mask) >> line.Shift;
                bool set = field != 0;
                line.Value.Text = FieldText(field);
                line.Value.FontWeight = set ? FontWeight.Bold : FontWeight.Normal;
                line.Name.FontWeight = set ? FontWeight.SemiBold : FontWeight.Normal;
                if (line.IsSet != set)
                {
                    line.IsSet = set;
                    string text = set ? "PrimaryTextBrush" : "SecondaryTextBrush";
                    UiParts.Themed(line.Value, TextBlock.ForegroundProperty, text);
                    UiParts.Themed(line.Name, TextBlock.ForegroundProperty, text);
                    UiParts.Themed(line.Mark, Shape.FillProperty, set ? "AccentBrush" : "SectionBackgroundBrush");
                    UiParts.Themed(line.Mark, Shape.StrokeProperty, set ? "AccentBrush" : "SecondaryTextBrush");
                }
                line.ChangedBack.IsVisible = ((value ^ baseline) & line.Mask) != 0;
            }
        }

        /// <summary>
        /// Shows that nobody knows what the bits hold: the register has not been read, or the chip gives no answer.
        /// </summary>
        public void ShowNotKnown()
        {
            Show(0, 0);
            for (int i = 0; i < _lines.Length; i++) _lines[i].Value.Text = "—";
        }

        private BitLine AddLine(Grid grid, int row, ChipBitDecode bit)
        {
            BitLine line = new BitLine(bit.Mask);

            // Under the texts, so that a bit that has changed is seen without a jump in the line.
            Grid.SetRow(line.ChangedBack, row);
            Grid.SetColumn(line.ChangedBack, 0);
            Grid.SetColumnSpan(line.ChangedBack, 4);
            grid.Children.Add(line.ChangedBack);

            line.Bits.Text = BitsText(bit.Mask, _octal);
            Place(grid, line.Bits, row, 0);
            Place(grid, line.Mark, row, 1);
            // Room for the highest value, so that the names stand still when a value grows.
            TextBlock widest = UiParts.Text(FieldText(bit.Mask >> line.Shift), mono: true, bold: true);
            widest.Measure(Size.Infinity);
            line.Value.MinWidth = Math.Ceiling(widest.DesiredSize.Width);
            Place(grid, line.Value, row, 2);
            line.Name.Text = bit.Name;
            Place(grid, line.Name, row, 3);
            TextBlock description = UiParts.Text(bit.Description, "SecondaryTextBrush");
            description.TextTrimming = TextTrimming.None;
            description.TextWrapping = TextWrapping.Wrap;
            Place(grid, description, row, 4);
            return line;
        }

        private string FieldText(ulong field)
        {
            return field < 8 ? field.ToString(CultureInfo.InvariantCulture) : ChipNumberText.FormatMask(field, _octal);
        }

        private static void Place(Grid grid, Control control, int row, int column)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            control.VerticalAlignment = VerticalAlignment.Top;
            // The dot, and the letters of the two fonts, are put on one line.
            if (control is Ellipse) control.Margin = new Thickness(0, 5, 0, 0);
            else if (control is TextBlock text && ReferenceEquals(text.FontFamily, UiParts.MonoFont)) control.Margin = new Thickness(0, 2, 0, 0);
            grid.Children.Add(control);
        }

        /// <summary>
        /// The bits of a mask as a data sheet writes them: "7" for one bit, "6–4" for bits side by side.
        /// </summary>
        /// <param name="mask">
        /// The mask.
        /// </param>
        /// <param name="octal">
        /// True to write a mask with gaps in octal.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        internal static string BitsText(ulong mask, bool octal)
        {
            int low = System.Numerics.BitOperations.TrailingZeroCount(mask);
            int high = System.Numerics.BitOperations.Log2(mask);
            if (low == high) return low.ToString(CultureInfo.InvariantCulture);
            bool sideBySide = System.Numerics.BitOperations.PopCount(mask) == high - low + 1;
            return sideBySide
                ? high.ToString(CultureInfo.InvariantCulture) + "–" + low.ToString(CultureInfo.InvariantCulture)
                : ChipNumberText.FormatMask(mask, octal);
        }

        // An insertion sort: the lists are short, and bits with the same top bit keep their order.
        private static void SortHighestFirst(ChipBitDecode[] bits)
        {
            for (int i = 1; i < bits.Length; i++)
            {
                ChipBitDecode moving = bits[i];
                int at = i;
                while (at > 0 && System.Numerics.BitOperations.Log2(bits[at - 1].Mask) < System.Numerics.BitOperations.Log2(moving.Mask))
                {
                    bits[at] = bits[at - 1];
                    at--;
                }
                bits[at] = moving;
            }
        }

        /// <summary>
        /// The parts of one line that follow the value.
        /// </summary>
        private sealed class BitLine
        {
            /// <summary>
            /// Makes the parts of a line, shown as clear until the first value.
            /// </summary>
            /// <param name="mask">
            /// The bits of the line.
            /// </param>
            public BitLine(ulong mask)
            {
                Mask = mask;
                Shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
                Bits = UiParts.Text(string.Empty, "SecondaryTextBrush", mono: true);
                Value = UiParts.Text("—", "SecondaryTextBrush", mono: true);
                Name = UiParts.Text(string.Empty, "SecondaryTextBrush");
                Mark = new Ellipse { Width = MarkSize, Height = MarkSize, StrokeThickness = 1 };
                UiParts.Themed(Mark, Shape.FillProperty, "SectionBackgroundBrush");
                UiParts.Themed(Mark, Shape.StrokeProperty, "SecondaryTextBrush");
                ChangedBack = ChangedMark();
            }

            /// <summary>
            /// The bits of the line in the register.
            /// </summary>
            public ulong Mask { get; }

            /// <summary>
            /// Number of the lowest bit.
            /// </summary>
            public int Shift { get; }

            /// <summary>
            /// Which bits.
            /// </summary>
            public TextBlock Bits { get; }

            /// <summary>
            /// What they hold.
            /// </summary>
            public TextBlock Value { get; }

            /// <summary>
            /// Their name.
            /// </summary>
            public TextBlock Name { get; }

            /// <summary>
            /// A dot that is filled while a bit is set.
            /// </summary>
            public Ellipse Mark { get; }

            /// <summary>
            /// The colour behind a line that has changed.
            /// </summary>
            public Border ChangedBack { get; }

            /// <summary>
            /// What <see cref="Mark"/> shows now.
            /// </summary>
            public bool IsSet { get; set; }
        }

        /// <summary>
        /// The mark behind a value that has changed: the theme's warning strip colours, which stand out from the text in every theme.
        /// </summary>
        /// <returns>
        /// The mark, hidden.
        /// </returns>
        internal static Border ChangedMark()
        {
            Border mark = new Border
            {
                IsVisible = false,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(-6, -2),
            };
            UiParts.Themed(mark, BackgroundProperty, "UiWarningBackgroundBrush");
            UiParts.Themed(mark, BorderBrushProperty, "UiWarningBrush");
            return mark;
        }

        /// <summary>
        /// Writes a value in binary with its bits in groups and the zeros paler than the ones, so that the set bits stand out.
        /// </summary>
        /// <param name="target">
        /// The text to fill.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="bits">
        /// How many bits; 32 bits take two lines.
        /// </param>
        /// <param name="octal">
        /// True for groups of three, false for groups of four.
        /// </param>
        internal static void WriteBinary(TextBlock target, ulong value, int bits, bool octal)
        {
            InlineCollection inlines = new InlineCollection();
            string text = GroupedBinary(value, bits, octal);
            int start = 0;
            while (start < text.Length)
            {
                bool ones = text[start] == '1';
                int end = start + 1;
                while (end < text.Length && (text[end] == '1' == ones || text[end] == ' ' || text[end] == '\n')) end++;
                Run run = new Run(text.Substring(start, end - start));
                UiParts.Themed(run, TextElement.ForegroundProperty, ones ? "PrimaryTextBrush" : "SecondaryTextBrush");
                inlines.Add(run);
                start = end;
            }
            target.Inlines = inlines;
        }

        /// <summary>
        /// A value in binary with a space between the groups, and a new line after each 16 bits.
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="bits">
        /// How many bits.
        /// </param>
        /// <param name="octal">
        /// True for groups of three bits, false for groups of four.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public static string GroupedBinary(ulong value, int bits, bool octal)
        {
            int group = octal ? 3 : 4;
            System.Text.StringBuilder text = new System.Text.StringBuilder(bits * 2);
            for (int bit = bits - 1; bit >= 0; bit--)
            {
                text.Append(((value >> bit) & 1) != 0 ? '1' : '0');
                if (bit == 0) break;
                if (!octal && bit % 16 == 0) text.Append('\n');
                else if (octal && bits > 16 && bit == bits / 2 / group * group) text.Append('\n');
                else if (bit % group == 0) text.Append(' ');
            }
            return text.ToString();
        }
    }
}
