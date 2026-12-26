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
    /// What the card catalogue knows about one card type, read from its attributes without
    /// building the card.
    /// </summary>
    public sealed class IsaCardInfo
    {
        /// <summary>
        /// Reads the attributes of a card type.
        /// </summary>
        /// <param name="cardType">
        /// The card's class.
        /// </param>
        /// <param name="identity">
        /// Its <see cref="IsaCardAttribute"/>.
        /// </param>
        public IsaCardInfo(Type cardType, IsaCardAttribute identity)
        {
            CardType = cardType;
            Identity = identity;
            Jumpers = IsaJumperSettings.GetJumpers(cardType);
            Attribute[] found = Attribute.GetCustomAttributes(cardType, typeof(IsaCardRomAttribute), false);
            IsaCardRomAttribute[] roms = new IsaCardRomAttribute[found.Length];
            for (int i = 0; i < found.Length; i++)
            {
                roms[i] = (IsaCardRomAttribute)found[i];
            }
            Roms = roms;
        }

        /// <summary>
        /// Gets the card's class.
        /// </summary>
        public Type CardType { get; }

        /// <summary>
        /// Gets the card's identity: id, name, maker, width.
        /// </summary>
        public IsaCardAttribute Identity { get; }

        /// <summary>
        /// Gets the card's jumpers, in the order they are declared.
        /// </summary>
        public IsaJumperAttribute[] Jumpers { get; }

        /// <summary>
        /// Gets the card's ROM slots.
        /// </summary>
        public IsaCardRomAttribute[] Roms { get; }

        /// <summary>
        /// Gets whether the card fits a slot of the given width.
        /// </summary>
        /// <param name="slotWidth">
        /// The slot's width.
        /// </param>
        /// <returns>
        /// True unless the card is 16-bit and the slot 8-bit.
        /// </returns>
        public bool FitsSlot(IsaSlotWidth slotWidth)
        {
            return !(Identity.Width == IsaSlotWidth.Bits16 && slotWidth == IsaSlotWidth.Bits8);
        }
    }
}
