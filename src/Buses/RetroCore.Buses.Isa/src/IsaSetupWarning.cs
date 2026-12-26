//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// A warning about a card list, in plain words: two cards that clash, a card that does not
    /// fit its slot's width, a setting for a serial port a card does not have.
    /// </summary>
    /// <remarks>
    /// A warning never stops a card list from being saved or used (decision D4 of the ISA
    /// design). <see cref="IsaCardSetup.FindWarnings"/> builds them.
    /// </remarks>
    public sealed class IsaSetupWarning
    {
        /// <summary>
        /// Describes a warning.
        /// </summary>
        /// <param name="slot">
        /// The slot the warning is about, from 1.
        /// </param>
        /// <param name="otherSlot">
        /// The second slot of a clash, or 0 when the warning is about one slot.
        /// </param>
        /// <param name="text">
        /// The warning in plain words.
        /// </param>
        public IsaSetupWarning(int slot, int otherSlot, string text)
        {
            Slot = slot;
            OtherSlot = otherSlot;
            Text = text ?? string.Empty;
        }

        /// <summary>
        /// Gets the slot the warning is about, from 1.
        /// </summary>
        public int Slot { get; }

        /// <summary>
        /// Gets the second slot of a clash, or 0.
        /// </summary>
        public int OtherSlot { get; }

        /// <summary>
        /// Gets the warning in plain words.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets whether the warning is about a slot, as its first or its second slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool IsAbout(int slot) => Slot == slot || OtherSlot == slot;
    }
}
