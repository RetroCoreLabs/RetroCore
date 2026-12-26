//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The sound-mixer window: a persisted master volume/mute, a per-chip strip for every sound
    /// chip (volume, pan, mute), and a live audio-statistics panel.
    /// </summary>
    /// <remarks>
    /// The master volume/mute drive the host audio pump and are persisted by the host (via
    /// <see cref="AudioChangedHandler"/>). The per-chip controls write the chip's
    /// <see cref="SoundChipState"/> live (runtime only). The statistics come from the machine's
    /// <see cref="SoundMixer"/> (which implements <see cref="IAudioStatistics"/>) and refresh on a
    /// timer. When the machine has no mixer the chip strip + stats show "no sound chips".
    /// </remarks>
    public sealed class AudioWindow : Window
    {
        /// <summary>
        /// Raised whenever the master volume or mute state changes.
        /// </summary>
        /// <param name="volume">
        /// The master volume in the range 0..1.
        /// </param>
        /// <param name="muted">
        /// Whether output is muted.
        /// </param>
        public delegate void AudioChangedHandler(double volume, bool muted);

        /// <summary>Dim label colour.</summary>
        private static IBrush DimBrush => Themes.ThemeBrushes.SecondaryText;

        /// <summary>Accent (header / value) colour.</summary>
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;

        /// <summary>The master-change sink supplied by the host.</summary>
        private readonly AudioChangedHandler _onChanged;

        /// <summary>The current machine's mixer, or <c>null</c> when it has no audio.</summary>
        private readonly SoundMixer? _mixer;

        /// <summary>Stats refresh timer (~10 Hz).</summary>
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };

        /// <summary>The master volume slider (0..1).</summary>
        private readonly Slider _master;

        /// <summary>The master mute checkbox.</summary>
        private readonly CheckBox _mute;

        /// <summary>Master percentage readout.</summary>
        private readonly TextBlock _masterReadout;

        /// <summary>Live statistic value labels.</summary>
        private readonly TextBlock _peak = MakeValue();
        private readonly TextBlock _rms = MakeValue();
        private readonly TextBlock _buffer = MakeValue();
        private readonly TextBlock _sync = MakeValue();
        private readonly TextBlock _underruns = MakeValue();

        /// <summary>Segmented VU bars for peak + RMS level.</summary>
        private readonly VuMeter _peakMeter = new VuMeter();
        private readonly VuMeter _rmsMeter = new VuMeter();

        /// <summary>
        /// One oscilloscope per chip card: the shared scope that samples and triggers, and the control that draws it.
        /// </summary>
        private readonly List<WaveformScope> _scopes = new List<WaveformScope>();
        private readonly List<WaveformControl> _scopeViews = new List<WaveformControl>();

        /// <summary>Suppresses callbacks while controls are seeded.</summary>
        private bool _loading;

        /// <summary>
        /// Builds the mixer window.
        /// </summary>
        /// <param name="volume">
        /// The initial master volume in the range 0..1.
        /// </param>
        /// <param name="muted">
        /// The initial master mute state.
        /// </param>
        /// <param name="onChanged">
        /// Callback invoked on every master change (the host applies + persists it).
        /// </param>
        /// <param name="mixer">
        /// The current machine's mixer, or <c>null</c> when the machine has no audio.
        /// </param>
        public AudioWindow(double volume, bool muted, AudioChangedHandler onChanged, SoundMixer? mixer)
        {
            _onChanged = onChanged;
            _mixer = mixer;

            Title = "Sound Mixer";
            Width = 460;
            Height = 520;
            CanResize = true;

            _loading = true;

            // ── Master strip ──
            _master = new Slider
            {
                Minimum = 0.0,
                Maximum = 1.0,
                Value = Clamp01(volume),
                TickFrequency = 0.05,
                Width = 260,
            };
            _master.PropertyChanged += OnMasterPropertyChanged;

            _mute = new CheckBox { Content = "Mute all", IsChecked = muted };
            _mute.IsCheckedChanged += OnMasterMuteChanged;

            _masterReadout = MakeValue();

            StackPanel masterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            masterRow.Children.Add(new TextBlock { Text = "Master", Foreground = AccentBrush, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Width = 56 });
            masterRow.Children.Add(_master);
            masterRow.Children.Add(_masterReadout);
            masterRow.Children.Add(_mute);

            // ── Per-chip strips ──
            StackPanel chips = new StackPanel { Spacing = 8 };
            int chipCount = _mixer != null ? _mixer.ChipCount : 0;
            if (_mixer == null || chipCount == 0)
            {
                chips.Children.Add(new TextBlock { Text = "No sound chips on this machine.", Foreground = DimBrush });
            }
            else
            {
                IReadOnlyList<ISoundChip> list = _mixer.GetChips();
                for (int i = 0; i < list.Count; i++)
                {
                    chips.Children.Add(BuildChipCard(list[i]));
                }
            }

            // ── Statistics panel ──
            Border stats = BuildStatsPanel();

            // ── Layout ──
            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 12 };
            root.Children.Add(masterRow);
            root.Children.Add(new TextBlock
            {
                Text = chipCount == 1 ? "1 sound chip" : chipCount + " sound chips",
                Foreground = DimBrush,
            });
            root.Children.Add(new ScrollViewer { Content = chips, Height = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(stats);

            Content = root;

            UpdateMasterReadout();
            _loading = false;

            _timer.Tick += OnRefreshStats;
            Opened += OnWindowOpened;
            Closed += OnWindowClosed;
        }

        /// <summary>
        /// Builds a per-chip strip (name, volume, pan, mute) bound to the chip's sound state.
        /// </summary>
        /// <param name="chip">
        /// The sound chip to control.
        /// </param>
        /// <returns>
        /// The assembled card control.
        /// </returns>
        private Control BuildChipCard(ISoundChip chip)
        {
            SoundChipState state = chip.SoundState;

            StackPanel card = new StackPanel { Spacing = 5 };

            // Name + mute.
            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(new TextBlock
            {
                Text = chip.GetType().Name,
                Foreground = AccentBrush,
                FontWeight = FontWeight.Bold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            CheckBox mute = new CheckBox { Content = "Mute", IsChecked = state.Muted, Tag = chip };
            mute.IsCheckedChanged += OnChipMuteChanged;
            header.Children.Add(mute);
            card.Children.Add(header);

            // Volume.
            Slider volume = new Slider { Minimum = 0.0, Maximum = 1.0, Value = Clamp01(state.Volume), TickFrequency = 0.05, Width = 240, Tag = chip };
            volume.PropertyChanged += OnChipVolumeChanged;
            card.Children.Add(LabelledRow("Volume", volume));

            // Pan (-1 left .. +1 right).
            Slider pan = new Slider { Minimum = -1.0, Maximum = 1.0, Value = state.Pan, TickFrequency = 0.25, Width = 240, Tag = chip };
            pan.PropertyChanged += OnChipPanChanged;
            card.Children.Add(LabelledRow("Pan", pan));

            // Oscilloscope: the chip's most recent samples, trigger-aligned by the shared scope so a
            // steady tone sits still. Refreshed with the statistics.
            if (_mixer != null)
            {
                WaveformScope scope = new WaveformScope(_mixer, chip, WaveformScope.DefaultDisplayPoints);
                WaveformControl view = new WaveformControl();
                _scopes.Add(scope);
                _scopeViews.Add(view);
                card.Children.Add(view);
            }

            Border chipCard = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Child = card };
            // Themed card fill so the chip strip follows the app theme variant (Dark/Light/Amber).
            chipCard.Bind(Avalonia.Controls.Border.BackgroundProperty, chipCard.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return chipCard;
        }

        /// <summary>
        /// Builds the live statistics panel.
        /// </summary>
        /// <returns>
        /// The stats panel control.
        /// </returns>
        private Border BuildStatsPanel()
        {
            StackPanel panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new TextBlock { Text = "Audio statistics", Foreground = AccentBrush, FontWeight = FontWeight.Bold });
            panel.Children.Add(MeterRow("Peak", _peakMeter, _peak));
            panel.Children.Add(MeterRow("RMS", _rmsMeter, _rms));
            panel.Children.Add(StatRow("Buffer", _buffer));
            panel.Children.Add(StatRow("Sync quality", _sync));
            panel.Children.Add(StatRow("Underruns", _underruns));
            Border statsCard = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Child = panel };
            // Themed card fill so the stats panel follows the app theme variant (Dark/Light/Amber).
            statsCard.Bind(Avalonia.Controls.Border.BackgroundProperty, statsCard.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return statsCard;
        }

        /// <summary>
        /// Builds a "label: control" row.
        /// </summary>
        /// <param name="label">
        /// The row label.
        /// </param>
        /// <param name="control">
        /// The control to place after the label.
        /// </param>
        /// <returns>
        /// The row panel.
        /// </returns>
        private static Control LabelledRow(string label, Control control)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 56 });
            row.Children.Add(control);
            return row;
        }

        /// <summary>
        /// Builds a "name: value" statistics row.
        /// </summary>
        /// <param name="label">
        /// The statistic name.
        /// </param>
        /// <param name="value">
        /// The value label (updated on the timer).
        /// </param>
        /// <returns>
        /// The row panel.
        /// </returns>
        private static Control StatRow(string label, TextBlock value)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = label, Foreground = DimBrush, Width = 110 });
            row.Children.Add(value);
            return row;
        }

        /// <summary>
        /// Builds a "name: VU bar value" row for a level statistic.
        /// </summary>
        /// <param name="label">
        /// The statistic name.
        /// </param>
        /// <param name="meter">
        /// The VU meter bar.
        /// </param>
        /// <param name="value">
        /// The numeric value label shown after the bar.
        /// </param>
        /// <returns>
        /// The row panel.
        /// </returns>
        private static Control MeterRow(string label, VuMeter meter, TextBlock value)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = label, Foreground = DimBrush, Width = 44, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(meter);
            row.Children.Add(value);
            return row;
        }

        /// <summary>
        /// Creates a monospace value label.
        /// </summary>
        /// <returns>
        /// The label.
        /// </returns>
        private static TextBlock MakeValue()
        {
            return new TextBlock { Text = "—", FontFamily = UiParts.MonoFont, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>
        /// Clamps a value to 0..1.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// The clamped value.
        /// </returns>
        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        }

        /// <summary>
        /// Forwards master slider changes to the host.
        /// </summary>
        /// <param name="sender">
        /// The slider.
        /// </param>
        /// <param name="e">
        /// Property-change data.
        /// </param>
        private void OnMasterPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == RangeBase.ValueProperty)
            {
                UpdateMasterReadout();
                NotifyMaster();
            }
        }

        /// <summary>
        /// Forwards master mute changes to the host.
        /// </summary>
        /// <param name="sender">
        /// The mute checkbox.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnMasterMuteChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            NotifyMaster();
        }

        /// <summary>
        /// Applies a per-chip volume change to the chip's sound state.
        /// </summary>
        /// <param name="sender">
        /// The volume slider (its <c>Tag</c> is the chip).
        /// </param>
        /// <param name="e">
        /// Property-change data.
        /// </param>
        private void OnChipVolumeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == RangeBase.ValueProperty && sender is Slider s && s.Tag is ISoundChip chip)
            {
                chip.SoundState.Volume = (float)s.Value;
            }
        }

        /// <summary>
        /// Applies a per-chip pan change to the chip's sound state.
        /// </summary>
        /// <param name="sender">
        /// The pan slider (its <c>Tag</c> is the chip).
        /// </param>
        /// <param name="e">
        /// Property-change data.
        /// </param>
        private void OnChipPanChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == RangeBase.ValueProperty && sender is Slider s && s.Tag is ISoundChip chip)
            {
                chip.SoundState.Pan = (float)s.Value;
            }
        }

        /// <summary>
        /// Applies a per-chip mute change to the chip's sound state.
        /// </summary>
        /// <param name="sender">
        /// The mute checkbox (its <c>Tag</c> is the chip).
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnChipMuteChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (sender is CheckBox c && c.Tag is ISoundChip chip)
            {
                chip.SoundState.Muted = c.IsChecked ?? false;
            }
        }

        /// <summary>
        /// Updates the master percentage readout.
        /// </summary>
        private void UpdateMasterReadout()
        {
            _masterReadout.Text = ((int)Math.Round(_master.Value * 100.0)).ToString() + "%";
        }

        /// <summary>
        /// Reports the master volume + mute to the host (unless still seeding).
        /// </summary>
        private void NotifyMaster()
        {
            if (!_loading)
            {
                _onChanged(_master.Value, _mute.IsChecked ?? false);
            }
        }

        /// <summary>
        /// Starts the stats timer when shown.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnWindowOpened(object? sender, EventArgs e)
        {
            if (_mixer != null)
            {
                _timer.Start();
            }
        }

        /// <summary>
        /// Stops the stats timer when closed.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _timer.Stop();
        }

        /// <summary>
        /// Refreshes the live statistics from the mixer.
        /// </summary>
        /// <param name="sender">
        /// The timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnRefreshStats(object? sender, EventArgs e)
        {
            if (_mixer == null)
            {
                return;
            }

            IAudioStatistics stats = _mixer;
            _peakMeter.SetLevel(stats.PeakLevel);
            _rmsMeter.SetLevel(stats.RmsLevel);
            _peak.Text = stats.PeakLevel.ToString("0.00");
            _rms.Text = stats.RmsLevel.ToString("0.00");

            int cap = stats.BufferCapacity;
            int used = stats.BufferedSamples;
            int pct = cap > 0 ? (int)Math.Round(100.0 * used / cap) : 0;
            _buffer.Text = used + " / " + cap + " (" + pct + "%)";

            _sync.Text = ((int)Math.Round(stats.SyncQuality * 100.0)).ToString() + "%";
            _underruns.Text = stats.UnderrunCount.ToString();

            for (int i = 0; i < _scopes.Count; i++)
            {
                WaveformScope scope = _scopes[i];
                scope.Capture();
                _scopeViews[i].Update(scope.Points, scope.IsSilent);
            }
        }

        /// <summary>
        /// Refreshes the statistics and every oscilloscope now, as the timer would. Exposed for tests.
        /// </summary>
        public void RefreshNow()
        {
            OnRefreshStats(this, EventArgs.Empty);
        }

        /// <summary>
        /// Number of oscilloscope traces, one per chip card. Exposed for tests.
        /// </summary>
        public int ScopeCount
        {
            get { return _scopeViews.Count; }
        }

        /// <summary>
        /// The trace control for a chip card. Exposed for tests.
        /// </summary>
        /// <param name="index">
        /// Card index.
        /// </param>
        /// <returns>
        /// The control.
        /// </returns>
        public WaveformControl ScopeView(int index)
        {
            return _scopeViews[index];
        }
    }
}
