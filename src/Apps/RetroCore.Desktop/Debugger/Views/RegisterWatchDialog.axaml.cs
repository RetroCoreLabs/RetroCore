using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;

using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// The visual register-watchpoint builder (AVALONIA_PORT_SPEC.md §2.4). Builds a
    /// <c>reg:NAME condition</c> data-breakpoint string with a live preview, and sets that breakpoint. It closes
    /// when the debugger has taken it.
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
        private Button _okButton = null!;
        private DapSession? _session;
        private BreakpointItem? _old;

        /// <summary>Designer / XAML constructor.</summary>
        public RegisterWatchDialog()
        {
            AvaloniaXamlLoader.Load(this);
            Bind();
        }

        /// <summary>
        /// Creates the dialog for the registers of the session's processor.
        /// </summary>
        /// <param name="session">
        /// Names the registers and sets the breakpoint.
        /// </param>
        /// <param name="old">
        /// The breakpoint to change, or null for a new one.
        /// </param>
        public RegisterWatchDialog(DapSession session, BreakpointItem? old)
            : this()
        {
            _session = session;
            _old = old;
            List<string> names = new List<string>(session.Registers.Count);
            string register = old == null ? string.Empty : (old.Listed?.DataBreakpoint?.DataId ?? string.Empty).Replace(DataBreakpoint.RegisterPrefix, string.Empty);
            int selected = 0;
            for (int i = 0; i < session.Registers.Count; i++)
            {
                names.Add(session.Registers[i].Name);
                if (string.Equals(session.Registers[i].Name, register, StringComparison.OrdinalIgnoreCase)) selected = i;
            }

            _regCombo.ItemsSource = names;
            if (names.Count > 0)
            {
                _regCombo.SelectedIndex = selected;
            }

            if (old != null) ShowCondition(old.Condition);
            UpdateUi();
            AskProcessor();
        }

        /// <summary>Gets the strip that says what is wrong.</summary>
        public ErrorStrip Problem => this.FindControl<ErrorStrip>("ProblemStrip")!;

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

            _okButton = this.FindControl<Button>("OkButton")!;
            _okButton.Click += OnOk;
            _regCombo.SelectionChanged += (_, _) => AskProcessor();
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
            string condition = Condition();
            _previewText.Text = Register() + (condition.Length == 0 ? " changes" : " " + condition);
        }

        // Not every processor can stop on every register: the debugger says which before anything is set.
        private void AskProcessor()
        {
            if (_session == null) return;
            string register = Register();
            if (register.Length == 0)
            {
                Refuse("No registers are known. Connect to a machine first.");
                return;
            }
            _session.CanWatchRegister(register, problem =>
            {
                // Another one may have been chosen before the answer came.
                if (register != Register()) return;
                if (problem.Length != 0) Refuse(problem);
                else
                {
                    Problem.Clear();
                    _okButton.IsEnabled = true;
                }
            });
        }

        private void Refuse(string problem)
        {
            Problem.Show(problem);
            _okButton.IsEnabled = false;
        }

        private string Register() => _regCombo.SelectedItem as string ?? string.Empty;

        /// <summary>Builds the condition from the current selections.</summary>
        /// <returns>The condition; empty for any change.</returns>
        private string Condition()
        {
            if (_valueRadio.IsChecked == true)
            {
                string op = (_opCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "==";
                string value = _valueBox.Text ?? string.Empty;
                string mask = _maskBox.Text ?? string.Empty;
                return (string.IsNullOrWhiteSpace(mask) ? string.Empty : "& " + mask.Trim() + " ") + op + " " + value.Trim();
            }

            if (_bitRadio.IsChecked == true)
            {
                int bit = (int)(_bitBox.Value ?? 0);
                string sub = _risesRadio.IsChecked == true ? "-> 1" : (_fallsRadio.IsChecked == true ? "-> 0" : "changed");
                return "bit " + bit + " " + sub;
            }

            return string.Empty;
        }

        // The other way round, for a breakpoint that is changed.
        private void ShowCondition(string condition)
        {
            string[] words = condition.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return;
            if (words[0] == "bit" && words.Length >= 3 && int.TryParse(words[1], out int bit))
            {
                _bitRadio.IsChecked = true;
                _bitBox.Value = bit;
                _risesRadio.IsChecked = words[words.Length - 1] == "1";
                _fallsRadio.IsChecked = words[words.Length - 1] == "0";
                this.FindControl<RadioButton>("ChangedRadio")!.IsChecked = words[2] == "changed";
                return;
            }

            int next = 0;
            if (words[0] == "&" && words.Length >= 4)
            {
                _maskBox.Text = words[1];
                next = 2;
            }

            if (words.Length < next + 2) return;
            _valueRadio.IsChecked = true;
            _valueBox.Text = words[next + 1];
            for (int i = 0; i < _opCombo.ItemCount; i++)
            {
                if ((_opCombo.Items[i] as ComboBoxItem)?.Content as string == words[next]) _opCombo.SelectedIndex = i;
            }
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (_session == null)
            {
                Close();
                return;
            }

            if (_valueRadio.IsChecked == true && string.IsNullOrWhiteSpace(_valueBox.Text))
            {
                Problem.Show("Say which value.");
                return;
            }

            BreakpointWish wish = new BreakpointWish
            {
                Kind = BreakpointKind.Data,
                Place = DataBreakpoint.RegisterPrefix + Register(),
                Condition = Condition(),
                Access = DapDataAccessType.Write,
                Replaces = _old,
            };
            _okButton.IsEnabled = false;
            _session.SetBreakpoint(wish, problem =>
            {
                _okButton.IsEnabled = true;
                if (problem.Length == 0) Close();
                else Problem.Show(problem);
            });
        }

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
