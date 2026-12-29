//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Raised when the user presses an operator panel key in the strip.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="argument">The value typed for a key that takes one; null otherwise.</param>
    public delegate void OperatorKeyClicked(OperatorKey key, string? argument);

    /// <summary>
    /// Raised when the user asks for the machine's drawn operator panel.
    /// </summary>
    public delegate void OperatorPanelWindowRequested();

    /// <summary>
    /// The standard "Operator panel" strip: one button per key and one lamp per lamp of the
    /// attached machine's operator panel (<see cref="IOperatorPanelMachine"/>). Hidden for a machine
    /// without one, and for a machine whose drawn panel is its main display
    /// (<see cref="OperatorPanels.IsMainDisplay"/>): the Display tab already shows every key and
    /// lamp, and View, Operator Panel brings it to the front (Ronny, 2026-12-02). The machine's
    /// <c>toolbar-panel</c> option (<see cref="ToolbarPanelOption"/>) can turn the strip off, or show
    /// it for such a machine too.
    /// </summary>
    /// <remarks>
    /// <para>The strip only draws and reports clicks (<see cref="KeyClicked"/>); the main window
    /// turns a click into the shared <c>panel.press</c> command, run inside the engine's machine
    /// lock, so a click does exactly what the command does in retrocore-cli or over MCP.</para>
    /// <para>A key that takes an argument (the S/370 REQUEST key takes a console address) opens a
    /// small flyout with a text field, filled from the key's default.</para>
    /// <para>Element kinds the strip does not know yet (lamp rows, switches) are skipped.</para>
    /// </remarks>
    public sealed class OperatorPanelStrip : StackPanel
    {
        /// <summary>Lit lamp colour: a warm incandescent white.</summary>
        // A real lamp, deliberately not themed: lit and unlit must look the same in every theme.
        private static readonly IBrush LitBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xE6, 0x9A));

        /// <summary>Unlit lamp colour.</summary>
        // A dark lamp, deliberately not themed (same reason as LitBrush).
        private static readonly IBrush UnlitBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3D));

        /// <summary>The lamps shown, with their dots, for <see cref="RefreshLamps"/>.</summary>
        private readonly List<LampView> _lamps = new List<LampView>();

        /// <summary>The panel shown now; null when none.</summary>
        private IReadOnlyList<OperatorPanelElement>? _panel;

        /// <summary>The toolbar-panel choice shown now.</summary>
        private string _choice = ToolbarPanelOption.Auto;

        /// <summary>Initializes an empty, hidden strip.</summary>
        public OperatorPanelStrip()
        {
            Orientation = Orientation.Horizontal;
            Spacing = 6;
            VerticalAlignment = VerticalAlignment.Center;
            IsVisible = false;
        }

        /// <summary>Raised when the user presses a key.</summary>
        public event OperatorKeyClicked? KeyClicked;

        /// <summary>Raised when the user clicks the PANEL button (a machine with a drawn panel).</summary>
        public event OperatorPanelWindowRequested? PanelWindowRequested;

        /// <summary>Gets a value indicating whether the strip offers the drawn panel (a PANEL button).</summary>
        public bool OffersDrawnPanel { get; private set; }

        /// <summary>Gets the number of keys shown.</summary>
        public int KeyCount { get; private set; }

        /// <summary>Gets the number of lamps shown.</summary>
        public int LampCount => _lamps.Count;

        /// <summary>Show the panel of a machine, or hide the strip when it has none or its drawn panel is its main display.</summary>
        /// <param name="machine">The attached machine, or null.</param>
        /// <param name="choice">The machine's <c>toolbar-panel</c> choice (<see cref="ToolbarPanelOption"/>).</param>
        public void ShowMachine(object? machine, string choice = ToolbarPanelOption.Auto)
        {
            IReadOnlyList<OperatorPanelElement> panel = OperatorPanels.Of(machine);
            if (ReferenceEquals(panel, _panel) && choice == _choice) return;
            _panel = panel;
            _choice = choice;
            Children.Clear();
            _lamps.Clear();
            KeyCount = 0;
            OffersDrawnPanel = false;
            bool hidden = choice == ToolbarPanelOption.None || (choice != ToolbarPanelOption.Usual && OperatorPanels.IsMainDisplay(machine));
            if (panel.Count == 0 || hidden)
            {
                IsVisible = false;
                return;
            }

            Children.Add(Themed(new Border { Width = 1, Height = 22, Margin = new Thickness(4, 0) }, Border.BackgroundProperty, "BorderBrush"));
            Children.Add(Themed(new TextBlock { Text = "Panel:", VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "SecondaryTextBrush"));

            // A machine with a drawn panel: one PANEL button opens it; the strip keeps the lamps and
            // the keys that have no place on the drawing (a full panel has too many keys for a toolbar).
            OffersDrawnPanel = machine is IOperatorPanelLiveMachine live && live.PanelLayout != null;
            if (OffersDrawnPanel)
            {
                Button open = new Button { Content = "PANEL...", Padding = new Thickness(8, 2) };
                ToolTip.SetTip(open, "Show the machine's operator panel: lamps, keys and switches as drawn on the original.");
                open.Click += (_, _) => RequestPanelWindow();
                Children.Add(open);
            }

            for (int i = 0; i < panel.Count; i++)
            {
                if (panel[i] is OperatorKey key && key.OnStrip)
                {
                    Children.Add(MakeKey(key));
                    KeyCount++;
                }
                else if (panel[i] is OperatorLamp lamp)
                {
                    Children.Add(MakeLamp(lamp, LitBrush));
                }
            }

            IsVisible = KeyCount > 0 || _lamps.Count > 0 || OffersDrawnPanel;
            RefreshLamps();
        }

        /// <summary>
        /// Show the front of a device inside the machine (a drive) in place of a machine's panel: its keys
        /// or its lamps, each lamp in its own colour.
        /// </summary>
        /// <param name="panel">The device's panel.</param>
        /// <param name="lamps">True for the lamps, false for the keys.</param>
        public void ShowDevice(IReadOnlyList<OperatorPanelElement> panel, bool lamps)
        {
            Children.Clear();
            _lamps.Clear();
            KeyCount = 0;
            for (int i = 0; i < panel.Count; i++)
            {
                if (!lamps && panel[i] is OperatorKey key)
                {
                    Children.Add(MakeKey(key));
                    KeyCount++;
                }
                else if (lamps && panel[i] is OperatorLamp lamp)
                {
                    Children.Add(MakeLamp(lamp, OperatorPanelControl.LitLampBrush(lamp.Colour)));
                }
            }
            IsVisible = true;
            RefreshLamps();
        }

        /// <summary>Read every lamp again; call from the window's status timer.</summary>
        public void RefreshLamps()
        {
            for (int i = 0; i < _lamps.Count; i++)
            {
                LampView v = _lamps[i];
                bool lit = v.Lamp.IsLit;
                if (lit == v.Lit && v.Shown) continue;
                v.Lit = lit;
                v.Shown = true;
                v.Dot.Fill = lit ? v.LitFill : UnlitBrush;
            }
        }

        /// <summary>Whether the lamp of a name is lit as drawn now (for tests).</summary>
        /// <param name="name">The lamp's name.</param>
        /// <returns>True when drawn lit; false when unlit or not shown.</returns>
        public bool IsLampDrawnLit(string name)
        {
            for (int i = 0; i < _lamps.Count; i++)
            {
                if (_lamps[i].Lamp.Name == name) return ReferenceEquals(_lamps[i].Dot.Fill, _lamps[i].LitFill);
            }

            return false;
        }

        /// <summary>Press a key as a click on its button does (for tests and keyboard use).</summary>
        /// <param name="key">The key.</param>
        /// <param name="argument">The argument, or null.</param>
        public void Press(OperatorKey key, string? argument)
        {
            OperatorKeyClicked? h = KeyClicked;
            if (h != null) h(key, argument);
        }

        /// <summary>Ask for the drawn panel, as the PANEL button does (for tests).</summary>
        public void RequestPanelWindow()
        {
            OperatorPanelWindowRequested? h = PanelWindowRequested;
            if (h != null) h();
        }

        /// <summary>Make the button for a key.</summary>
        /// <param name="key">The key.</param>
        /// <returns>The button.</returns>
        private Button MakeKey(OperatorKey key)
        {
            Button b = new Button { Content = key.Label, Padding = new Thickness(8, 2), Tag = key };
            ToolTip.SetTip(b, key.Help);
            if (!key.TakesArgument)
            {
                b.Click += (_, _) => Press(key, null);
                return b;
            }

            // A key with an argument: a flyout with the value and a Press button.
            TextBox value = new TextBox { MinWidth = 80, PlaceholderText = key.ArgumentName };
            Button go = new Button { Content = "Press " + key.Label, Padding = new Thickness(8, 2) };
            Flyout flyout = new Flyout
            {
                Content = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        Themed(new TextBlock { Text = key.ArgumentHelp ?? key.ArgumentName ?? string.Empty }, TextBlock.ForegroundProperty, "SecondaryTextBrush"),
                        value,
                        go,
                    },
                },
            };
            flyout.Opening += (_, _) =>
            {
                if (string.IsNullOrEmpty(value.Text) && key.ArgumentDefault != null) value.Text = key.ArgumentDefault();
            };
            go.Click += (_, _) =>
            {
                flyout.Hide();
                Press(key, value.Text);
            };
            b.Flyout = flyout;
            return b;
        }

        /// <summary>Make the dot and label of a lamp.</summary>
        /// <param name="lamp">The lamp.</param>
        /// <param name="lit">The colour it has when lit.</param>
        /// <returns>The control.</returns>
        private StackPanel MakeLamp(OperatorLamp lamp, IBrush lit)
        {
            Ellipse dot = new Ellipse { Width = 12, Height = 12, Fill = UnlitBrush, VerticalAlignment = VerticalAlignment.Center };
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 0, 0, 0) };
            p.Children.Add(dot);
            p.Children.Add(Themed(new TextBlock { Text = lamp.Label, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "PrimaryTextBrush"));
            ToolTip.SetTip(p, lamp.Help);
            _lamps.Add(new LampView(lamp, dot, lit));
            return p;
        }

        /// <summary>
        /// Bind a property to a ThemeManager brush, so it follows a theme change (a brush read once in
        /// code would keep the colour of the theme in use when the strip was built).
        /// </summary>
        /// <typeparam name="T">The control type.</typeparam>
        /// <param name="control">The control.</param>
        /// <param name="property">The brush property.</param>
        /// <param name="key">The ThemeManager brush name.</param>
        /// <returns>The control.</returns>
        private static T Themed<T>(T control, AvaloniaProperty property, string key)
            where T : Control
        {
            control.Bind(property, control.GetResourceObservable(key));
            return control;
        }

        /// <summary>One lamp on the strip.</summary>
        private sealed class LampView
        {
            /// <summary>Initializes a lamp view.</summary>
            /// <param name="lamp">The lamp.</param>
            /// <param name="dot">Its dot.</param>
            /// <param name="litFill">The colour it has when lit.</param>
            public LampView(OperatorLamp lamp, Ellipse dot, IBrush litFill)
            {
                Lamp = lamp;
                Dot = dot;
                LitFill = litFill;
            }

            /// <summary>Gets the lamp.</summary>
            public OperatorLamp Lamp { get; }

            /// <summary>Gets the dot.</summary>
            public Ellipse Dot { get; }

            /// <summary>Gets the colour of the lit lamp.</summary>
            public IBrush LitFill { get; }

            /// <summary>Gets or sets whether it was drawn lit.</summary>
            public bool Lit { get; set; }

            /// <summary>Gets or sets whether it has been drawn once.</summary>
            public bool Shown { get; set; }
        }
    }
}
