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
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Chips;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Edits one chip register bit by bit: a hex box, a binary box, and a check box per
    /// bit named from the register's <see cref="ChipRegisterBitsAttribute"/> enum when it has one.
    /// </summary>
    /// <remarks>
    /// <para>Ported from the register bit-edit dialog in the old <c>Emulated.UI.Avalon</c> front
    /// end. The dialog only edits a value; the caller writes it to the chip, under the emulation
    /// lock, when <see cref="Window.ShowDialog{TResult}"/> returns true.</para>
    /// <para>The three views of the value (hex, binary, check boxes) are kept in step by one
    /// <see cref="ApplyValue"/> that writes all of them while a guard flag stops their change
    /// handlers from writing back.</para>
    /// </remarks>
    public sealed class ChipRegisterEditWindow : Window
    {
        /// <summary>
        /// Height at which the list of bits starts to scroll.
        /// </summary>
        private const double MaxBitPanelHeight = 420;

        private readonly ChipRegisterDescriptor _register;
        private readonly bool _octal;
        private readonly TextBox _hexBox;
        private readonly TextBox _binaryBox;
        private readonly List<CheckBox> _bitBoxes = new List<CheckBox>();
        private readonly TextBlock _error;

        private ulong _value;
        private bool _applying;

        /// <summary>
        /// Builds the dialog for <paramref name="register"/> of <paramref name="chipName"/>, starting at <paramref name="currentValue"/>.
        /// </summary>
        /// <param name="chipName">
        /// Chip name for the title.
        /// </param>
        /// <param name="register">
        /// The register being edited.
        /// </param>
        /// <param name="currentValue">
        /// Its current value.
        /// </param>
        /// <param name="octal">
        /// True on a machine whose numbers are octal: the first box then shows and takes octal instead of hex.
        /// </param>
        public ChipRegisterEditWindow(string chipName, ChipRegisterDescriptor register, ulong currentValue, bool octal = false)
        {
            _octal = octal;
            _register = register ?? throw new ArgumentNullException(nameof(register));
            _value = currentValue;

            Title = "Edit " + chipName + "." + register.Name;
            Width = 520;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;

            StackPanel root = new StackPanel { Margin = new Thickness(14), Spacing = 10 };

            root.Children.Add(new TextBlock
            {
                Text = register.Name,
                FontSize = 16,
                FontWeight = FontWeight.Bold,
                Foreground = Themes.ThemeBrushes.Accent,
            });
            root.Children.Add(UiParts.MonoCaption("Offset " + ChipNumberText.Format(register.Offset, 8, octal)
                + "   Access " + register.Access));
            if (register.Description.Length > 0)
            {
                root.Children.Add(new TextBlock
                {
                    Text = register.Description,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Themes.ThemeBrushes.PrimaryText,
                });
            }

            Grid values = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,120,Auto,*"),
                ColumnSpacing = 8,
            };
            TextBlock hexCaption = UiParts.MonoCaption(ChipNumberText.Caption(octal));
            Grid.SetColumn(hexCaption, 0);
            values.Children.Add(hexCaption);
            _hexBox = new TextBox { FontFamily = UiParts.MonoFont };
            Grid.SetColumn(_hexBox, 1);
            values.Children.Add(_hexBox);
            TextBlock binCaption = UiParts.MonoCaption("Binary");
            Grid.SetColumn(binCaption, 2);
            values.Children.Add(binCaption);
            _binaryBox = new TextBox { FontFamily = UiParts.MonoFont };
            Grid.SetColumn(_binaryBox, 3);
            values.Children.Add(_binaryBox);
            root.Children.Add(values);

            _error = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.Error,
                IsVisible = false,
                TextWrapping = TextWrapping.Wrap,
            };
            root.Children.Add(_error);

            root.Children.Add(BuildBitPanel());

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };
            Button ok = new Button { Content = "Write", IsDefault = true, MinWidth = 80 };
            ok.Click += (s, e) => Close(true);
            Button cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            cancel.Click += (s, e) => Close(false);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);

            Content = root;

            _hexBox.TextChanged += OnHexChanged;
            _binaryBox.TextChanged += OnBinaryChanged;
            ApplyValue(_value);
        }

        /// <summary>
        /// The edited value. Valid when the dialog closed with true.
        /// </summary>
        public ulong Value
        {
            get { return _value; }
        }

        /// <summary>
        /// A value or a mask with all the digits the register's width needs, in hex or octal.
        /// </summary>
        /// <param name="value">
        /// The number.
        /// </param>
        /// <returns>
        /// The text, with its prefix.
        /// </returns>
        private string FullWidth(ulong value) => ChipNumberText.Format(value, _register.WidthBytes * 8, _octal);

        /// <summary>
        /// What a value of the register's width is called in an error text.
        /// </summary>
        private string WidthText
        {
            get
            {
                return _register.WidthBytes == 1 ? "byte" : (_register.WidthBytes * 8).ToString(CultureInfo.InvariantCulture) + "-bit value";
            }
        }

        /// <summary>
        /// The check boxes: one per named bit when the register has a bit enum, otherwise every bit
        /// of the register, highest first. A multi-bit field is shown as a read-out, since a check box cannot hold it.
        /// </summary>
        /// <returns>
        /// The panel.
        /// </returns>
        private Control BuildBitPanel()
        {
            StackPanel panel = new StackPanel { Spacing = 2 };

            if (_register.BitsEnum != null)
            {
                ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(0, _register.BitsEnum);
                for (int i = bits.Length - 1; i >= 0; i--)
                {
                    ChipBitDecode bit = bits[i];
                    if (bit.BitIndex >= 0)
                    {
                        panel.Children.Add(MakeBitBox(bit.BitIndex, bit.Name + (bit.Description.Length > 0 ? " — " + bit.Description : string.Empty)));
                    }
                    else
                    {
                        // A field wider than one bit: show its mask and name, edited through the hex box.
                        panel.Children.Add(UiParts.MonoCaption("mask " + FullWidth(bit.Mask)
                            + "  " + bit.Name + (bit.Description.Length > 0 ? " — " + bit.Description : string.Empty)));
                    }
                }
            }
            else
            {
                for (int bit = _register.WidthBytes * 8 - 1; bit >= 0; bit--)
                {
                    panel.Children.Add(MakeBitBox(bit, string.Empty));
                }
            }

            return new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 8),
                // A 32-bit register has too many lines for a small screen.
                Child = new ScrollViewer { MaxHeight = MaxBitPanelHeight, Content = panel },
            };
        }

        /// <summary>
        /// One check box bound to one bit.
        /// </summary>
        /// <param name="bitIndex">
        /// The bit number.
        /// </param>
        /// <param name="label">
        /// Text after the bit number; may be empty.
        /// </param>
        /// <returns>
        /// The check box, also recorded for <see cref="ApplyValue"/>.
        /// </returns>
        private CheckBox MakeBitBox(int bitIndex, string label)
        {
            CheckBox box = new CheckBox
            {
                Content = "Bit " + bitIndex.ToString(CultureInfo.InvariantCulture) + (label.Length > 0 ? ": " + label : string.Empty),
                Tag = bitIndex,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };
            box.IsCheckedChanged += OnBitChanged;
            _bitBoxes.Add(box);
            return box;
        }

        /// <summary>
        /// Sets <paramref name="value"/> and refreshes every view of it.
        /// </summary>
        /// <param name="value">
        /// The new value.
        /// </param>
        private void ApplyValue(ulong value)
        {
            _value = value;
            _applying = true;
            try
            {
                _hexBox.Text = FullWidth(value);
                _binaryBox.Text = Convert.ToString((long)value, 2).PadLeft(_register.WidthBytes * 8, '0');
                for (int i = 0; i < _bitBoxes.Count; i++)
                {
                    int bit = (int)_bitBoxes[i].Tag!;
                    _bitBoxes[i].IsChecked = ((value >> bit) & 1) == 1;
                }

                _error.IsVisible = false;
            }
            finally
            {
                _applying = false;
            }
        }

        /// <summary>
        /// A bit was ticked or cleared.
        /// </summary>
        /// <param name="sender">
        /// The check box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnBitChanged(object? sender, RoutedEventArgs e)
        {
            if (_applying) return;
            if (!(sender is CheckBox box) || !(box.Tag is int bit)) return;

            ulong next = box.IsChecked == true
                ? _value | (1UL << bit)
                : _value & ~(1UL << bit);
            ApplyValue(next);
        }

        /// <summary>
        /// The hex box was edited.
        /// </summary>
        /// <param name="sender">
        /// The text box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnHexChanged(object? sender, TextChangedEventArgs e)
        {
            if (_applying) return;
            string text = (_hexBox.Text ?? string.Empty).Trim();
            // A bare number in the box's own number system is the natural thing to type here, so accept it without a prefix.
            if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("$", StringComparison.Ordinal)
                && !text.StartsWith("0o", StringComparison.OrdinalIgnoreCase))
            {
                text = (_octal ? "0o" : "0x") + text;
            }

            if (ChipRegisterInspection.TryParseNumber(text, out ulong parsed) && ChipRegisterInspection.FitsIn(_register, parsed))
            {
                ApplyValueFromBox(parsed, _hexBox);
            }
            else
            {
                ShowError("Not a " + WidthText + (_octal ? " in octal: " : " in hex: ") + (_hexBox.Text ?? string.Empty));
            }
        }

        /// <summary>
        /// The binary box was edited.
        /// </summary>
        /// <param name="sender">
        /// The text box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnBinaryChanged(object? sender, TextChangedEventArgs e)
        {
            if (_applying) return;
            string text = (_binaryBox.Text ?? string.Empty).Trim();
            if (ChipRegisterInspection.TryParseNumber("0b" + text, out ulong parsed) && ChipRegisterInspection.FitsIn(_register, parsed))
            {
                ApplyValueFromBox(parsed, _binaryBox);
            }
            else
            {
                ShowError("Not a " + WidthText + " in binary: " + (_binaryBox.Text ?? string.Empty));
            }
        }

        /// <summary>
        /// Applies <paramref name="value"/>, typed into <paramref name="source"/>, without rewriting that box, so the caret stays where
        /// the user left it.
        /// </summary>
        /// <param name="value">
        /// The parsed value.
        /// </param>
        /// <param name="source">
        /// The box being typed in.
        /// </param>
        private void ApplyValueFromBox(ulong value, TextBox source)
        {
            string keep = source.Text ?? string.Empty;
            ApplyValue(value);
            _applying = true;
            try
            {
                source.Text = keep;
            }
            finally
            {
                _applying = false;
            }
        }

        /// <summary>
        /// Shows a parse problem under the value boxes.
        /// </summary>
        /// <param name="message">
        /// What is wrong.
        /// </param>
        private void ShowError(string message)
        {
            _error.Text = message;
            _error.IsVisible = true;
        }
    }
}
