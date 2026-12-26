//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One card as the clash check sees it: the slot it is in (or is meant for), its name, and
    /// what it claims. Built before or after the card is installed.
    /// </summary>
    public sealed class IsaCardPlan
    {
        /// <summary>
        /// Describes a card for the clash check.
        /// </summary>
        /// <param name="slotNumber">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="cardName">
        /// The card's name as a person knows it.
        /// </param>
        /// <param name="resources">
        /// What the card claims for its jumper settings.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="resources"/> is null.
        /// </exception>
        public IsaCardPlan(int slotNumber, string cardName, IsaResources resources)
        {
            SlotNumber = slotNumber;
            CardName = cardName ?? string.Empty;
            Resources = resources ?? throw new ArgumentNullException(nameof(resources));
        }

        /// <summary>
        /// Gets the slot's number, from 1.
        /// </summary>
        public int SlotNumber { get; }

        /// <summary>
        /// Gets the card's name.
        /// </summary>
        public string CardName { get; }

        /// <summary>
        /// Gets what the card claims.
        /// </summary>
        public IsaResources Resources { get; }
    }
}
