//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// One position of a rotary switch.
    /// </summary>
    public sealed class OperatorRotaryPosition
    {
        /// <summary>Make a position.</summary>
        /// <param name="name">The command name of the position, one word such as <c>process</c>.</param>
        /// <param name="label">The text printed at the position, such as <c>PROCESS</c>.</param>
        /// <param name="help">What it does, in plain words.</param>
        /// <exception cref="ArgumentException">When the name is empty or holds a space.</exception>
        public OperatorRotaryPosition(string name, string label, string help)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf(' ') >= 0) throw new ArgumentException("A position name must be one word with no spaces.", nameof(name));
            Name = name;
            Label = string.IsNullOrEmpty(label) ? name : label;
            Help = help ?? string.Empty;
        }

        /// <summary>
        /// Gets the command name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the printed text.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets what the position does.
        /// </summary>
        public string Help { get; }

        /// <summary>
        /// Gets or sets the message given when this position is chosen and the machine cannot honour
        /// it (it needs microcode or circuits the emulator does not have); null when it can. The
        /// switch then stays where it was.
        /// </summary>
        public string? Refusal { get; init; }

        /// <summary>Gets the text on the face of an original panel (line feeds allowed), or null for <see cref="Label"/>.</summary>
        public string? FaceText { get; init; }

        /// <summary>Gets where the pointer of an original panel's knob points, degrees clockwise from the top.</summary>
        public int Angle { get; init; }
    }

    /// <summary>
    /// A rotary switch with named positions: rate, storage select, address compare, a load-unit
    /// dial, a roller.
    /// </summary>
    /// <remarks>
    /// The value is the index of the position. Text values: the position's name, its label, or its
    /// index. A position with a <see cref="OperatorRotaryPosition.Refusal"/> is drawn but refused.
    /// </remarks>
    public sealed class OperatorRotary : OperatorSwitch
    {
        /// <summary>Make a rotary switch.</summary>
        /// <param name="name">The command name.</param>
        /// <param name="label">The text over the switch.</param>
        /// <param name="help">What it does, in plain words.</param>
        /// <param name="positions">The positions, in turning order.</param>
        /// <param name="read">Reads the position index; safe from any thread.</param>
        /// <param name="set">Turns it; runs on the machine thread.</param>
        /// <exception cref="ArgumentException">When there are fewer than two positions.</exception>
        public OperatorRotary(string name, string label, string help, OperatorRotaryPosition[] positions, OperatorSwitchRead read, OperatorSwitchSet set)
            : base(name, label, help, read, set)
        {
            if (positions == null || positions.Length < 2) throw new ArgumentException("A rotary switch has two or more positions.", nameof(positions));
            Positions = positions;
        }

        /// <summary>
        /// Gets the positions in turning order.
        /// </summary>
        public OperatorRotaryPosition[] Positions { get; }

        /// <summary>
        /// Gets or sets a value indicating whether a drawn panel shows it as a hex dial (a load-unit
        /// dial: a black knob in a numbered ring) rather than a pointer knob with labels.
        /// </summary>
        public bool IsDial { get; init; }

        /// <summary>Gets a value indicating whether an original panel has this switch as a lever: up is position 0 of a list read from the top.</summary>
        public bool IsLever { get; init; }

        /// <summary>Gets the left edge of a roller's card lines on an original panel; 0 when it has no card.</summary>
        public int CardX { get; init; }

        /// <summary>Gets the top edge of a roller's card lines.</summary>
        public int CardY { get; init; }

        /// <summary>Gets the card line before which a heading stands; 0 for none.</summary>
        public int CardBreak { get; init; }

        /// <summary>Gets the positions of a lever from the top; the index into <see cref="Positions"/>. Null for the list order.</summary>
        public int[]? LeverOrder { get; init; }

        /// <inheritdoc/>
        /// <remarks>Every other position refused: the switch cannot move; the first refusal says why.</remarks>
        public override string? InactiveReason
        {
            get
            {
                string? why = base.InactiveReason;
                if (why != null) return why;
                ulong now = Value;
                for (int i = 0; i < Positions.Length; i++)
                {
                    if ((ulong)i == now) continue;
                    if (Positions[i].Refusal == null) return null;
                    why ??= Positions[i].Refusal;
                }

                return why;
            }
        }

        /// <summary>
        /// The next position a turn reaches from the one the switch is at, past positions the
        /// machine refuses.
        /// </summary>
        /// <param name="back">True to turn back.</param>
        /// <returns>The position index; the present one when every other is refused.</returns>
        public int NextPosition(bool back)
        {
            int n = Positions.Length;
            int at = (int)Value;
            for (int i = 1; i < n; i++)
            {
                int p = (at + (back ? n - i : i)) % n;
                if (Positions[p].Refusal == null) return p;
            }

            return at;
        }

        /// <inheritdoc/>
        public override string Kind => "rotary";

        /// <inheritdoc/>
        public override string ValuesHelp
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < Positions.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Positions[i].Name);
                }

                return sb.Append('.').ToString();
            }
        }

        /// <inheritdoc/>
        public override string Format(ulong value) => value < (ulong)Positions.Length ? Positions[(int)value].Name : value.ToString(CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        public override bool TryParse(string text, out ulong value)
        {
            for (int i = 0; i < Positions.Length; i++)
            {
                if (string.Equals(text, Positions[i].Name, StringComparison.OrdinalIgnoreCase) || string.Equals(text, Positions[i].Label, StringComparison.OrdinalIgnoreCase))
                {
                    value = (ulong)i;
                    return true;
                }
            }

            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value < (ulong)Positions.Length;
        }

        /// <inheritdoc/>
        protected override void CheckValue(ulong value)
        {
            if (value >= (ulong)Positions.Length) throw new ArgumentException("The " + Name + " switch has positions 0 to " + (Positions.Length - 1).ToString(CultureInfo.InvariantCulture) + ".", nameof(value));
            string? refusal = Positions[(int)value].Refusal;
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
    }
}
