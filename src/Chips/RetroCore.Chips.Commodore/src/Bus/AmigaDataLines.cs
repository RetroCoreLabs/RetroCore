//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Bus
{
    /// <summary>
    /// What was last on the data lines between the chips and the chip memory. A register that no chip
    /// answers for gets this word (not in the Commodore manuals).
    /// </summary>
    /// <remarks>
    /// Public fields: they are written in every memory slot.
    /// </remarks>
    public sealed class AmigaDataLines
    {
        /// <summary>
        /// The last word a chip moved, or the processor moved to or from a register.
        /// </summary>
        public ushort Word;

        /// <summary>
        /// True when a chip moves a word in the present memory slot. A refresh slot moves none.
        /// </summary>
        public bool ChipHasSlot;

        /// <summary>
        /// True when a chip moved a word in the slot before the present one.
        /// </summary>
        public bool ChipHadSlotBefore;
    }
}
