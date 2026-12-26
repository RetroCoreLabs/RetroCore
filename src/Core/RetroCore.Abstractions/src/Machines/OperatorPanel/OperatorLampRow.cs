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
    /// A row of lamps showing bits of one panel value: an address, a register, a storage word.
    /// </summary>
    /// <remarks>
    /// <para>The row reads its value from <see cref="OperatorPanelValues"/> by index
    /// (<see cref="Source"/>); the machine decides what the value is and samples it on its own
    /// thread. Each lamp shows one bit of the value, or stays dark (a parity lamp the machine
    /// keeps no parity for, a lamp that would need microcode state).</para>
    /// <para>A roller row (System/360 Model 50 and 65) names the rotary switch that turns its
    /// legend (<see cref="Roller"/>) and gives one legend line per roller position
    /// (<see cref="Legends"/>); the machine changes what it samples into the value when the roller
    /// turns.</para>
    /// </remarks>
    public sealed class OperatorLampRow : OperatorPanelElement
    {
        /// <summary>Make a row of lamps, lamp 0 (the leftmost) showing the highest of <paramref name="lamps"/> bits.</summary>
        /// <param name="name">The name, such as <c>address</c>.</param>
        /// <param name="label">The text over the row.</param>
        /// <param name="help">What the row shows, in plain words.</param>
        /// <param name="source">The index of the panel value it shows.</param>
        /// <param name="lamps">The number of lamps, 1 to 64.</param>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="lamps"/> is not 1 to 64 or <paramref name="source"/> is negative.</exception>
        public OperatorLampRow(string name, string label, string help, int source, int lamps)
            : this(name, label, help, source, DefaultBits(lamps))
        {
        }

        /// <summary>Make a row of lamps with each lamp's bit given.</summary>
        /// <param name="name">The name.</param>
        /// <param name="label">The text over the row.</param>
        /// <param name="help">What the row shows, in plain words.</param>
        /// <param name="source">The index of the panel value it shows.</param>
        /// <param name="lampBits">For each lamp from the left, the bit of the value it shows (0 = lowest), or -1 for a lamp that stays dark.</param>
        /// <exception cref="ArgumentOutOfRangeException">When there are no lamps, more than 72, a bit outside 0-63, or the source is negative.</exception>
        public OperatorLampRow(string name, string label, string help, int source, int[] lampBits)
            : base(name, label, help)
        {
            ArgumentNullException.ThrowIfNull(lampBits);
            if (source < 0) throw new ArgumentOutOfRangeException(nameof(source), "A lamp row needs a panel value index of 0 or more.");
            if (lampBits.Length == 0 || lampBits.Length > 72) throw new ArgumentOutOfRangeException(nameof(lampBits), "A lamp row has 1 to 72 lamps.");
            for (int i = 0; i < lampBits.Length; i++)
            {
                if (lampBits[i] < -1 || lampBits[i] > 63) throw new ArgumentOutOfRangeException(nameof(lampBits), "A lamp shows bit 0 to 63, or -1 for a dark lamp.");
            }

            Source = source;
            LampBits = lampBits;
        }

        /// <summary>
        /// Gets the index of the panel value the row shows.
        /// </summary>
        public int Source { get; }

        /// <summary>
        /// Gets, for each lamp from the left, the bit of the value it shows, or -1 for a dark lamp.
        /// </summary>
        public int[] LampBits { get; }

        /// <summary>
        /// Gets the number of lamps.
        /// </summary>
        public int LampCount => LampBits.Length;

        /// <summary>
        /// Gets or sets after how many lamps a drawn panel leaves a small gap (4 for hex digits,
        /// 9 for a byte with its parity lamp); 0 for no gaps.
        /// </summary>
        public int GroupSize { get; init; }

        /// <summary>Gets the left edge of each lamp from <see cref="OperatorPanelElement.X"/> on an original panel, or null.</summary>
        public int[]? Offsets { get; init; }

        /// <summary>Gets the printed legend of each roller position on an original panel, or null.</summary>
        public OperatorRollerLegend[]? RollerLegends { get; init; }

        /// <summary>
        /// Gets or sets a short label under each lamp (bit numbers or names), or null for none.
        /// </summary>
        public string[]? BitLabels { get; init; }

        /// <summary>
        /// Gets or sets the name of the rotary switch that turns this row's legend (a roller), or
        /// null for a fixed row.
        /// </summary>
        public string? Roller { get; init; }

        /// <summary>
        /// Gets or sets one legend line per roller position, as printed on the roller; null for a fixed row.
        /// </summary>
        public string[]? Legends { get; init; }

        /// <summary>
        /// Gets or sets the colour of the lit lamps.
        /// </summary>
        public OperatorLampColour Colour { get; init; } = OperatorLampColour.WarmWhite;

        /// <summary>
        /// The bits lamps show by default: lamp 0 the highest bit.
        /// </summary>
        /// <param name="lamps">The number of lamps.</param>
        /// <returns>The bit of each lamp.</returns>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="lamps"/> is not 1 to 64.</exception>
        private static int[] DefaultBits(int lamps)
        {
            if (lamps < 1 || lamps > 64) throw new ArgumentOutOfRangeException(nameof(lamps), "A lamp row shows 1 to 64 bits.");
            int[] bits = new int[lamps];
            for (int i = 0; i < lamps; i++) bits[i] = lamps - 1 - i;
            return bits;
        }
    }
}
