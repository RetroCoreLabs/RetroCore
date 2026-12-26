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
    /// A two-position toggle switch, such as the interval-timer or enable-system-clear switch.
    /// </summary>
    /// <remarks>
    /// Value 0 is the off position (<see cref="OffLabel"/>), 1 the on position
    /// (<see cref="OnLabel"/>). Text values: <c>0</c>, <c>1</c>, <c>off</c>, <c>on</c>, or the
    /// two labels.
    /// </remarks>
    public sealed class OperatorToggle : OperatorSwitch
    {
        /// <summary>Make a toggle.</summary>
        /// <param name="name">The command name.</param>
        /// <param name="label">The text on the panel.</param>
        /// <param name="help">What it does, in plain words.</param>
        /// <param name="offLabel">The printed name of the off position, such as <c>SECURE</c>.</param>
        /// <param name="onLabel">The printed name of the on position, such as <c>ENABLE SET</c>.</param>
        /// <param name="read">Reads the position (0 or 1); safe from any thread.</param>
        /// <param name="set">Moves it; runs on the machine thread.</param>
        public OperatorToggle(string name, string label, string help, string offLabel, string onLabel, OperatorSwitchRead read, OperatorSwitchSet set)
            : base(name, label, help, read, set)
        {
            OffLabel = offLabel ?? "OFF";
            OnLabel = onLabel ?? "ON";
        }

        /// <summary>
        /// Gets the printed name of the off position.
        /// </summary>
        public string OffLabel { get; }

        /// <summary>
        /// Gets the printed name of the on position.
        /// </summary>
        public string OnLabel { get; }

        /// <summary>
        /// Gets or sets the message given when the on position is chosen and the machine cannot
        /// honour it; null when it can. The switch then stays off.
        /// </summary>
        public string? OnRefusal { get; init; }

        /// <inheritdoc/>
        /// <remarks>Off with a refused on position: the switch cannot move.</remarks>
        public override string? InactiveReason => base.InactiveReason ?? (OnRefusal != null && Value == 0 ? OnRefusal : null);

        /// <inheritdoc/>
        public override string Kind => "toggle";

        /// <inheritdoc/>
        public override string ValuesHelp => "off or on (" + OffLabel + " or " + OnLabel + ").";

        /// <inheritdoc/>
        public override string Format(ulong value) => value != 0 ? "on" : "off";

        /// <inheritdoc/>
        public override bool TryParse(string text, out ulong value)
        {
            value = 0;
            if (text == "0" || string.Equals(text, "off", StringComparison.OrdinalIgnoreCase) || string.Equals(text, OffLabel, StringComparison.OrdinalIgnoreCase)) return true;
            value = 1;
            return text == "1" || string.Equals(text, "on", StringComparison.OrdinalIgnoreCase) || string.Equals(text, OnLabel, StringComparison.OrdinalIgnoreCase);
        }

        /// <inheritdoc/>
        protected override void CheckValue(ulong value)
        {
            if (value > 1) throw new ArgumentException("The " + Name + " switch is 0 (off) or 1 (on).", nameof(value));
            if (value == 1 && OnRefusal != null) throw new InvalidOperationException(OnRefusal);
        }
    }
}
