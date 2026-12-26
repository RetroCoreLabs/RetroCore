//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// What one key did to a script menu.
    /// </summary>
    public enum MenuStep
    {
        /// <summary>
        /// The key named nothing; the menu is unchanged.
        /// </summary>
        None,

        /// <summary>
        /// The highlight moved (the menu needs drawing again).
        /// </summary>
        Moved,

        /// <summary>
        /// A choice was taken: <see cref="MenuNavigator.Selected"/>.
        /// </summary>
        Chosen,

        /// <summary>
        /// Esc or Backspace: back to the menu before.
        /// </summary>
        Back,
    }

    /// <summary>
    /// The keys of a script menu, as the old RetroCore menu (Emulated.Debugger Menu.cs) had them.
    /// </summary>
    /// <remarks>
    /// Keys:
    ///  - Up and Down move the highlight, wrapping round at the ends.
    ///  - A choice's own key (1-9, A-Z, case ignored) takes that choice at once.
    ///  - Enter takes the highlighted choice.
    ///  - Esc and Backspace go back.
    /// The highlight starts on the default choice. A time limit counts down in whole seconds and
    /// starts again from the full time on every key; when it runs out the highlighted choice is
    /// taken.
    /// </remarks>
    public sealed class MenuNavigator
    {
        // ── Fields ──

        private readonly string[] _keys;

        // For each line, true when it steps a value (Space chooses it, as Enter does).
        private readonly bool[] _cycling;
        private readonly int _timeoutSeconds;
        private TimeSpan _left;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="MenuNavigator"/> class.
        /// </summary>
        /// <param name="keys">
        /// Each choice's own key, in display order (an empty key can only be reached by the arrows).
        /// </param>
        /// <param name="defaultIndex">
        /// The choice highlighted first.
        /// </param>
        /// <param name="timeoutSeconds">
        /// The time limit in seconds; 0 for none.
        /// </param>
        public MenuNavigator(IReadOnlyList<string> keys, int defaultIndex, int timeoutSeconds)
            : this(keys, null, defaultIndex, timeoutSeconds)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MenuNavigator"/> class for a menu with value lines.
        /// </summary>
        /// <param name="keys">
        /// Each choice's key, in display order.
        /// </param>
        /// <param name="cycling">
        /// For each choice, true when it steps a value; null when none does.
        /// </param>
        /// <param name="defaultIndex">
        /// The line highlighted first.
        /// </param>
        /// <param name="timeoutSeconds">
        /// The time limit in seconds, or 0 for none.
        /// </param>
        public MenuNavigator(IReadOnlyList<string> keys, IReadOnlyList<bool>? cycling, int defaultIndex, int timeoutSeconds)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            if (keys.Count == 0) throw new ArgumentException("A menu needs at least one choice.", nameof(keys));
            _keys = new string[keys.Count];
            for (int i = 0; i < keys.Count; i++) _keys[i] = keys[i] ?? string.Empty;
            _cycling = new bool[keys.Count];
            for (int i = 0; cycling != null && i < keys.Count && i < cycling.Count; i++) _cycling[i] = cycling[i];
            Selected = defaultIndex >= 0 && defaultIndex < keys.Count ? defaultIndex : 0;
            _timeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 0;
            _left = TimeSpan.FromSeconds(_timeoutSeconds);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the highlighted choice.
        /// </summary>
        public int Selected { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the menu has a time limit.
        /// </summary>
        public bool HasTimeout => _timeoutSeconds > 0;

        /// <summary>
        /// Gets the whole seconds left before the highlighted choice is taken (rounded up).
        /// </summary>
        public int SecondsLeft => (int)Math.Ceiling(_left.TotalSeconds);

        /// <summary>
        /// Gets a value indicating whether the time limit has run out.
        /// </summary>
        public bool TimedOut => HasTimeout && _left <= TimeSpan.Zero;

        // ── Public methods ──

        /// <summary>
        /// Handles one key.
        /// </summary>
        /// <param name="key">
        /// The key pressed.
        /// </param>
        /// <returns>
        /// What the key did.
        /// </returns>
        public MenuStep HandleKey(ConsoleKeyInfo key)
        {
            // Any key starts the time limit again (the old menu did the same).
            _left = TimeSpan.FromSeconds(_timeoutSeconds);

            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                    Selected = Selected == 0 ? _keys.Length - 1 : Selected - 1;
                    return MenuStep.Moved;

                case ConsoleKey.DownArrow:
                    Selected = Selected == _keys.Length - 1 ? 0 : Selected + 1;
                    return MenuStep.Moved;

                case ConsoleKey.Enter:
                    return MenuStep.Chosen;

                case ConsoleKey.Escape:
                case ConsoleKey.Backspace:
                    return MenuStep.Back;
            }

            char typed = key.KeyChar;

            // Space steps the highlighted value line, as in the old menu (Emulated.Debugger/Menu.cs,
            // Spacebar: cycles a value line, does nothing on any other line).
            if (key.Key == ConsoleKey.Spacebar || typed == ' ')
            {
                return _cycling[Selected] ? MenuStep.Chosen : MenuStep.None;
            }
            if (typed == '\r' || typed == '\n') return MenuStep.Chosen;
            if (typed == '\u001b' || typed == '\b') return MenuStep.Back;
            if (typed == '\0') return MenuStep.None;

            char upper = char.ToUpperInvariant(typed);
            for (int i = 0; i < _keys.Length; i++)
            {
                string k = _keys[i];
                if (k.Length == 1 && char.ToUpperInvariant(k[0]) == upper)
                {
                    Selected = i;
                    return MenuStep.Chosen;
                }
            }

            return MenuStep.None;
        }

        /// <summary>
        /// Counts the time limit down.
        /// </summary>
        /// <param name="elapsed">
        /// The time since the last call with no key.
        /// </param>
        public void Tick(TimeSpan elapsed)
        {
            if (!HasTimeout) return;
            _left -= elapsed;
        }
    }
}
