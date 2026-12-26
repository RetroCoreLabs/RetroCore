//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The ROM images found for a card's ROM slots (<see cref="IsaCardRomAttribute"/>), handed to
    /// <see cref="IIsaCard.Install"/>.
    /// </summary>
    /// <remarks>
    /// The machine fills it before it puts the card in a slot: for each slot it looks for the
    /// file named by the attribute under <see cref="SlotName"/>, in the overrides, in its own ROM
    /// folder and then in the folder shared by the PC cards, each with its subfolders (ISA design,
    /// section 3). A card without ROM slots gets <see cref="Empty"/>.
    /// </remarks>
    public sealed class IsaCardRoms
    {
        private readonly Dictionary<string, byte[]> _images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The name of the folder, under the folder that holds every machine's own folder, whose
        /// <c>ROMs</c> folder (and the folders under it) is searched for card ROMs after the
        /// machine's own ROM folder, so one image serves every PC model (ISA design, decision D2).
        /// </summary>
        public const string SharedFolderName = "IsaCards";

        /// <summary>
        /// Gets a set with no ROMs in it, for a card that has no ROM slots.
        /// </summary>
        public static IsaCardRoms Empty => new IsaCardRoms();

        /// <summary>
        /// Gets the number of ROM images in the set.
        /// </summary>
        public int Count => _images.Count;

        /// <summary>
        /// Gets the name a card's ROM slot is found under: the card's id, a dot, and the slot's
        /// name (for example <c>sb20.dsp</c>).
        /// </summary>
        /// <param name="cardId">
        /// The card's id (<see cref="IsaCardAttribute.Id"/>).
        /// </param>
        /// <param name="slot">
        /// The slot's name (<see cref="IsaCardRomAttribute.Slot"/>).
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public static string SlotName(string cardId, string slot)
        {
            return cardId + "." + slot;
        }

        /// <summary>
        /// Puts the image of one ROM slot in the set.
        /// </summary>
        /// <param name="slot">
        /// The slot's name, as in <see cref="IsaCardRomAttribute.Slot"/>.
        /// </param>
        /// <param name="image">
        /// The ROM's bytes.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="slot"/> or <paramref name="image"/> is null.
        /// </exception>
        public void Add(string slot, byte[] image)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _images[slot] = image ?? throw new ArgumentNullException(nameof(image));
        }

        /// <summary>
        /// Gets the image of one ROM slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's name.
        /// </param>
        /// <param name="image">
        /// The ROM's bytes, or null when none was found.
        /// </param>
        /// <returns>
        /// True when the set holds an image for <paramref name="slot"/>.
        /// </returns>
        public bool TryGet(string slot, out byte[]? image)
        {
            return _images.TryGetValue(slot, out image);
        }
    }
}
