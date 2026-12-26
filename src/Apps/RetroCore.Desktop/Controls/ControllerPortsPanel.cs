//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Controllers section of the machine configuration window (and the body of the
    /// Joysticks window): for every joystick, paddle or other controller port of the machine,
    /// where its input comes from, what moves its stick, which pad button is which fire button
    /// and which keys the keyboard joystick uses, and the same settings as <c>.ini</c> lines.
    /// </summary>
    /// <remarks>
    /// <para>Only Avalonia controls live here. Every dropdown holds the <c>.ini</c> word of its
    /// choice, and <see cref="Read"/> reads the settings back through
    /// <see cref="ControllerPortSettings.TryParse"/>, the same code the
    /// <c>machine.controller.setup</c> command uses, so the window and the command cannot mean
    /// different things.</para>
    /// <para>The ports shown are the ones the machine has now (on the PC/AT, the two joysticks of
    /// a game port card only while the card is fitted). The host keeps the saved settings of a
    /// port that is not shown (<see cref="ControllerPortSettings.Merge"/>) and gives them back when
    /// the port comes (<see cref="ControllerSettingsKeeper"/>).</para>
    /// <para>Control names, for tests and automation, with PORT the port id: the title
    /// <c>controller-PORT-title</c>, the source dropdown <c>controller-PORT-source</c>, the
    /// directions dropdown <c>controller-PORT-directions</c>, the fire button dropdowns
    /// <c>controller-PORT-fireN</c> (N from 1), the key set dropdown <c>controller-PORT-keys</c>,
    /// the custom key dropdowns <c>controller-PORT-custom-N</c> (N from 0: up, down, left, right,
    /// then the fire buttons), the keyboard switch tick box <c>controller-keyboard</c>, the text
    /// shown for a machine without ports <c>controller-none</c>, and the <c>.ini</c> lines
    /// <c>controller-ini-line</c>.</para>
    /// </remarks>
    public sealed class ControllerPortsPanel : StackPanel
    {
        // ── Fields ──

        private readonly List<PortEditor> _editors = new List<PortEditor>();

        private readonly CheckBox? _keyboard;

        private readonly SelectableTextBlock _iniLine = new SelectableTextBlock
        {
            Name = "controller-ini-line",
            FontFamily = UiParts.MonoFont,
            TextWrapping = TextWrapping.Wrap,
        };

        // ── Constants ──

        /// <summary>
        /// The pad numbers the source dropdown always offers, so a pad that is not plugged in yet
        /// can be picked.
        /// </summary>
        public const int OfferedPads = 4;

        // The names of the custom keys, in the order of ControllerPortSettings.CustomKeys.
        private static readonly string[] s_customNames = { "Up", "Down", "Left", "Right" };

        // ── Delegates ──

        /// <summary>
        /// Told that the user changed a setting in the panel.
        /// </summary>
        public delegate void ControllerPanelChangedHandler();

        // ── Events ──

        /// <summary>
        /// Raised when the user changes a setting.
        /// </summary>
        public event ControllerPanelChangedHandler? SettingsChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds the section for a machine's controller ports.
        /// </summary>
        /// <param name="machine">
        /// The machine's controller ports.
        /// </param>
        /// <param name="saved">
        /// The saved settings, or null when none were saved; a port without saved settings shows
        /// what it has now.
        /// </param>
        /// <param name="keyboardJoystick">
        /// The keyboard joystick switch to show.
        /// </param>
        /// <param name="pads">
        /// The host's game pads, to name the pads that are plugged in; may be null.
        /// </param>
        public ControllerPortsPanel(ControllerPortList machine, IReadOnlyList<ControllerPortSettings>? saved, bool keyboardJoystick, GamepadInbox? pads)
        {
            Spacing = 8;
            IReadOnlyList<ControllerPort> ports = machine.Ports;
            if (ports.Count == 0)
            {
                Children.Add(new TextBlock
                {
                    Name = "controller-none",
                    Text = ControllerPortSettings.NoPortsHelp,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }
            Children.Add(new TextBlock
            {
                Text = "Pad 1 is the first game pad plugged in, pad 2 the next. A port set to the keyboard reads its keys only while the keyboard joystick is on ("
                    + ControllerPortSettings.KeyboardHotkeyText + " or the toolbar button); then those keys do not reach the machine's keyboard.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            _keyboard = new CheckBox
            {
                Name = "controller-keyboard",
                Content = "Keyboard joystick on",
                IsChecked = keyboardJoystick,
            };
            _keyboard.IsCheckedChanged += (_, _) => UpdateIniLine();
            Children.Add(_keyboard);
            // Settings saved before a port was renamed show on the port's new id.
            saved = machine.WithCurrentIds(saved);
            for (int i = 0; i < ports.Count; i++)
            {
                ControllerPortSettings start = SavedFor(saved, ports[i].Id) ?? ControllerPortSettings.FromPort(ports[i]);
                Children.Add(BuildPort(ports[i], start, pads));
            }
            Children.Add(new TextBlock
            {
                Text = "The same controller settings, as lines of a startup script:",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            Children.Add(_iniLine);
            UpdateIniLine();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the number of controller ports shown.
        /// </summary>
        public int PortCount => _editors.Count;

        /// <summary>
        /// Gets the settings shown, as the lines of an <c>.ini</c> startup script (the same text
        /// the panel shows under its ports), for the settings window's <c>.ini</c> page.
        /// </summary>
        public string IniText => _iniLine.Text ?? string.Empty;

        /// <summary>
        /// Gets whether the keyboard joystick tick box is ticked (false for a machine without
        /// ports).
        /// </summary>
        public bool KeyboardJoystick => _keyboard != null && _keyboard.IsChecked == true;

        // ── Public methods ──

        /// <summary>
        /// Reads the settings the controls show.
        /// </summary>
        /// <returns>
        /// One entry per port, in the order shown.
        /// </returns>
        public List<ControllerPortSettings> Read()
        {
            List<ControllerPortSettings> list = new List<ControllerPortSettings>(_editors.Count);
            for (int i = 0; i < _editors.Count; i++)
            {
                list.Add(_editors[i].Read());
            }
            return list;
        }

        // ── Private methods ──

        // The saved settings of a port, or null.
        private static ControllerPortSettings? SavedFor(IReadOnlyList<ControllerPortSettings>? saved, string port)
        {
            if (saved == null) return null;
            for (int i = 0; i < saved.Count; i++)
            {
                if (string.Equals(saved[i].Port, port, StringComparison.OrdinalIgnoreCase))
                {
                    return saved[i].Copy();
                }
            }
            return null;
        }

        // One bordered panel: the port's name and its dropdowns.
        private Border BuildPort(ControllerPort port, ControllerPortSettings start, GamepadInbox? pads)
        {
            string prefix = "controller-" + port.Id;
            ControllerPortInfo info = port.Info;
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock
            {
                Name = prefix + "-title",
                Text = info.Name + " (" + port.Id + ")",
                Foreground = Themes.ThemeBrushes.Accent,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(new TextBlock
            {
                Text = info.KindText,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });

            ComboBox source = OptionChoiceCombo.BuildFromChoices(SourceChoices(start, pads), start.SourceText());
            source.Name = prefix + "-source";
            panel.Children.Add(Row("Input from", source));

            List<OptionChoiceCombo.OptionChoice> directionChoices = new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice(ControllerPortSettings.DirectionsText(PadDirectionSource.StickAndDPad), "A d-pad press wins over the left stick.", "Left stick and d-pad"),
                new OptionChoiceCombo.OptionChoice(ControllerPortSettings.DirectionsText(PadDirectionSource.Stick), "The d-pad does nothing.", "Left stick only"),
                new OptionChoiceCombo.OptionChoice(ControllerPortSettings.DirectionsText(PadDirectionSource.DPad), "The left stick does nothing.", "D-pad only"),
            };
            ComboBox directions = OptionChoiceCombo.BuildFromChoices(directionChoices, ControllerPortSettings.DirectionsText(start.Directions));
            directions.Name = prefix + "-directions";
            panel.Children.Add(Row("Stick from", directions));

            ComboBox[] fire = new ComboBox[info.FireButtons];
            for (int i = 0; i < fire.Length; i++)
            {
                GamepadButtons current = i < start.Fire.Length ? start.Fire[i] : GamepadButtons.None;
                fire[i] = OptionChoiceCombo.BuildFromChoices(ButtonChoices(current), ControllerPortSettings.ButtonsText(current));
                fire[i].Name = prefix + "-fire" + (i + 1).ToString(CultureInfo.InvariantCulture);
                panel.Children.Add(Row("Fire button " + (i + 1).ToString(CultureInfo.InvariantCulture), fire[i]));
            }

            List<OptionChoiceCombo.OptionChoice> keyChoices = new List<OptionChoiceCombo.OptionChoice>();
            AddKeySet(keyChoices, KeyboardKeySet.Numpad, "Numeric keypad");
            AddKeySet(keyChoices, KeyboardKeySet.ArrowsAndRightCtrl, "Arrow keys");
            AddKeySet(keyChoices, KeyboardKeySet.WasdAndSpace, "W A S D");
            AddKeySet(keyChoices, KeyboardKeySet.Custom, "Keys of my own");
            ComboBox keys = OptionChoiceCombo.BuildFromChoices(keyChoices, KeyboardJoystickKeys.IniName(start.Keys));
            keys.Name = prefix + "-keys";
            panel.Children.Add(Row("Keyboard keys", keys));

            // The custom keys: one dropdown per direction and per fire button.
            StackPanel customPanel = new StackPanel { Spacing = 4, Margin = new Thickness(24, 0, 0, 0) };
            ComboBox[] custom = new ComboBox[KeyboardJoystickKeys.CustomFireStart + info.FireButtons];
            for (int i = 0; i < custom.Length; i++)
            {
                HostKey current = i < start.CustomKeys.Length ? start.CustomKeys[i] : HostKey.None;
                custom[i] = OptionChoiceCombo.BuildFromChoices(KeyChoices(), current.ToString());
                custom[i].Name = prefix + "-custom-" + i.ToString(CultureInfo.InvariantCulture);
                string label = i < KeyboardJoystickKeys.CustomFireStart
                    ? s_customNames[i]
                    : "Fire " + (i - KeyboardJoystickKeys.CustomFireStart + 1).ToString(CultureInfo.InvariantCulture);
                customPanel.Children.Add(Row(label, custom[i]));
            }
            customPanel.IsVisible = start.Keys == KeyboardKeySet.Custom;
            panel.Children.Add(customPanel);

            PortEditor editor = new PortEditor(port, source, directions, fire, keys, custom);
            source.SelectionChanged += (_, _) => OnChanged();
            directions.SelectionChanged += (_, _) => OnChanged();
            for (int i = 0; i < fire.Length; i++)
            {
                fire[i].SelectionChanged += (_, _) => OnChanged();
            }
            keys.SelectionChanged += (_, _) =>
            {
                customPanel.IsVisible = OptionChoiceCombo.ReadValue(keys) == KeyboardJoystickKeys.IniName(KeyboardKeySet.Custom);
                OnChanged();
            };
            for (int i = 0; i < custom.Length; i++)
            {
                custom[i].SelectionChanged += (_, _) => OnChanged();
            }
            _editors.Add(editor);
            return new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Child = panel,
            };
        }

        // None, the offered pads (named when plugged in), the pad the settings name, the keyboard.
        private static List<OptionChoiceCombo.OptionChoice> SourceChoices(ControllerPortSettings start, GamepadInbox? pads)
        {
            int count = OfferedPads;
            if (pads != null && pads.SlotCount > count) count = pads.SlotCount;
            if (start.Source == ControllerSource.Pad && start.Pad > count) count = start.Pad;
            List<OptionChoiceCombo.OptionChoice> list = new List<OptionChoiceCombo.OptionChoice>(count + 2)
            {
                new OptionChoiceCombo.OptionChoice("none", "The port reads as a controller left alone.", "Nothing"),
            };
            for (int pad = 1; pad <= count; pad++)
            {
                string name = pads == null ? string.Empty : pads.NameOf(pad - 1);
                string number = pad.ToString(CultureInfo.InvariantCulture);
                list.Add(new OptionChoiceCombo.OptionChoice("pad" + number,
                    name.Length > 0 ? name : "Not plugged in now.", "Game pad " + number));
            }
            list.Add(new OptionChoiceCombo.OptionChoice("keyboard", "The keys picked below, while the keyboard joystick is on.", "Keyboard"));
            return list;
        }

        // The buttons a fire button can be, plus the current value when it is a mix.
        private static List<OptionChoiceCombo.OptionChoice> ButtonChoices(GamepadButtons current)
        {
            List<GamepadButtons> buttons = new List<GamepadButtons>();
            ControllerPortSettings.ButtonChoices(buttons);
            List<OptionChoiceCombo.OptionChoice> list = new List<OptionChoiceCombo.OptionChoice>(buttons.Count + 1);
            bool found = false;
            for (int i = 0; i < buttons.Count; i++)
            {
                list.Add(new OptionChoiceCombo.OptionChoice(ControllerPortSettings.ButtonsText(buttons[i]), string.Empty, ButtonLabel(buttons[i])));
                if (buttons[i] == current) found = true;
            }
            if (!found)
            {
                string text = ControllerPortSettings.ButtonsText(current);
                list.Add(new OptionChoiceCombo.OptionChoice(text, "Several buttons, set in a startup script.", text));
            }
            return list;
        }

        // A button choice in plain words.
        private static string ButtonLabel(GamepadButtons button)
        {
            switch (button)
            {
                case GamepadButtons.None: return "Nothing";
                case GamepadButtons.FaceButtons: return "Any face button (A B X Y)";
                case GamepadButtons.South: return "A (bottom face button)";
                case GamepadButtons.East: return "B (right face button)";
                case GamepadButtons.West: return "X (left face button)";
                case GamepadButtons.North: return "Y (top face button)";
                case GamepadButtons.LeftShoulder: return "Left shoulder";
                case GamepadButtons.RightShoulder: return "Right shoulder";
                case GamepadButtons.LeftTrigger: return "Left trigger";
                case GamepadButtons.RightTrigger: return "Right trigger";
                case GamepadButtons.Back: return "Back";
                case GamepadButtons.Start: return "Start";
                case GamepadButtons.Guide: return "Guide";
                case GamepadButtons.LeftStick: return "Left stick click";
                case GamepadButtons.RightStick: return "Right stick click";
                case GamepadButtons.DPadUp: return "D-pad up";
                case GamepadButtons.DPadDown: return "D-pad down";
                case GamepadButtons.DPadLeft: return "D-pad left";
                case GamepadButtons.DPadRight: return "D-pad right";
                default: return ControllerPortSettings.ButtonsText(button);
            }
        }

        // One key set choice.
        private static void AddKeySet(List<OptionChoiceCombo.OptionChoice> into, KeyboardKeySet set, string label)
        {
            into.Add(new OptionChoiceCombo.OptionChoice(KeyboardJoystickKeys.IniName(set), KeyboardJoystickKeys.Describe(set), label));
        }

        // Every host key, by its name (the name a custom= line uses).
        private static List<OptionChoiceCombo.OptionChoice> KeyChoices()
        {
            HostKey[] keys = Enum.GetValues<HostKey>();
            List<OptionChoiceCombo.OptionChoice> list = new List<OptionChoiceCombo.OptionChoice>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                string name = keys[i].ToString();
                list.Add(new OptionChoiceCombo.OptionChoice(name, string.Empty, keys[i] == HostKey.None ? "No key" : name));
            }
            return list;
        }

        // A label and a control side by side.
        private static StackPanel Row(string label, Control control)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Themes.ThemeBrushes.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 110,
            });
            row.Children.Add(control);
            return row;
        }

        // A setting changed: show the new lines and tell the listener.
        private void OnChanged()
        {
            UpdateIniLine();
            SettingsChanged?.Invoke();
        }

        // Shows every port's settings and the keyboard switch as .ini lines.
        private void UpdateIniLine()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _editors.Count; i++)
            {
                sb.Append(_editors[i].Read().ToIniLine()).Append('\n');
            }
            sb.Append(ControllerPortSettings.KeyboardIniLine(KeyboardJoystick));
            _iniLine.Text = sb.ToString();
        }

        // ── Nested types ──

        // The controls of one port.
        private sealed class PortEditor
        {
            private readonly ControllerPort _port;
            private readonly ComboBox _source;
            private readonly ComboBox _directions;
            private readonly ComboBox[] _fire;
            private readonly ComboBox _keys;
            private readonly ComboBox[] _custom;

            public PortEditor(ControllerPort port, ComboBox source, ComboBox directions, ComboBox[] fire, ComboBox keys, ComboBox[] custom)
            {
                _port = port;
                _source = source;
                _directions = directions;
                _fire = fire;
                _keys = keys;
                _custom = custom;
            }

            // The settings the controls show, read through the .ini parser.
            public ControllerPortSettings Read()
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("source=").Append(OptionChoiceCombo.ReadValue(_source));
                sb.Append(" directions=").Append(OptionChoiceCombo.ReadValue(_directions));
                for (int i = 0; i < _fire.Length; i++)
                {
                    sb.Append(" fire").Append(i + 1).Append('=').Append(OptionChoiceCombo.ReadValue(_fire[i]));
                }
                string keys = OptionChoiceCombo.ReadValue(_keys);
                sb.Append(" keys=").Append(keys);
                if (keys == KeyboardJoystickKeys.IniName(KeyboardKeySet.Custom))
                {
                    sb.Append(" custom=");
                    for (int i = 0; i < _custom.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(OptionChoiceCombo.ReadValue(_custom[i]));
                    }
                }
                ControllerPortSettings start = ControllerPortSettings.FromPort(_port);
                start.CustomKeys = Array.Empty<HostKey>();
                if (!ControllerPortSettings.TryParse(sb.ToString(), start, out ControllerPortSettings settings, out string error))
                {
                    // Every dropdown holds a word the parser takes, so this is a defect here.
                    throw new InvalidOperationException("The controller panel made a line the parser refuses: " + error);
                }
                settings.Port = _port.Id;
                return settings;
            }
        }
    }
}
