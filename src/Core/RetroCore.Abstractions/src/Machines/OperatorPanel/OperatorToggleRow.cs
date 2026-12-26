//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// A row of toggle switches that together give one value: the address or data switches.
    /// </summary>
    /// <remarks>
    /// Switch 0 (the leftmost) is the highest bit. Text values are hexadecimal (<c>1A2B</c>, with
    /// or without <c>0x</c>).
    /// </remarks>
    public sealed class OperatorToggleRow : OperatorSwitch
    {
        /// <summary>Make a row of toggles.</summary>
        /// <param name="name">The command name, such as <c>address</c>.</param>
        /// <param name="label">The text over the row.</param>
        /// <param name="help">What it does, in plain words.</param>
        /// <param name="bits">The number of switches, 1 to 64.</param>
        /// <param name="read">Reads the value; safe from any thread.</param>
        /// <param name="set">Sets it; runs on the machine thread.</param>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="bits"/> is not 1 to 64.</exception>
        public OperatorToggleRow(string name, string label, string help, int bits, OperatorSwitchRead read, OperatorSwitchSet set)
            : base(name, label, help, read, set)
        {
            if (bits < 1 || bits > 64) throw new ArgumentOutOfRangeException(nameof(bits), "A row of toggles has 1 to 64 switches.");
            Bits = bits;
        }

        /// <summary>
        /// Gets the number of switches.
        /// </summary>
        public int Bits { get; }

        /// <summary>
        /// Gets the largest value the row gives.
        /// </summary>
        public ulong Mask => Bits == 64 ? ulong.MaxValue : (1ul << Bits) - 1;

        /// <summary>
        /// Gets or sets after how many switches a drawn panel leaves a gap and changes the colour
        /// group (4 for hex digits); 0 for none.
        /// </summary>
        public int GroupSize { get; init; } = 4;

        /// <summary>Gets the left edge of each switch from <see cref="OperatorPanelElement.X"/> on an original panel, or null.</summary>
        public int[]? Offsets { get; init; }

        /// <summary>Gets how far below <see cref="OperatorPanelElement.Y"/> each switch is on an original panel, or null for none.</summary>
        public int[]? OffsetsDown { get; init; }

        /// <summary>
        /// Gets or sets the number printed over the leftmost switch (System/360 Model 50 numbers its
        /// address switches 8-31, for example).
        /// </summary>
        public int FirstNumber { get; init; }

        /// <inheritdoc/>
        public override string Kind => "toggles";

        /// <inheritdoc/>
        public override string ValuesHelp => "a hex number of up to " + Bits.ToString(CultureInfo.InvariantCulture) + " bits.";

        /// <inheritdoc/>
        public override string Format(ulong value) => value.ToString("X" + ((Bits + 3) / 4).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        public override bool TryParse(string text, out ulong value)
        {
            string t = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.Substring(2) : text;
            return ulong.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) && t.Length > 0;
        }

        /// <inheritdoc/>
        protected override void CheckValue(ulong value)
        {
            if ((value & ~Mask) != 0) throw new ArgumentException("The " + Name + " switches give " + Bits.ToString(CultureInfo.InvariantCulture) + " bits; " + value.ToString("X", CultureInfo.InvariantCulture) + " is too large.", nameof(value));
        }
    }
}
