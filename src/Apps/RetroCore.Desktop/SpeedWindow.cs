//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Sets how fast the machine runs: a slider from 10 % to 1000 % of its rated clock, and a
    /// full-speed switch with nothing holding the CPU back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The window shows the machine's rated clock (the speed the real hardware ran at) and, while
    /// the slider is dragged, the clock that setting gives. The change takes effect at once. A
    /// line below shows the clock the machine actually reaches, measured by the engine.
    /// </para>
    /// <para>
    /// The slider is not linear: its middle is 100 %, the left half covers 10-100 % and the right
    /// half 100-1000 %, so the common settings near real speed are easy to hit. Values snap to
    /// whole fives.
    /// </para>
    /// <para>
    /// It uses the same engine setting as the <c>machine.speed</c> console command and the
    /// <c>--speed</c> start flag, and saves the choice (keys <c>speed-percent</c> and
    /// <c>full-speed</c> in preferences.txt).
    /// </para>
    /// </remarks>
    public sealed class SpeedWindow : Window
    {
        /// <summary>Slider positions run 0..SliderSteps; the middle is 100 %.</summary>
        private const double SliderSteps = 1000.0;

        private readonly EmulationEngine _engine;
        private readonly Slider _slider;
        private readonly TextBlock _rated;
        private readonly TextBlock _setting;
        private readonly TextBlock _measured;
        private readonly CheckBox _fullSpeed;
        private readonly DispatcherTimer _timer;

        // True while the controls are being set from the engine, so that does not count as a
        // user change.
        private bool _syncing;

        /// <summary>
        /// Builds the window for one engine.
        /// </summary>
        /// <param name="engine">
        /// The engine whose speed the window shows and sets.
        /// </param>
        public SpeedWindow(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));

            Title = "Machine Speed";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            Background = Themes.ThemeBrushes.WindowBackground;

            _rated = new TextBlock { Foreground = Themes.ThemeBrushes.PrimaryText };
            _setting = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.PrimaryText,
                FontSize = 18,
                Margin = new Thickness(0, 8, 0, 0),
            };
            _measured = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText };

            _slider = new Slider
            {
                Minimum = 0,
                Maximum = SliderSteps,
                Margin = new Thickness(0, 4, 0, 0),
            };
            _slider.PropertyChanged += OnSliderPropertyChanged;

            TextBlock scale = new TextBlock
            {
                Text = "10 %                                 100 %                               1000 %",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                FontSize = 11,
            };

            StackPanel presets = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Margin = new Thickness(0, 6, 0, 0),
            };
            int[] presetValues = { 25, 50, 100, 200, 400 };
            for (int i = 0; i < presetValues.Length; i++)
            {
                Button preset = new Button
                {
                    Content = presetValues[i].ToString(CultureInfo.InvariantCulture) + " %",
                    Tag = presetValues[i],
                };
                preset.Click += OnPresetClicked;
                presets.Children.Add(preset);
            }

            _fullSpeed = new CheckBox
            {
                Content = "Full speed - nothing holds the CPU back (sound is not kept in time)",
                Margin = new Thickness(0, 10, 0, 0),
            };
            _fullSpeed.IsCheckedChanged += OnFullSpeedChanged;

            StackPanel root = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 4,
            };
            root.Children.Add(_rated);
            root.Children.Add(_setting);
            root.Children.Add(_slider);
            root.Children.Add(scale);
            root.Children.Add(presets);
            root.Children.Add(_fullSpeed);
            root.Children.Add(_measured);
            Content = root;

            SyncFromEngine();

            // The rated clock changes when another machine starts, the setting when machine.speed
            // is typed, and the measured clock all the time.
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }

        /// <summary>
        /// Turns a slider position into a speed: the middle is 100 %, each half one factor of ten.
        /// </summary>
        /// <param name="position">
        /// The slider position, 0 to 1000.
        /// </param>
        /// <returns>
        /// The speed in percent, snapped to a multiple of five and held in the allowed range.
        /// </returns>
        public static int PercentFromPosition(double position)
        {
            // 10 * 100^(position / 1000): 0 -> 10 %, 500 -> 100 %, 1000 -> 1000 %.
            double percent = 10.0 * Math.Pow(100.0, position / SliderSteps);
            int snapped = (int)(Math.Round(percent / 5.0) * 5.0);
            return MachineBase.ClampSpeedPercent(snapped);
        }

        /// <summary>
        /// Turns a speed into a slider position; the reverse of <see cref="PercentFromPosition"/>.
        /// </summary>
        /// <param name="percent">
        /// The speed in percent.
        /// </param>
        /// <returns>
        /// The slider position, 0 to 1000.
        /// </returns>
        public static double PositionFromPercent(int percent)
        {
            int clamped = MachineBase.ClampSpeedPercent(percent);
            return Math.Log(clamped / 10.0) / Math.Log(100.0) * SliderSteps;
        }

        /// <summary>
        /// Formats a clock in megahertz with three decimals.
        /// </summary>
        /// <param name="hz">
        /// The clock in hertz.
        /// </param>
        /// <returns>
        /// For example <c>1.500 MHz</c>.
        /// </returns>
        public static string FormatMHz(double hz)
        {
            return (hz / 1_000_000.0).ToString("0.000", CultureInfo.InvariantCulture) + " MHz";
        }

        /// <summary>
        /// Stops the timer when the window closes.
        /// </summary>
        /// <param name="e">
        /// Event data.
        /// </param>
        protected override void OnClosed(EventArgs e)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            base.OnClosed(e);
        }

        /// <summary>
        /// Applies a new slider position the moment it moves.
        /// </summary>
        /// <param name="sender">
        /// The slider.
        /// </param>
        /// <param name="e">
        /// The property change.
        /// </param>
        private void OnSliderPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _syncing)
            {
                return;
            }

            SetSpeed(PercentFromPosition(_slider.Value));
        }

        /// <summary>
        /// Applies one of the preset buttons.
        /// </summary>
        /// <param name="sender">
        /// The button; its tag holds the percentage.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnPresetClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int percent)
            {
                SetSpeed(percent);
                SyncFromEngine();
            }
        }

        /// <summary>
        /// Switches full speed on or off.
        /// </summary>
        /// <param name="sender">
        /// The tick box.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnFullSpeedChanged(object? sender, RoutedEventArgs e)
        {
            if (_syncing)
            {
                return;
            }

            bool full = _fullSpeed.IsChecked == true;
            _engine.FullSpeed = full;
            Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
            prefs.FullSpeed = full;
            SavePreferences(prefs);
            SyncFromEngine();
        }

        /// <summary>
        /// Refreshes the readout from the engine.
        /// </summary>
        /// <param name="sender">
        /// The timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnTimerTick(object? sender, EventArgs e)
        {
            SyncFromEngine();
        }

        /// <summary>
        /// Sets the engine's speed and saves it, unless it is already that.
        /// </summary>
        /// <param name="percent">
        /// The speed in percent.
        /// </param>
        private void SetSpeed(int percent)
        {
            if (_engine.SpeedPercent != percent)
            {
                _engine.SpeedPercent = percent;
                Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
                prefs.SpeedPercent = _engine.SpeedPercent;
                SavePreferences(prefs);
            }

            UpdateText();
        }

        /// <summary>
        /// Saves preferences, never under the headless tests.
        /// </summary>
        /// <param name="prefs">
        /// The preferences.
        /// </param>
        private static void SavePreferences(Themes.ThemeManager prefs)
        {
            if (!Hosting.RetroCoreHost.SuppressBackgroundServices)
            {
                prefs.SavePreferences();
            }
        }

        /// <summary>
        /// Sets every control from the engine without counting it as a user change.
        /// </summary>
        private void SyncFromEngine()
        {
            _syncing = true;
            try
            {
                // Only move the slider when the setting changed elsewhere, so a drag in progress
                // is not pulled back to a snapped position.
                if (PercentFromPosition(_slider.Value) != _engine.SpeedPercent)
                {
                    _slider.Value = PositionFromPercent(_engine.SpeedPercent);
                }

                _fullSpeed.IsChecked = _engine.FullSpeed;
                _slider.IsEnabled = !_engine.FullSpeed;
            }
            finally
            {
                _syncing = false;
            }

            UpdateText();
        }

        /// <summary>
        /// Writes the rated clock, the clock the setting gives and the measured clock.
        /// </summary>
        private void UpdateText()
        {
            double rated = _engine.RatedClockHz;
            int percent = _engine.SpeedPercent;
            bool hostSpeed = _engine.CurrentMachine != null && _engine.CurrentMachine.RunsAtHostSpeed;
            _rated.Text = hostSpeed ? "No rated clock: this machine runs as fast as this PC can (its own speed setting)." : rated > 0.0
                ? "Rated clock (the real machine): " + FormatMHz(rated)
                : "No machine running, or it declares no clock.";

            if (_engine.FullSpeed || hostSpeed)
            {
                _setting.Text = "Full speed (as fast as this PC can)";
            }
            else if (rated > 0.0)
            {
                _setting.Text = percent.ToString(CultureInfo.InvariantCulture) + " %  =  " + FormatMHz(rated * percent / 100.0);
            }
            else
            {
                _setting.Text = percent.ToString(CultureInfo.InvariantCulture) + " %";
            }

            double measured = _engine.MeasuredClockHz;
            _measured.Text = hostSpeed
                ? "Running now: " + _engine.CurrentMachine!.HostSpeedMeter.Describe()
                : measured > 0.0
                ? "Running now: " + FormatMHz(measured)
                : "Running now: not measured yet";
        }
    }
}
