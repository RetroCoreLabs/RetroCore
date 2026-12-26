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
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Controllers;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The Joysticks window: the game pads plugged in now, with lamps that light while a button is
    /// held, and the running machine's controller ports with the same settings as the Controllers
    /// section of the machine configuration window (<see cref="ControllerPortsPanel"/>).
    /// </summary>
    /// <remarks>
    /// <para>A thin host: the pad list reads the engine's pad inbox (<see cref="GamepadInbox"/>)
    /// on a timer, and the port settings are the shared panel. A change in the panel is handed to
    /// the host at once (<see cref="SettingsChanged"/>), which saves it and applies it to the
    /// running machine, so the window has no Save button.</para>
    /// <para>Control names, for tests: the pad list rows <c>pad-N-name</c> (N from 1), and the
    /// panel's names (see <see cref="ControllerPortsPanel"/>).</para>
    /// </remarks>
    public sealed class JoystickWindow : Window
    {
        // ── Fields ──

        // Lamp and connection colours below are DELIBERATELY not themed: they model indicator
        // hardware (lit / unlit, plugged / unplugged), not chrome. Recolouring them with the app
        // theme would destroy the thing they communicate.
        private static readonly IBrush LampOnBrush = new SolidColorBrush(Color.FromRgb(0x33, 0xFF, 0x66));

        private static readonly IBrush LampOffBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));

        private readonly GamepadInbox _pads;

        private readonly ControllerPortsPanel _panel;

        private readonly StackPanel _padList = new StackPanel { Spacing = 6 };

        private readonly List<PadRow> _rows = new List<PadRow>();

        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };

        private int _shownVersion = -1;

        // ── Constants ──

        // The buttons the pad list shows a lamp for, and their labels.
        private static readonly GamepadButtons[] s_lampButtons =
        {
            GamepadButtons.DPadUp, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight,
            GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North,
            GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder, GamepadButtons.LeftTrigger, GamepadButtons.RightTrigger,
            GamepadButtons.Back, GamepadButtons.Start,
        };

        private static readonly string[] s_lampLabels =
        {
            "Up", "Dn", "Lf", "Rt", "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start",
        };

        // ── Delegates ──

        /// <summary>
        /// Told that the user changed the controller settings.
        /// </summary>
        /// <param name="controllers">
        /// One entry per controller port shown.
        /// </param>
        /// <param name="keyboardJoystick">
        /// Whether the keyboard joystick is ticked.
        /// </param>
        public delegate void JoystickSettingsChangedHandler(List<ControllerPortSettings> controllers, bool keyboardJoystick);

        // ── Events ──

        /// <summary>
        /// Raised when the user changes a setting in the window.
        /// </summary>
        public event JoystickSettingsChangedHandler? SettingsChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds the window.
        /// </summary>
        /// <param name="pads">
        /// The engine's pad inbox.
        /// </param>
        /// <param name="ports">
        /// The running machine's controller ports.
        /// </param>
        /// <param name="saved">
        /// The machine's saved controller settings, or null.
        /// </param>
        public JoystickWindow(GamepadInbox pads, ControllerPortList ports, IReadOnlyList<ControllerPortSettings>? saved)
        {
            _pads = pads;
            Title = "Joysticks";
            Width = 640;
            Height = 620;
            CanResize = true;

            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
            root.Children.Add(Heading("Game pads plugged in"));
            root.Children.Add(_padList);
            root.Children.Add(Heading("This machine's controller ports"));
            _panel = new ControllerPortsPanel(ports, saved, ports.KeyboardJoystick, pads);
            _panel.SettingsChanged += OnPanelChanged;
            root.Children.Add(_panel);

            Content = new ScrollViewer { Content = root };
            Opened += OnWindowOpened;
            Closed += OnWindowClosed;
            _timer.Tick += OnRefresh;
            RebuildPadList();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the controller settings panel.
        /// </summary>
        public ControllerPortsPanel Panel => _panel;

        // ── Private methods ──

        // A section heading.
        private static TextBlock Heading(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeight.Bold,
                Foreground = Themes.ThemeBrushes.Accent,
            };
        }

        // One lamp.
        private static Border MakeLamp()
        {
            return new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = LampOffBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        // The panel changed: hand the settings to the host.
        private void OnPanelChanged()
        {
            SettingsChanged?.Invoke(_panel.Read(), _panel.KeyboardJoystick);
        }

        private void OnWindowOpened(object? sender, EventArgs e)
        {
            _timer.Start();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _timer.Stop();
        }

        // Draws the pad list again when a pad came or went, then lights the lamps.
        private void OnRefresh(object? sender, EventArgs e)
        {
            if (_pads.Version != _shownVersion)
            {
                RebuildPadList();
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Show(_pads);
            }
        }

        // One row per pad number in use.
        private void RebuildPadList()
        {
            _shownVersion = _pads.Version;
            _padList.Children.Clear();
            _rows.Clear();
            int count = _pads.SlotCount;
            for (int pad = 0; pad < count; pad++)
            {
                if (_pads.NameOf(pad).Length == 0) continue;
                PadRow row = new PadRow(pad);
                row.Show(_pads);
                _rows.Add(row);
                _padList.Children.Add(row.Root);
            }
            if (_rows.Count == 0)
            {
                _padList.Children.Add(new TextBlock
                {
                    Text = "No game pad is plugged in. A pad plugged in later shows here and gets the next free number.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }

        // ── Nested types ──

        // The row of one plugged-in pad: its number and name, its button lamps and its stick.
        private sealed class PadRow
        {
            private readonly int _pad;
            private readonly Border[] _lamps = new Border[s_lampButtons.Length];
            private readonly TextBlock _stick = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 };

            public PadRow(int pad)
            {
                _pad = pad;
                string number = (pad + 1).ToString(CultureInfo.InvariantCulture);
                StackPanel lamps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                for (int i = 0; i < _lamps.Length; i++)
                {
                    _lamps[i] = MakeLamp();
                    lamps.Children.Add(_lamps[i]);
                    lamps.Children.Add(new TextBlock
                    {
                        Text = s_lampLabels[i],
                        FontSize = 10,
                        Foreground = Themes.ThemeBrushes.SecondaryText,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 4, 0),
                    });
                }
                Name = new TextBlock
                {
                    Name = "pad-" + number + "-name",
                    FontWeight = FontWeight.Bold,
                    Foreground = Themes.ThemeBrushes.PrimaryText,
                };
                StackPanel bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                bottom.Children.Add(_stick);
                bottom.Children.Add(lamps);
                Root = new StackPanel { Spacing = 2 };
                Root.Children.Add(Name);
                Root.Children.Add(bottom);
            }

            public StackPanel Root { get; }

            public TextBlock Name { get; }

            // Reads the pad and lights its lamps.
            public void Show(GamepadInbox pads)
            {
                string number = (_pad + 1).ToString(CultureInfo.InvariantCulture);
                Name.Text = "Pad " + number + ": " + pads.NameOf(_pad);
                pads.TryRead(_pad, out GamepadState state);
                for (int i = 0; i < _lamps.Length; i++)
                {
                    _lamps[i].Background = state.AnyDown(s_lampButtons[i]) ? LampOnBrush : LampOffBrush;
                }
                _stick.Text = "Stick X " + state.LeftX.ToString(CultureInfo.InvariantCulture)
                    + "  Y " + state.LeftY.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
