//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Finds a card of a type so it can be asked what it claims for some jumper settings
    /// (<see cref="IIsaCardMachine.GetCardForPlanning"/>).
    /// </summary>
    /// <param name="cardId">
    /// The card's id.
    /// </param>
    /// <returns>
    /// The card, or null when there is none of that type.
    /// </returns>
    public delegate IIsaCard? IsaCardResolver(string cardId);
}
