//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// One register's access-width rule, as byte offsets from the chip's start address.
    /// </summary>
    /// <remarks>
    /// Built from <see cref="ChipRegisterAccessWidthAttribute"/> by
    /// <see cref="ChipRegisterInspection.GetAccessWidthRules"/>.
    /// </remarks>
    public readonly struct AccessWidthRule
    {
        /// <summary>
        /// First byte offset of the register.
        /// </summary>
        public readonly ulong FirstOffset;

        /// <summary>
        /// Last byte offset of the register (inclusive).
        /// </summary>
        public readonly ulong LastOffset;

        /// <summary>
        /// The access widths the register takes.
        /// </summary>
        public readonly AccessWidths Accepted;

        /// <summary>
        /// Build a rule.
        /// </summary>
        /// <param name="firstOffset">
        /// First byte offset of the register.
        /// </param>
        /// <param name="lastOffset">
        /// Last byte offset of the register (inclusive).
        /// </param>
        /// <param name="accepted">
        /// The access widths the register takes.
        /// </param>
        public AccessWidthRule(ulong firstOffset, ulong lastOffset, AccessWidths accepted)
        {
            FirstOffset = firstOffset;
            LastOffset = lastOffset;
            Accepted = accepted;
        }
    }
}
