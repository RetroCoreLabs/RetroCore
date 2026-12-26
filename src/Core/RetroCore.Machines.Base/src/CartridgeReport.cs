//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Everything a host can say about a machine's cartridge slot and the cartridge in it.
    /// </summary>
    /// <remarks>
    /// Built by <see cref="CartridgeInspection.Describe"/>. The slot facts come from the machine's
    /// <see cref="CartridgeSupportAttribute"/> and <see cref="ICartridgeMachine"/>; the cartridge facts
    /// come from <see cref="CartridgeInfo.Details"/>, which each machine fills from what it parsed.
    /// </remarks>
    public sealed class CartridgeReport
    {
        /// <summary>
        /// Initializes a new <see cref="CartridgeReport"/>.
        /// </summary>
        /// <param name="hasSlot">
        /// Whether the machine has a cartridge slot the host can use.
        /// </param>
        /// <param name="slot">
        /// The slot facts, in display order.
        /// </param>
        /// <param name="current">
        /// The inserted cartridge, or <c>null</c> when the slot is empty or absent.
        /// </param>
        public CartridgeReport(bool hasSlot, IReadOnlyList<CartridgeDetail> slot, CartridgeInfo? current)
        {
            HasSlot = hasSlot;
            Slot = slot;
            Current = current;
        }

        /// <summary>
        /// Gets a value indicating whether the machine has a cartridge slot the host can use.
        /// </summary>
        public bool HasSlot { get; }

        /// <summary>
        /// Gets the slot facts: accepted file types, hot-swap, reset, and built-ins.
        /// </summary>
        public IReadOnlyList<CartridgeDetail> Slot { get; }

        /// <summary>
        /// Gets the inserted cartridge, or <c>null</c> when none is in the slot.
        /// </summary>
        public CartridgeInfo? Current { get; }
    }
}
