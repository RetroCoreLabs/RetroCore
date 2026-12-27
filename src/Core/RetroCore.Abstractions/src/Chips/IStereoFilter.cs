//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// A filter on a board that the sound passes after it has left the chip.
    /// </summary>
    public interface IStereoFilter
    {
        /// <summary>
        /// Takes the next sample of each side and puts the filtered one in its place. A chip with one
        /// output gives the same sample for both sides, and the left result is used.
        /// </summary>
        /// <param name="left">
        /// The left sample.
        /// </param>
        /// <param name="right">
        /// The right sample.
        /// </param>
        void Process(ref float left, ref float right);
    }
}
