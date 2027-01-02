//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Chips;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// One register line in the table of the Chip Inspector, with its live value cells and an expandable bit decode.
    /// </summary>
    public sealed class ChipRegisterRow
    {
        private readonly bool _octal;
        private readonly Grid _grid;
        private readonly TextBlock _description;
        private readonly TextBlock _reason;
        private readonly Border _changedBack;
        private readonly ChipBitList? _bits;
        private readonly Button? _toggle;

        private ulong _baseline;
        private bool _hasBaseline;
        private bool _known = true;
        private bool _shown;

        /// <summary>
        /// Builds the row and its controls.
        /// </summary>
        /// <param name="chip">
        /// The chip the register belongs to.
        /// </param>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="channel">
        /// Channel for indirect registers, else 0.
        /// </param>
        /// <param name="offsetDigits">
        /// Hex digits to pad the offset to.
        /// </param>
        /// <param name="octal">
        /// True on a machine that counts in octal.
        /// </param>
        /// <param name="edit">
        /// Called with this row when the user wants to write the register.
        /// </param>
        public ChipRegisterRow(object chip, ChipRegisterDescriptor register, int channel, int offsetDigits, bool octal, EditHandler edit)
        {
            _octal = octal;
            Register = register;
            Channel = channel;

            // A register reached through a pointer has a number, not an address: the # says so.
            OffsetText = register.IsIndirect
                ? "#" + ChipNumberText.Format((ulong)register.Index, register.Index > 0xFF ? 16 : 8, octal)
                : ChipNumberText.Format(register.Offset, offsetDigits * 4, octal);
            // The channel by the name the chip gives it (channel A, port B), else by its number.
            Name = register.Name + (register.ChannelCount > 1 ? " " + register.ChannelLabel(channel) : string.Empty);
            DisplayName = Name + (register.Bank != null ? "  [" + register.Bank + "]" : string.Empty);

            _grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), MinHeight = 24 };

            TextBlock offset = UiParts.Text(OffsetText, "SecondaryTextBrush", mono: true);
            Put(offset, ChipRegisterTable.AddressColumn);

            TextBlock name = UiParts.Text(Name, bold: true);
            name.Margin = new Thickness(0, 0, 12, 0);
            ToolTip.SetTip(name, DisplayName);
            Put(name, ChipRegisterTable.NameColumn);

            _changedBack = ChipBitList.ChangedMark();
            _changedBack.Margin = new Thickness(-6, 0, 6, 0);
            _changedBack.VerticalAlignment = VerticalAlignment.Center;
            // 32 bits take two lines of binary.
            _changedBack.Height = register.WidthBytes > 2 ? 40 : 24;
            Grid.SetColumnSpan(_changedBack, 3);
            Put(_changedBack, ChipRegisterTable.ValueColumn);

            Hex = UiParts.Text(string.Empty, mono: true);
            Put(Hex, ChipRegisterTable.ValueColumn);
            Dec = UiParts.Text(string.Empty, mono: true);
            Put(Dec, ChipRegisterTable.DecimalColumn);
            Binary = UiParts.Text(string.Empty, mono: true);
            Binary.TextTrimming = TextTrimming.None;
            Put(Binary, ChipRegisterTable.BinaryColumn);

            _reason = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _reason.IsVisible = false;
            Grid.SetColumnSpan(_reason, 2);
            Put(_reason, ChipRegisterTable.DecimalColumn);

            AccessText = ChipRegisterTable.AccessWords(register.Access);
            TextBlock access = UiParts.Text(AccessText, "SecondaryTextBrush");
            ToolTip.SetTip(access, ChipRegisterTable.AccessTip(register.Access));
            Put(access, ChipRegisterTable.AccessColumn);

            _description = UiParts.Text(register.Description, "SecondaryTextBrush");
            _description.TextTrimming = TextTrimming.None;
            _description.TextWrapping = TextWrapping.Wrap;
            _description.Margin = new Thickness(0, 2, 12, 2);
            _description.IsVisible = register.Description.Length > 0;
            Put(_description, ChipRegisterTable.DescriptionColumn);

            if (register.IsWritable && ChipRegisterInspection.CanAccessByOffset(chip))
            {
                Button button = new Button
                {
                    Content = "Edit…",
                    MinWidth = 0,
                    Padding = new Thickness(8, 1),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetName(button, "Edit " + Name);
                ToolTip.SetTip(button, "Write a new value to " + Name);
                // Quiet until the pointer is on it: a table has one in every row.
                button.Background = Brushes.Transparent;
                UiParts.Themed(button, Button.ForegroundProperty, "SecondaryTextBrush");
                UiParts.Themed(button, Button.BorderBrushProperty, "BorderBrush");
                button.BorderThickness = new Thickness(1);
                button.Click += (s, e) => edit(this);
                IsEditable = true;
                Put(button, ChipRegisterTable.EditColumn);
            }

            StackPanel stack = new StackPanel();
            stack.Children.Add(_grid);

            Root = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(ChipRegisterTable.SideMargin, 4), Child = stack };
            UiParts.Themed(Root, Border.BorderBrushProperty, "BorderBrush");

            if (register.BitsEnum != null && register.IsReadable)
            {
                _toggle = UiParts.IconOnlyButton(LineIcons.ChevronRight, "Show the bits of " + Name);
                _toggle.VerticalAlignment = VerticalAlignment.Center;
                _toggle.HorizontalAlignment = HorizontalAlignment.Left;
                _toggle.Click += (s, e) => ShowBits(!BitsShown);
                Put(_toggle, ChipRegisterTable.ToggleColumn);

                _bits = new ChipBitList(register.BitsEnum, octal) { IsVisible = false, Margin = new Thickness(ChipRegisterTable.ToggleWidth, 4, 0, 4) };
                stack.Children.Add(_bits);

                // The whole line opens the bits, not only the small arrow. A background makes the empty parts take the click.
                _grid.Background = Brushes.Transparent;
                _grid.Cursor = new Cursor(StandardCursorType.Hand);
                _grid.PointerPressed += OnLinePressed;
            }

            if (!register.IsReadable)
            {
                Hex.Text = "—";
                UiParts.Themed(Hex, TextBlock.ForegroundProperty, "SecondaryTextBrush");
                ToolTip.SetTip(Hex, "The chip gives no way to read this register back.");
            }
        }

        /// <summary>
        /// Asks for the editor of a register.
        /// </summary>
        /// <param name="row">
        /// The row of the register.
        /// </param>
        public delegate void EditHandler(ChipRegisterRow row);

        /// <summary>
        /// The whole row control.
        /// </summary>
        public Border Root { get; }

        /// <summary>
        /// The register.
        /// </summary>
        public ChipRegisterDescriptor Register { get; }

        /// <summary>
        /// Channel this row shows.
        /// </summary>
        public int Channel { get; }

        /// <summary>
        /// Offset column text.
        /// </summary>
        public string OffsetText { get; }

        /// <summary>
        /// Name of the register, with the channel when there are several.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Name with channel and bank when relevant.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// Access column text.
        /// </summary>
        public string AccessText { get; }

        /// <summary>
        /// True when the row has an edit button.
        /// </summary>
        public bool IsEditable { get; }

        /// <summary>
        /// Hex value cell.
        /// </summary>
        public TextBlock Hex { get; }

        /// <summary>
        /// Decimal value cell.
        /// </summary>
        public TextBlock Dec { get; }

        /// <summary>
        /// Binary value cell.
        /// </summary>
        public TextBlock Binary { get; }

        /// <summary>
        /// The value in binary without spaces, or empty when there is none.
        /// </summary>
        public string BinaryText
        {
            get
            {
                return Register.IsReadable && IsKnown
                    ? Convert.ToString((long)Value, 2).PadLeft(Register.WidthBytes * 8, '0')
                    : string.Empty;
            }
        }

        /// <summary>
        /// False until the first value is read, and while the chip cannot say what the register holds.
        /// </summary>
        public bool IsKnown
        {
            get { return _known && _shown; }
        }

        /// <summary>
        /// True while the value differs from the one the tracking began with.
        /// </summary>
        public bool IsChanged
        {
            get { return _known && _hasBaseline && Value != _baseline; }
        }

        /// <summary>
        /// True while the bits are open.
        /// </summary>
        public bool BitsShown
        {
            get { return _bits != null && _bits.IsVisible; }
        }

        /// <summary>
        /// The bit lines, or null for a register whose bits have no names. Exposed for tests.
        /// </summary>
        public ChipBitList? Bits
        {
            get { return _bits; }
        }

        /// <summary>
        /// Last value read.
        /// </summary>
        public ulong Value { get; private set; }

        /// <summary>
        /// Shows <paramref name="value"/>, freshly read, highlighting it when it differs from the baseline.
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        public void Apply(ulong value)
        {
            if (!Register.IsReadable)
            {
                Value = value;
                return;
            }

            // Most registers hold still: leave their texts alone.
            bool newValue = !_shown || !_known || value != Value;
            Value = value;
            if (newValue)
            {
                if (!_known)
                {
                    _known = true;
                    _reason.IsVisible = false;
                    UiParts.Themed(Hex, TextBlock.ForegroundProperty, "PrimaryTextBrush");
                }
                _shown = true;
                if (!_hasBaseline)
                {
                    // The first value there is. Until now the chip or the machine gave no answer.
                    _baseline = value;
                    _hasBaseline = true;
                }
                int bits = Register.WidthBytes * 8;
                Hex.Text = ChipNumberText.Format(value, bits, _octal);
                Dec.Text = value.ToString(CultureInfo.InvariantCulture);
                ChipBitList.WriteBinary(Binary, value, bits, _octal);
            }

            ShowChange();
        }

        /// <summary>
        /// Shows that the chip cannot say what the register holds right now, with its reason beside it.
        /// </summary>
        /// <param name="reason">
        /// Why there is no value.
        /// </param>
        public void ApplyNotKnown(string reason)
        {
            if (!_known && _reason.Text == reason) return;
            _known = false;
            Value = 0;
            Hex.Text = "not known";
            UiParts.Themed(Hex, TextBlock.ForegroundProperty, "SecondaryTextBrush");
            Hex.FontWeight = FontWeight.Normal;
            Dec.Text = string.Empty;
            Binary.Inlines?.Clear();
            Binary.Text = string.Empty;
            _changedBack.IsVisible = false;
            _bits?.ShowNotKnown();
            _reason.Text = reason;
            _reason.IsVisible = true;
            ToolTip.SetTip(Hex, reason);
            ToolTip.SetTip(_reason, reason);
        }

        /// <summary>
        /// Takes the current value as the baseline for change highlighting.
        /// </summary>
        public void ResetBaseline()
        {
            if (!_known || !_shown) return;
            _baseline = Value;
            _hasBaseline = true;
            ShowChange();
        }

        /// <summary>
        /// Shows or hides the bit decode under the row. Does nothing for a register whose bits have no names.
        /// </summary>
        /// <param name="show">
        /// True to show it.
        /// </param>
        public void ShowBits(bool show)
        {
            if (_bits == null || _toggle == null) return;
            _bits.IsVisible = show;
            _toggle.Content = UiParts.Icon(show ? LineIcons.ChevronDown : LineIcons.ChevronRight);
            string words = (show ? "Hide the bits of " : "Show the bits of ") + Name;
            AutomationProperties.SetName(_toggle, words);
            ToolTip.SetTip(_toggle, words);
            ShowChange();
        }

        /// <summary>
        /// Gives the row the column widths of the table.
        /// </summary>
        /// <param name="widths">
        /// Width of each column; the description column takes what is left.
        /// </param>
        /// <param name="descriptionBeside">
        /// True when there is room for the description in a column of its own, false to put it under the register.
        /// </param>
        /// <param name="room">
        /// The width that is seen. The description and the bits stay inside it, also when the columns do not.
        /// </param>
        public void Arrange(double[] widths, bool descriptionBeside, double room)
        {
            _description.MaxWidth = descriptionBeside ? double.PositiveInfinity
                : Math.Max(100, room - widths[ChipRegisterTable.ToggleColumn] - widths[ChipRegisterTable.AddressColumn]);
            _description.HorizontalAlignment = HorizontalAlignment.Left;
            if (_bits != null)
            {
                _bits.Width = Math.Max(100, room - ChipRegisterTable.ToggleWidth);
                _bits.HorizontalAlignment = HorizontalAlignment.Left;
            }
            ChipRegisterTable.ApplyWidths(_grid, widths);
            Grid.SetRow(_description, descriptionBeside ? 0 : 1);
            Grid.SetColumn(_description, descriptionBeside ? ChipRegisterTable.DescriptionColumn : ChipRegisterTable.NameColumn);
            Grid.SetColumnSpan(_description, descriptionBeside ? 1 : ChipRegisterTable.EditColumn - ChipRegisterTable.NameColumn + 1);
        }

        private void ShowChange()
        {
            bool changed = IsChanged;
            if (changed != _changedBack.IsVisible)
            {
                _changedBack.IsVisible = changed;
                FontWeight weight = changed ? FontWeight.Bold : FontWeight.Normal;
                Hex.FontWeight = weight;
                Dec.FontWeight = weight;
            }
            string? tip = changed ? "Changed. It was " + ChipNumberText.Format(_baseline, Register.WidthBytes * 8, _octal) + "." : null;
            if (_known && !Equals(ToolTip.GetTip(Hex), tip)) ToolTip.SetTip(Hex, tip);

            if (_bits != null && _bits.IsVisible && IsKnown) _bits.Show(Value, _hasBaseline ? _baseline : Value);
        }

        private void OnLinePressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(_grid).Properties.IsLeftButtonPressed) return;
            ShowBits(!BitsShown);
            e.Handled = true;
        }

        private void Put(Control control, int column)
        {
            Grid.SetColumn(control, column);
            _grid.Children.Add(control);
        }
    }
}
