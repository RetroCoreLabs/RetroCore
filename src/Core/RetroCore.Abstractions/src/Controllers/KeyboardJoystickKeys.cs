//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// One key of a keyboard joystick: the host key and what it does on the port.
    /// </summary>
    public readonly struct KeyboardJoystickBinding
    {
        // ── Fields ──

        /// <summary>
        /// The host key.
        /// </summary>
        public readonly HostKey Key;

        /// <summary>
        /// The directions the key turns on (two for a corner key).
        /// </summary>
        public readonly ControllerDirections Directions;

        /// <summary>
        /// The fire button the key presses, bit 0 for fire button 1; 0 for none.
        /// </summary>
        public readonly int Fire;

        // ── Constructors ──

        /// <summary>
        /// Builds a binding.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        /// <param name="directions">
        /// The directions it turns on.
        /// </param>
        /// <param name="fire">
        /// The fire button bit it presses, or 0.
        /// </param>
        public KeyboardJoystickBinding(HostKey key, ControllerDirections directions, int fire)
        {
            Key = key;
            Directions = directions;
            Fire = fire;
        }
    }

    /// <summary>
    /// The keys of each <see cref="KeyboardKeySet"/>, and their names in plain words and in
    /// <c>.ini</c> lines.
    /// </summary>
    /// <remarks>
    /// The fire keys of a set are only taken for the fire buttons the port has, so a one-button
    /// joystick on the numeric keypad leaves 5 and Enter to the machine's keyboard. The key choice
    /// is ours (no machine manual says which host key should be a joystick).
    /// </remarks>
    public static class KeyboardJoystickKeys
    {
        // ── Constants ──

        /// <summary>
        /// The order of <see cref="ControllerPortSettings.CustomKeys"/>: up, down, left, right, then
        /// fire button 1, 2 and so on.
        /// </summary>
        public const int CustomFireStart = 4;

        // The fire keys of each fixed set, in fire button order.
        private static readonly HostKey[] s_numpadFire = { HostKey.NumPad0, HostKey.NumPad5, HostKey.NumPadEnter };
        private static readonly HostKey[] s_arrowsFire = { HostKey.RightCtrl, HostKey.RightShift, HostKey.End };
        private static readonly HostKey[] s_wasdFire = { HostKey.Space, HostKey.LeftShift, HostKey.LeftCtrl };

        // ── Public methods ──

        /// <summary>
        /// Adds the keys of a set to a list.
        /// </summary>
        /// <param name="set">
        /// The key set.
        /// </param>
        /// <param name="custom">
        /// The keys picked one by one, used when <paramref name="set"/> is
        /// <see cref="KeyboardKeySet.Custom"/>; may be null.
        /// </param>
        /// <param name="fireButtons">
        /// How many fire buttons the port has; only that many fire keys are added.
        /// </param>
        /// <param name="into">
        /// The list the bindings are added to.
        /// </param>
        public static void Collect(KeyboardKeySet set, IReadOnlyList<HostKey>? custom, int fireButtons, List<KeyboardJoystickBinding> into)
        {
            switch (set)
            {
                case KeyboardKeySet.Numpad:
                    Directions(into, HostKey.NumPad8, HostKey.NumPad2, HostKey.NumPad4, HostKey.NumPad6);
                    into.Add(new KeyboardJoystickBinding(HostKey.NumPad7, ControllerDirections.Up | ControllerDirections.Left, 0));
                    into.Add(new KeyboardJoystickBinding(HostKey.NumPad9, ControllerDirections.Up | ControllerDirections.Right, 0));
                    into.Add(new KeyboardJoystickBinding(HostKey.NumPad1, ControllerDirections.Down | ControllerDirections.Left, 0));
                    into.Add(new KeyboardJoystickBinding(HostKey.NumPad3, ControllerDirections.Down | ControllerDirections.Right, 0));
                    Fires(into, s_numpadFire, fireButtons);
                    break;
                case KeyboardKeySet.ArrowsAndRightCtrl:
                    Directions(into, HostKey.Up, HostKey.Down, HostKey.Left, HostKey.Right);
                    Fires(into, s_arrowsFire, fireButtons);
                    break;
                case KeyboardKeySet.WasdAndSpace:
                    Directions(into, HostKey.W, HostKey.S, HostKey.A, HostKey.D);
                    Fires(into, s_wasdFire, fireButtons);
                    break;
                default:
                    if (custom == null)
                    {
                        return;
                    }
                    ControllerDirections[] order = { ControllerDirections.Up, ControllerDirections.Down, ControllerDirections.Left, ControllerDirections.Right };
                    for (int i = 0; i < custom.Count; i++)
                    {
                        if (custom[i] == HostKey.None)
                        {
                            continue;
                        }
                        if (i < CustomFireStart)
                        {
                            into.Add(new KeyboardJoystickBinding(custom[i], order[i], 0));
                        }
                        else if (i - CustomFireStart < fireButtons)
                        {
                            into.Add(new KeyboardJoystickBinding(custom[i], ControllerDirections.None, 1 << (i - CustomFireStart)));
                        }
                    }
                    break;
            }
        }

        /// <summary>
        /// Gets the name of a key set in an <c>.ini</c> line.
        /// </summary>
        /// <param name="set">
        /// The key set.
        /// </param>
        /// <returns>
        /// <c>numpad</c>, <c>arrows</c>, <c>wasd</c> or <c>custom</c>.
        /// </returns>
        public static string IniName(KeyboardKeySet set)
        {
            switch (set)
            {
                case KeyboardKeySet.ArrowsAndRightCtrl:
                    return "arrows";
                case KeyboardKeySet.WasdAndSpace:
                    return "wasd";
                case KeyboardKeySet.Custom:
                    return "custom";
                default:
                    return "numpad";
            }
        }

        /// <summary>
        /// Reads the name of a key set from an <c>.ini</c> line.
        /// </summary>
        /// <param name="text">
        /// <c>numpad</c>, <c>arrows</c>, <c>wasd</c> or <c>custom</c> (upper or lower case).
        /// </param>
        /// <param name="set">
        /// The key set read.
        /// </param>
        /// <returns>
        /// True when the name is known.
        /// </returns>
        public static bool TryParseIniName(string text, out KeyboardKeySet set)
        {
            switch ((text ?? string.Empty).ToLowerInvariant())
            {
                case "numpad":
                    set = KeyboardKeySet.Numpad;
                    return true;
                case "arrows":
                    set = KeyboardKeySet.ArrowsAndRightCtrl;
                    return true;
                case "wasd":
                    set = KeyboardKeySet.WasdAndSpace;
                    return true;
                case "custom":
                    set = KeyboardKeySet.Custom;
                    return true;
                default:
                    set = KeyboardKeySet.Numpad;
                    return false;
            }
        }

        /// <summary>
        /// Describes a key set in plain words, for windows.
        /// </summary>
        /// <param name="set">
        /// The key set.
        /// </param>
        /// <returns>
        /// The description.
        /// </returns>
        public static string Describe(KeyboardKeySet set)
        {
            switch (set)
            {
                case KeyboardKeySet.ArrowsAndRightCtrl:
                    return "Arrow keys, fire: right Ctrl, right Shift, End";
                case KeyboardKeySet.WasdAndSpace:
                    return "W A S D, fire: Space, left Shift, left Ctrl";
                case KeyboardKeySet.Custom:
                    return "Keys picked one by one";
                default:
                    return "Numeric keypad 8 4 6 2 (7 9 1 3 corners), fire: 0, 5, Enter";
            }
        }

        // ── Private methods ──

        // The four direction keys of a fixed set.
        private static void Directions(List<KeyboardJoystickBinding> into, HostKey up, HostKey down, HostKey left, HostKey right)
        {
            into.Add(new KeyboardJoystickBinding(up, ControllerDirections.Up, 0));
            into.Add(new KeyboardJoystickBinding(down, ControllerDirections.Down, 0));
            into.Add(new KeyboardJoystickBinding(left, ControllerDirections.Left, 0));
            into.Add(new KeyboardJoystickBinding(right, ControllerDirections.Right, 0));
        }

        // The fire keys of a fixed set, as many as the port has fire buttons.
        private static void Fires(List<KeyboardJoystickBinding> into, HostKey[] keys, int fireButtons)
        {
            for (int i = 0; i < keys.Length && i < fireButtons; i++)
            {
                into.Add(new KeyboardJoystickBinding(keys[i], ControllerDirections.None, 1 << i));
            }
        }
    }
}
