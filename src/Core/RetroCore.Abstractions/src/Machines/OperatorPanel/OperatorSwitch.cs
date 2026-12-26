//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// Reads where a switch is now. May be called from the UI thread: it must read one plain field
    /// (or a setting) and change nothing.
    /// </summary>
    /// <returns>The switch value: 0 or 1 for a toggle, the bits of a toggle row, the position index of a rotary.</returns>
    public delegate ulong OperatorSwitchRead();

    /// <summary>
    /// Moves a switch. Runs on the machine thread.
    /// </summary>
    /// <param name="value">The new value, already checked by the switch.</param>
    /// <returns>One line saying what happened, in plain words.</returns>
    /// <exception cref="InvalidOperationException">When the machine cannot take that position; the switch stays where it was.</exception>
    public delegate string OperatorSwitchSet(ulong value);

    /// <summary>
    /// A switch on the operator panel: a toggle, a row of toggles, a rotary switch.
    /// </summary>
    /// <remarks>
    /// <para>The machine owns the switch position (a guest program or a key may read it), so the
    /// host only shows what <see cref="Value"/> reports and asks for a change with
    /// <see cref="Set(string)"/>, which the shared <c>panel.set</c> command runs on the machine
    /// thread. A position the machine cannot honour is refused with a plain message, and the
    /// switch goes back (keeps its value).</para>
    /// </remarks>
    public abstract class OperatorSwitch : OperatorPanelElement
    {
        private readonly OperatorSwitchRead _read;

        private readonly OperatorSwitchSet _set;

        /// <summary>Make a switch.</summary>
        /// <param name="name">The command name.</param>
        /// <param name="label">The text on the panel.</param>
        /// <param name="help">What it does, in plain words.</param>
        /// <param name="read">Reads the position; safe from any thread.</param>
        /// <param name="set">Moves it; runs on the machine thread.</param>
        protected OperatorSwitch(string name, string label, string help, OperatorSwitchRead read, OperatorSwitchSet set)
            : base(name, label, help)
        {
            _read = read ?? throw new ArgumentNullException(nameof(read));
            _set = set ?? throw new ArgumentNullException(nameof(set));
        }

        /// <summary>
        /// Gets the switch value now.
        /// </summary>
        public ulong Value => _read();

        /// <summary>
        /// Gets or sets the value the switch has in normal operation; the machine may light a TEST
        /// lamp when it is anywhere else.
        /// </summary>
        public ulong NormalValue { get; init; }

        /// <summary>
        /// Gets the kind of switch in one word, for the text panel and JSON (<c>toggle</c>,
        /// <c>toggles</c>, <c>rotary</c>).
        /// </summary>
        public abstract string Kind { get; }

        /// <summary>
        /// Gets the values the switch takes, in plain words, for help text and error messages.
        /// </summary>
        public abstract string ValuesHelp { get; }

        /// <summary>Move the switch from text, such as <c>on</c>, <c>1A2B</c> or <c>process</c>. Call on the machine thread.</summary>
        /// <param name="text">The new position as text.</param>
        /// <returns>One line saying what happened.</returns>
        /// <exception cref="ArgumentException">When the text is not a value of this switch.</exception>
        /// <exception cref="InvalidOperationException">When the machine cannot take that position; the switch keeps its value.</exception>
        public string Set(string text)
        {
            if (!TryParse(text == null ? string.Empty : text.Trim(), out ulong value))
            {
                throw new ArgumentException("'" + text + "' is not a value of the " + Name + " switch: " + ValuesHelp, nameof(text));
            }

            return Set(value);
        }

        /// <summary>Move the switch to a value. Call on the machine thread.</summary>
        /// <param name="value">The new value.</param>
        /// <returns>One line saying what happened.</returns>
        /// <exception cref="ArgumentException">When the value is out of range.</exception>
        /// <exception cref="InvalidOperationException">When the machine cannot take that position; the switch keeps its value.</exception>
        public string Set(ulong value)
        {
            CheckValue(value);
            return _set(value);
        }

        /// <summary>
        /// The value as text, the way <see cref="Set(string)"/> reads it back.
        /// </summary>
        /// <param name="value">A value.</param>
        /// <returns>The text.</returns>
        public abstract string Format(ulong value);

        /// <summary>Read a value from text.</summary>
        /// <param name="text">The text, trimmed.</param>
        /// <param name="value">The value.</param>
        /// <returns>True when the text is a value of this switch.</returns>
        public abstract bool TryParse(string text, out ulong value);

        /// <summary>Check a value before it reaches the machine; a refused position throws here.</summary>
        /// <param name="value">The value.</param>
        /// <exception cref="ArgumentException">When it is out of range.</exception>
        /// <exception cref="InvalidOperationException">When the position is refused.</exception>
        protected abstract void CheckValue(ulong value);
    }
}
