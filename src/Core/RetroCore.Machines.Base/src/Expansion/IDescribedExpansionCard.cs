//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// An <see cref="IExpansionCard"/> that can say what it is: its kind, size and where it maps.
    /// </summary>
    /// <remarks>
    /// Optional, so existing cards keep compiling. A machine's cartridge port passes the details of
    /// the card in it to <see cref="CartridgeInfo"/>, and every host shows them through
    /// <see cref="CartridgeInspection"/> without knowing the card's class. A card describes only what
    /// it was built with or wired; it never guesses.
    /// </remarks>
    public interface IDescribedExpansionCard : IExpansionCard
    {
        /// <summary>
        /// Adds the card's details to <paramref name="details"/>, in display order.
        /// </summary>
        /// <param name="details">
        /// The list to add to; the card appends and never clears it, so a port can put its own rows
        /// before or after.
        /// </param>
        void Describe(List<CartridgeDetail> details);
    }
}
