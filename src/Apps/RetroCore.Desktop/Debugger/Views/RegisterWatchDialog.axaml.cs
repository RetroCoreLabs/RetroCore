using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// The visual register-watchpoint builder (AVALONIA_PORT_SPEC.md §2.4). Builds a
    /// <c>reg:NAME condition</c> data-breakpoint string with a live preview. Returns the string via
    /// <c>ShowDialog&lt;string?&gt;</c> (null on cancel).
    /// </summary>
    public partial class RegisterWatchDialog : Window
    {
        private ComboBox _regCombo = null!;
        private RadioButton _valueRadio = null!;
        private RadioButton _bitRadio = null!;
        private StackPanel _valuePanel = null!;
        private StackPanel _bitPanel = null!;
        private ComboBox _opCombo = null!;
        private TextBox _valueBox = null!;
        private TextBox _maskBox = null!;
        private NumericUpDown _bitBox = null!;
        private RadioButton _risesRadio = null!;
        private RadioButton _fallsRadio = null!;
        private TextBlock _previewText = null!;

        /// <summary>Designer / XAML constructor.</summary>
        public RegisterWatchDialog()
        {
            AvaloniaXamlLoader.Load(this);
            Bind();
        }

        /// <summary>
        /// Creates the dialog populated with the live register names.
        /// </summary>
        /// <param name="registerNames">
        /// The names to offer in the register dropdown.
        /// </param>
        public RegisterWatchDialog(IEnumerable<string> registerNames)
            : this()
        {
            List<string> names = new List<string>(registerNames);
            _regCombo.ItemsSource = names;
            if (names.Count > 0)
            {
                _regCombo.SelectedIndex = 0;
            }

            UpdateUi();
        }

        private void Bind()
        {
            _regCombo = this.FindControl<ComboBox>("RegCombo")!;
            _valueRadio = this.FindControl<RadioButton>("ValueRadio")!;
            _bitRadio = this.FindControl<RadioButton>("BitRadio")!;
            _valuePanel = this.FindControl<StackPanel>("ValuePanel")!;
            _bitPanel = this.FindControl<StackPanel>("BitPanel")!;
            _opCombo = this.FindControl<ComboBox>("OpCombo")!;
            _valueBox = this.FindControl<TextBox>("ValueBox")!;
            _maskBox = this.FindControl<TextBox>("MaskBox")!;
            _bitBox = this.FindControl<NumericUpDown>("BitBox")!;
            _risesRadio = this.FindControl<RadioButton>("RisesRadio")!;
            _fallsRadio = this.FindControl<RadioButton>("FallsRadio")!;
            _previewText = this.FindControl<TextBlock>("PreviewText")!;

            RadioButton anyRadio = this.FindControl<RadioButton>("AnyRadio")!;
            RadioButton changedRadio = this.FindControl<RadioButton>("ChangedRadio")!;

            anyRadio.IsCheckedChanged += OnChanged;
            _valueRadio.IsCheckedChanged += OnChanged;
            _bitRadio.IsCheckedChanged += OnChanged;
            _opCombo.SelectionChanged += OnChanged;
            _valueBox.TextChanged += OnChanged;
            _maskBox.TextChanged += OnChanged;
            _bitBox.ValueChanged += OnChanged;
            _risesRadio.IsCheckedChanged += OnChanged;
            _fallsRadio.IsCheckedChanged += OnChanged;
            changedRadio.IsCheckedChanged += OnChanged;
            _regCombo.SelectionChanged += OnChanged;

            this.FindControl<Button>("OkButton")!.Click += OnOk;
            this.FindControl<Button>("CancelButton")!.Click += OnCancel;
        }

        private void OnChanged(object? sender, RoutedEventArgs e)
        {
            UpdateUi();
        }

        private void OnChanged(object? sender, SelectionChangedEventArgs e)
        {
            UpdateUi();
        }

        private void OnChanged(object? sender, TextChangedEventArgs e)
        {
            UpdateUi();
        }

        private void OnChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        {
            UpdateUi();
        }

        private void UpdateUi()
        {
            _valuePanel.IsVisible = _valueRadio.IsChecked == true;
            _bitPanel.IsVisible = _bitRadio.IsChecked == true;
            _previewText.Text = Build();
        }

        /// <summary>Builds the <c>reg:NAME condition</c> string from the current selections.</summary>
        /// <returns>The watch string.</returns>
        private string Build()
        {
            string reg = _regCombo.SelectedItem as string ?? "?";
            string condition = string.Empty;

            if (_valueRadio.IsChecked == true)
            {
                string op = (_opCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "==";
                string value = _valueBox.Text ?? string.Empty;
                string mask = _maskBox.Text ?? string.Empty;
                condition = (string.IsNullOrWhiteSpace(mask) ? string.Empty : "& " + mask.Trim() + " ") + op + " " + value.Trim();
            }
            else if (_bitRadio.IsChecked == true)
            {
                int bit = (int)(_bitBox.Value ?? 0);
                string sub = _risesRadio.IsChecked == true ? "-> 1" : (_fallsRadio.IsChecked == true ? "-> 0" : "changed");
                condition = "bit " + bit + " " + sub;
            }

            return string.IsNullOrEmpty(condition) ? "reg:" + reg : "reg:" + reg + " " + condition;
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            Close(Build());
        }

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Close(null);
        }
    }
}
