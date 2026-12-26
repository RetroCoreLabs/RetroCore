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
using RetroCore.Abstractions.Input;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// The mapping of one controller port: where its input comes from (nothing, a game pad, a set
    /// of keys), what moves its stick, and which pad button is which fire button. The
    /// configuration window saves these, and the <c>machine.controller.setup</c> command (an
    /// <c>.ini</c> line) sets them.
    /// </summary>
    /// <remarks>
    /// <para><b>The default mapping</b> (<see cref="DefaultFor"/>): port 1 of the machine's list
    /// takes pad 1, port 2 pad 2 and so on; the stick moves from the left stick and the d-pad;
    /// fire button 1 is any face button, fire button 2 the right shoulder button, fire button 3
    /// the left shoulder button, fire buttons 4 and up the triggers and the stick clicks. The key
    /// set for the keyboard is the numeric keypad on the first port, the arrow keys on the second
    /// and W A S D on the third. A machine can give a port a default of its own
    /// (<see cref="ControllerPortInfo.Defaults"/>).</para>
    /// <para><b>The .ini line</b>, which <see cref="ToIniLine"/> writes and <see cref="TryParse"/>
    /// reads (keys in any order, a key left out keeps its setting):</para>
    /// <code>
    /// machine.controller.setup control2 source=pad1 directions=both fire1=face keys=numpad
    /// machine.controller.setup control1 source=keyboard keys=custom custom=W,S,A,D,Space
    /// machine.controller.keyboard on
    /// </code>
    /// <para>This class is plain data with public setters so the host can keep it in its saved
    /// configuration file. Once applied to a port it is a private copy that is never changed.</para>
    /// </remarks>
    public sealed class ControllerPortSettings
    {
        // ── Constants ──

        /// <summary>
        /// The command that sets a controller port, as an <c>.ini</c> line starts.
        /// </summary>
        public const string CommandName = "machine.controller.setup";

        /// <summary>
        /// The command that turns the machine's keyboard joystick switch on or off.
        /// </summary>
        public const string KeyboardCommandName = "machine.controller.keyboard";

        /// <summary>
        /// The host key chord that turns the keyboard joystick switch on and off; the window takes
        /// it and it never reaches the machine.
        /// </summary>
        public const string KeyboardHotkeyText = "Ctrl+Alt+J";

        /// <summary>
        /// The most fire buttons a port can have.
        /// </summary>
        public const int MaxFireButtons = 8;

        /// <summary>
        /// The help text of the command's settings, shared by the command and the window.
        /// </summary>
        public const string SettingsHelp =
            "Settings, in any order; one left out keeps what it is:\n" +
            "  source=none|padN|keyboard  where the port's input comes from (pad1 is the first\n" +
            "                             game pad plugged in)\n" +
            "  directions=both|stick|dpad what moves the stick on a game pad (both: a d-pad press\n" +
            "                             wins over the left stick)\n" +
            "  fireN=BUTTONS              the pad buttons that press fire button N, joined with +:\n" +
            "                             face a b x y lb rb lt rt back start guide ls rs dup ddown\n" +
            "                             dleft dright, or none (a b x y are the bottom, right, left\n" +
            "                             and top face buttons on any make of pad)\n" +
            "  keys=numpad|arrows|wasd|custom  the keys of the keyboard joystick\n" +
            "  custom=UP,DOWN,LEFT,RIGHT,FIRE1,...  the keys for keys=custom (host key names,\n" +
            "                             such as W, Space, NumPad8, RightCtrl)\n" +
            "The keyboard joystick only works while its switch is on (" + KeyboardCommandName + " on,\n" +
            "the toolbar button, or " + KeyboardHotkeyText + "); then its keys drive the joystick and do not\n" +
            "reach the machine's keyboard.";

        /// <summary>
        /// The help text of the keyboard switch command.
        /// </summary>
        public const string KeyboardHelp =
            "on|off  turns the machine's keyboard joystick switch on or off. While on, the keys of every\n" +
            "port whose source is the keyboard drive that port and do not reach the machine's keyboard.\n" +
            "With no argument it says what the switch is.";

        /// <summary>
        /// What to say when a machine has no controller port.
        /// </summary>
        public const string NoPortsHelp =
            "This machine has no joystick, paddle or other controller port.";

        // The .ini names of the single pad buttons, in the order they are written.
        private static readonly string[] s_buttonNames =
        {
            "a", "b", "x", "y", "lb", "rb", "lt", "rt", "back", "start", "guide", "ls", "rs", "dup", "ddown", "dleft", "dright",
        };

        // The buttons of the names above, in the same order.
        private static readonly GamepadButtons[] s_buttonValues =
        {
            GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North,
            GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder, GamepadButtons.LeftTrigger, GamepadButtons.RightTrigger,
            GamepadButtons.Back, GamepadButtons.Start, GamepadButtons.Guide, GamepadButtons.LeftStick, GamepadButtons.RightStick,
            GamepadButtons.DPadUp, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight,
        };

        // ── Properties ──

        /// <summary>
        /// Gets or sets the port's id (<see cref="ControllerPortInfo.Id"/>).
        /// </summary>
        public string Port { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets where the port's input comes from.
        /// </summary>
        public ControllerSource Source { get; set; } = ControllerSource.Pad;

        /// <summary>
        /// Gets or sets the game pad, counted from 1, when <see cref="Source"/> is a pad.
        /// </summary>
        public int Pad { get; set; } = 1;

        /// <summary>
        /// Gets or sets what moves the stick on a game pad.
        /// </summary>
        public PadDirectionSource Directions { get; set; } = PadDirectionSource.StickAndDPad;

        /// <summary>
        /// Gets or sets the pad buttons of each fire button: entry 0 for fire button 1. A fire
        /// button without an entry is never pressed from a pad.
        /// </summary>
        public GamepadButtons[] Fire { get; set; } = Array.Empty<GamepadButtons>();

        /// <summary>
        /// Gets or sets the keys of the keyboard joystick.
        /// </summary>
        public KeyboardKeySet Keys { get; set; } = KeyboardKeySet.Numpad;

        /// <summary>
        /// Gets or sets the keys picked one by one for <see cref="KeyboardKeySet.Custom"/>: up,
        /// down, left, right, then fire button 1, 2 and so on; <see cref="HostKey.None"/> for a key
        /// left out.
        /// </summary>
        public HostKey[] CustomKeys { get; set; } = Array.Empty<HostKey>();

        // ── Public methods ──

        /// <summary>
        /// Gets the default mapping of a port: the machine's own when it gave one, else the
        /// default of the port's kind.
        /// </summary>
        /// <param name="info">
        /// The port.
        /// </param>
        /// <param name="index">
        /// The port's place in the machine's list, counted from 0.
        /// </param>
        /// <returns>
        /// A new copy, for the port.
        /// </returns>
        public static ControllerPortSettings DefaultFor(ControllerPortInfo info, int index)
        {
            ControllerPortSettings? own = info.Defaults;
            if (own != null)
            {
                own.Port = info.Id;
                return own;
            }
            GamepadButtons[] fire = new GamepadButtons[info.FireButtons];
            for (int i = 0; i < fire.Length; i++)
            {
                fire[i] = DefaultFireButton(i);
            }
            KeyboardKeySet keys = KeyboardKeySet.Numpad;
            if (index == 1) keys = KeyboardKeySet.ArrowsAndRightCtrl;
            else if (index == 2) keys = KeyboardKeySet.WasdAndSpace;
            return new ControllerPortSettings
            {
                Port = info.Id,
                Source = ControllerSource.Pad,
                Pad = index + 1,
                Directions = PadDirectionSource.StickAndDPad,
                Fire = fire,
                Keys = keys,
            };
        }

        /// <summary>
        /// Gets the default pad buttons of a fire button.
        /// </summary>
        /// <param name="index">
        /// The fire button, counted from 0.
        /// </param>
        /// <returns>
        /// Any face button for the first, then the right shoulder, the left shoulder, the right
        /// trigger, the left trigger, the right stick click, the left stick click, and Start.
        /// </returns>
        public static GamepadButtons DefaultFireButton(int index)
        {
            switch (index)
            {
                case 0: return GamepadButtons.FaceButtons;
                case 1: return GamepadButtons.RightShoulder;
                case 2: return GamepadButtons.LeftShoulder;
                case 3: return GamepadButtons.RightTrigger;
                case 4: return GamepadButtons.LeftTrigger;
                case 5: return GamepadButtons.RightStick;
                case 6: return GamepadButtons.LeftStick;
                default: return GamepadButtons.Start;
            }
        }

        /// <summary>
        /// Gets the settings a port has now.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// A new copy, which the caller may change.
        /// </returns>
        public static ControllerPortSettings FromPort(ControllerPort port)
        {
            ControllerPortSettings copy = port.Settings.Copy();
            copy.Port = port.Id;
            return copy;
        }

        /// <summary>
        /// Reads the settings part of a <c>machine.controller.setup</c> line on top of a start.
        /// </summary>
        /// <param name="text">
        /// The settings, for example <c>source=pad1 fire1=a+b</c>.
        /// </param>
        /// <param name="start">
        /// The settings a key left out keeps.
        /// </param>
        /// <param name="settings">
        /// The settings read, a new copy.
        /// </param>
        /// <param name="error">
        /// What could not be read, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when every setting was read.
        /// </returns>
        public static bool TryParse(string text, ControllerPortSettings start, out ControllerPortSettings settings, out string error)
        {
            settings = start.Copy();
            error = string.Empty;
            string[] tokens = (text ?? string.Empty).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i];
                int eq = token.IndexOf('=');
                if (eq <= 0)
                {
                    error = "'" + token + "' is not a setting; write KEY=VALUE (source, directions, fireN, keys or custom).";
                    return false;
                }
                string key = token.Substring(0, eq).Trim().ToLowerInvariant();
                string value = token.Substring(eq + 1).Trim();
                if (key == "source")
                {
                    if (!TryParseSource(value, out ControllerSource source, out int pad))
                    {
                        error = "source=" + value + " is not known; write none, pad1, pad2 and so on, or keyboard.";
                        return false;
                    }
                    settings.Source = source;
                    if (source == ControllerSource.Pad)
                    {
                        settings.Pad = pad;
                    }
                }
                else if (key == "directions")
                {
                    if (!TryParseDirections(value, out PadDirectionSource directions))
                    {
                        error = "directions=" + value + " is not known; write both, stick or dpad.";
                        return false;
                    }
                    settings.Directions = directions;
                }
                else if (key == "keys")
                {
                    if (!KeyboardJoystickKeys.TryParseIniName(value, out KeyboardKeySet keys))
                    {
                        error = "keys=" + value + " is not known; write numpad, arrows, wasd or custom.";
                        return false;
                    }
                    settings.Keys = keys;
                }
                else if (key == "custom")
                {
                    if (!TryParseCustomKeys(value, out HostKey[] custom, out error))
                    {
                        return false;
                    }
                    settings.CustomKeys = custom;
                }
                else if (key.StartsWith("fire", StringComparison.Ordinal)
                    && int.TryParse(key.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out int fireNumber))
                {
                    if (fireNumber < 1 || fireNumber > MaxFireButtons)
                    {
                        error = key + ": a port has fire buttons 1 to " + MaxFireButtons + ".";
                        return false;
                    }
                    if (!TryParseButtons(value, out GamepadButtons buttons))
                    {
                        error = key + "=" + value + ": the buttons are face a b x y lb rb lt rt back start guide ls rs dup ddown dleft dright or none, joined with +.";
                        return false;
                    }
                    settings.Fire = WithFire(settings.Fire, fireNumber - 1, buttons);
                }
                else
                {
                    error = "Unknown setting '" + key + "'; the settings are source, directions, fireN, keys and custom.";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Joins the settings a window shows with the ones saved before: every port shown gets what
        /// the window shows, and a saved port the window did not show (one a card that is not
        /// fitted now has) keeps its saved settings for when it comes back.
        /// </summary>
        /// <param name="saved">
        /// The settings saved before, or null.
        /// </param>
        /// <param name="shown">
        /// The settings the window shows, one per port it shows.
        /// </param>
        /// <returns>
        /// A new list: the shown settings in their order, then the saved ones of ports not shown.
        /// </returns>
        public static List<ControllerPortSettings> Merge(IReadOnlyList<ControllerPortSettings>? saved, IReadOnlyList<ControllerPortSettings> shown)
        {
            List<ControllerPortSettings> list = new List<ControllerPortSettings>(shown.Count + (saved?.Count ?? 0));
            for (int i = 0; i < shown.Count; i++)
            {
                list.Add(shown[i].Copy());
            }
            if (saved == null)
            {
                return list;
            }
            for (int i = 0; i < saved.Count; i++)
            {
                if (IndexOf(shown, saved[i].Port) < 0)
                {
                    list.Add(saved[i].Copy());
                }
            }
            return list;
        }

        /// <summary>
        /// Sets up every port a list names; ports the list does not name keep what they have.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="list">
        /// The saved settings.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be done, in plain words.
        /// </param>
        public static void ApplyAll(IControllerPortMachine machine, IReadOnlyList<ControllerPortSettings> list, List<string> problems)
        {
            Apply(machine, list, problems, onlyPortsNotSetUp: false);
        }

        /// <summary>
        /// Sets up the ports a list names that were never set up: a port that came after the saved
        /// settings were applied (a game port card fitted). A port already set up keeps what it
        /// has; a port the machine does not have now is not a problem, its settings wait.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="list">
        /// The saved settings.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be done, in plain words.
        /// </param>
        public static void ApplyToNewPorts(IControllerPortMachine machine, IReadOnlyList<ControllerPortSettings> list, List<string> problems)
        {
            Apply(machine, list, problems, onlyPortsNotSetUp: true);
        }

        /// <summary>
        /// Writes the keyboard joystick switch as an <c>.ini</c> line.
        /// </summary>
        /// <param name="on">
        /// The switch.
        /// </param>
        /// <returns>
        /// <c>machine.controller.keyboard on</c> or <c>machine.controller.keyboard off</c>.
        /// </returns>
        public static string KeyboardIniLine(bool on)
        {
            return KeyboardCommandName + (on ? " on" : " off");
        }

        /// <summary>
        /// Writes pad buttons as an <c>.ini</c> value.
        /// </summary>
        /// <param name="buttons">
        /// The buttons.
        /// </param>
        /// <returns>
        /// For example <c>face</c>, <c>a+rb</c> or <c>none</c>.
        /// </returns>
        public static string ButtonsText(GamepadButtons buttons)
        {
            if (buttons == GamepadButtons.None)
            {
                return "none";
            }
            StringBuilder sb = new StringBuilder();
            GamepadButtons left = buttons;
            if ((left & GamepadButtons.FaceButtons) == GamepadButtons.FaceButtons)
            {
                sb.Append("face");
                left &= ~GamepadButtons.FaceButtons;
            }
            for (int i = 0; i < s_buttonNames.Length; i++)
            {
                if ((left & s_buttonValues[i]) != 0)
                {
                    if (sb.Length > 0) sb.Append('+');
                    sb.Append(s_buttonNames[i]);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Writes a direction source as an <c>.ini</c> value.
        /// </summary>
        /// <param name="directions">
        /// The direction source.
        /// </param>
        /// <returns>
        /// <c>both</c>, <c>stick</c> or <c>dpad</c>.
        /// </returns>
        public static string DirectionsText(PadDirectionSource directions)
        {
            switch (directions)
            {
                case PadDirectionSource.Stick:
                    return "stick";
                case PadDirectionSource.DPad:
                    return "dpad";
                default:
                    return "both";
            }
        }

        /// <summary>
        /// Lists the pad buttons a window offers for one fire button, in the order of the
        /// <c>.ini</c> names: none, any face button, then each button on its own.
        /// </summary>
        /// <param name="into">
        /// The list the buttons are added to.
        /// </param>
        public static void ButtonChoices(List<GamepadButtons> into)
        {
            into.Add(GamepadButtons.None);
            into.Add(GamepadButtons.FaceButtons);
            for (int i = 0; i < s_buttonValues.Length; i++)
            {
                into.Add(s_buttonValues[i]);
            }
        }

        /// <summary>
        /// Reads pad buttons from an <c>.ini</c> value.
        /// </summary>
        /// <param name="text">
        /// Button names joined with <c>+</c>, or <c>none</c>.
        /// </param>
        /// <param name="buttons">
        /// The buttons read.
        /// </param>
        /// <returns>
        /// True when every name is known.
        /// </returns>
        public static bool TryParseButtons(string text, out GamepadButtons buttons)
        {
            buttons = GamepadButtons.None;
            string[] parts = (text ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim().ToLowerInvariant();
                if (name == "none")
                {
                    continue;
                }
                if (name == "face")
                {
                    buttons |= GamepadButtons.FaceButtons;
                    continue;
                }
                int index = Array.IndexOf(s_buttonNames, name);
                if (index < 0)
                {
                    return false;
                }
                buttons |= s_buttonValues[index];
            }
            return true;
        }

        /// <summary>
        /// Writes the source as an <c>.ini</c> value.
        /// </summary>
        /// <returns>
        /// <c>none</c>, <c>padN</c> or <c>keyboard</c>.
        /// </returns>
        public string SourceText()
        {
            switch (Source)
            {
                case ControllerSource.None:
                    return "none";
                case ControllerSource.Keyboard:
                    return "keyboard";
                default:
                    return "pad" + Pad.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Sets a port up with these settings. What the port sees is let go first, so a button
        /// held under the old mapping does not stay down.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="problem">
        /// What could not be done, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when the settings were taken; on false the port is left as it was.
        /// </returns>
        public bool ApplyTo(ControllerPort port, out string problem)
        {
            problem = string.Empty;
            if (Source == ControllerSource.Pad && Pad < 1)
            {
                problem = port.Id + ": the pads are numbered from 1.";
                return false;
            }
            for (int i = port.Info.FireButtons; i < Fire.Length; i++)
            {
                if (Fire[i] != GamepadButtons.None)
                {
                    problem = port.Id + ": the port has " + port.Info.FireButtons + " fire button(s), so fire" + (i + 1) + " cannot be set.";
                    return false;
                }
            }
            ControllerPortSettings kept = Copy();
            kept.Port = port.Id;
            port.Release();
            port.UseSettings(kept, setUp: true);
            return true;
        }

        /// <summary>
        /// Writes the settings as an <c>.ini</c> line.
        /// </summary>
        /// <returns>
        /// The line, for example <c>machine.controller.setup control2 source=pad1 directions=both fire1=face keys=numpad</c>.
        /// </returns>
        public string ToIniLine()
        {
            StringBuilder sb = new StringBuilder(CommandName);
            sb.Append(' ').Append(Port);
            sb.Append(" source=").Append(SourceText());
            sb.Append(" directions=").Append(DirectionsText(Directions));
            for (int i = 0; i < Fire.Length; i++)
            {
                sb.Append(" fire").Append(i + 1).Append('=').Append(ButtonsText(Fire[i]));
            }
            sb.Append(" keys=").Append(KeyboardJoystickKeys.IniName(Keys));
            if (CustomKeys.Length > 0)
            {
                sb.Append(" custom=");
                for (int i = 0; i < CustomKeys.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(CustomKeys[i].ToString());
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Makes a copy, with its own arrays.
        /// </summary>
        /// <returns>
        /// The copy.
        /// </returns>
        public ControllerPortSettings Copy()
        {
            GamepadButtons[] fire = Fire ?? Array.Empty<GamepadButtons>();
            HostKey[] custom = CustomKeys ?? Array.Empty<HostKey>();
            return new ControllerPortSettings
            {
                Port = Port,
                Source = Source,
                Pad = Pad,
                Directions = Directions,
                Fire = (GamepadButtons[])fire.Clone(),
                Keys = Keys,
                CustomKeys = (HostKey[])custom.Clone(),
            };
        }

        // ── Private methods ──

        // ApplyAll and ApplyToNewPorts: each port the list names is set up (only one never set up,
        // when asked). A port the machine does not have is a problem only for ApplyAll.
        private static void Apply(IControllerPortMachine machine, IReadOnlyList<ControllerPortSettings> list, List<string> problems, bool onlyPortsNotSetUp)
        {
            ControllerPortList ports = machine.ControllerPorts;
            // A list saved before a port was renamed reaches the port by its new id.
            list = ports.WithCurrentIds(list)!;
            for (int i = 0; i < list.Count; i++)
            {
                // By the id the port has now only: WithCurrentIds already gave every entry that
                // should move its new id, and one it left (a stale old entry beside the new one)
                // must not land on a port by an old name.
                ControllerPort? port = ports.FindCurrent(list[i].Port);
                if (port == null)
                {
                    if (!onlyPortsNotSetUp)
                    {
                        problems.Add("The machine has no controller port '" + list[i].Port + "' now; its saved settings wait until it has.");
                    }
                    continue;
                }
                if (onlyPortsNotSetUp && port.IsSetUp)
                {
                    continue;
                }
                if (!list[i].ApplyTo(port, out string problem))
                {
                    problems.Add(problem);
                }
            }
        }

        // The index of a port's settings in a list, or -1.
        private static int IndexOf(IReadOnlyList<ControllerPortSettings> list, string port)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Port, port, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        // A copy of a fire list with one entry set, grown when needed.
        private static GamepadButtons[] WithFire(GamepadButtons[]? fire, int index, GamepadButtons buttons)
        {
            GamepadButtons[] old = fire ?? Array.Empty<GamepadButtons>();
            GamepadButtons[] copy = new GamepadButtons[Math.Max(old.Length, index + 1)];
            Array.Copy(old, copy, old.Length);
            copy[index] = buttons;
            return copy;
        }

        // none, padN or keyboard.
        private static bool TryParseSource(string text, out ControllerSource source, out int pad)
        {
            string value = (text ?? string.Empty).ToLowerInvariant();
            pad = 1;
            if (value == "none")
            {
                source = ControllerSource.None;
                return true;
            }
            if (value == "keyboard")
            {
                source = ControllerSource.Keyboard;
                return true;
            }
            source = ControllerSource.Pad;
            return value.StartsWith("pad", StringComparison.Ordinal)
                && int.TryParse(value.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out pad)
                && pad >= 1;
        }

        // both, stick or dpad.
        private static bool TryParseDirections(string text, out PadDirectionSource directions)
        {
            switch ((text ?? string.Empty).ToLowerInvariant())
            {
                case "both":
                    directions = PadDirectionSource.StickAndDPad;
                    return true;
                case "stick":
                    directions = PadDirectionSource.Stick;
                    return true;
                case "dpad":
                    directions = PadDirectionSource.DPad;
                    return true;
                default:
                    directions = PadDirectionSource.StickAndDPad;
                    return false;
            }
        }

        // Host key names separated by commas; "none" or an empty entry leaves a key out.
        private static bool TryParseCustomKeys(string text, out HostKey[] keys, out string error)
        {
            string[] parts = (text ?? string.Empty).Split(',');
            keys = new HostKey[parts.Length];
            error = string.Empty;
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                if (name.Length == 0 || string.Equals(name, "none", StringComparison.OrdinalIgnoreCase))
                {
                    keys[i] = HostKey.None;
                    continue;
                }
                if (!Enum.TryParse(name, ignoreCase: true, out HostKey key) || !Enum.IsDefined(key) || int.TryParse(name, out _))
                {
                    error = "custom: '" + name + "' is not a host key name (such as W, Space, NumPad8, RightCtrl).";
                    return false;
                }
                keys[i] = key;
            }
            if (keys.Length > KeyboardJoystickKeys.CustomFireStart + MaxFireButtons)
            {
                error = "custom: at most " + (KeyboardJoystickKeys.CustomFireStart + MaxFireButtons) + " keys (up, down, left, right and " + MaxFireButtons + " fire buttons).";
                return false;
            }
            return true;
        }
    }
}
