//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Common;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Every ISA card type found in the loaded packages: each public, non-abstract class that
    /// implements <see cref="IIsaCard"/> and carries <see cref="IsaCardAttribute"/>.
    /// </summary>
    /// <remarks>
    /// Cards are found the way machines are, by their attribute (ISA design, section 4). A slot's
    /// dropdown lists the cards that fit its width (<see cref="CardsForSlot"/>).
    /// </remarks>
    public sealed class IsaCardCatalogue
    {
        private readonly List<IsaCardInfo> _cards = new List<IsaCardInfo>();

        /// <summary>
        /// Gets the number of card types found.
        /// </summary>
        public int Count => _cards.Count;

        /// <summary>
        /// Gets one card type by its position.
        /// </summary>
        /// <param name="index">
        /// 0 to <see cref="Count"/> minus 1.
        /// </param>
        /// <returns>
        /// The card type.
        /// </returns>
        public IsaCardInfo this[int index] => _cards[index];

        /// <summary>
        /// Builds a catalogue of the card types in every assembly loaded now.
        /// </summary>
        /// <returns>
        /// The catalogue.
        /// </returns>
        public static IsaCardCatalogue FromLoadedAssemblies()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                catalogue.Scan(assemblies[i]);
            }
            return catalogue;
        }

        /// <summary>
        /// Adds the card types of one assembly. An assembly scanned twice adds nothing new.
        /// </summary>
        /// <param name="assembly">
        /// The assembly.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="assembly"/> is null.
        /// </exception>
        public void Scan(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // Some types could not be loaded (a missing dependency); the rest are still cards.
                Logger.Log("[ISA] " + assembly.GetName().Name + ": some types could not be loaded while looking for ISA cards: " + ex.Message,
                    Logger.LogLevel.Warning);
                types = ex.Types;
            }
            for (int i = 0; i < types.Length; i++)
            {
                Type? type = types[i];
                if (type == null || !type.IsClass || type.IsAbstract || !type.IsPublic || !typeof(IIsaCard).IsAssignableFrom(type))
                {
                    continue;
                }
                IsaCardAttribute? identity = IsaBus.GetCardAttribute(type);
                if (identity == null || Contains(type))
                {
                    continue;
                }
                _cards.Add(new IsaCardInfo(type, identity));
            }
        }

        /// <summary>
        /// Finds a card type by its id.
        /// </summary>
        /// <param name="id">
        /// The id from <see cref="IsaCardAttribute.Id"/> (upper or lower case).
        /// </param>
        /// <returns>
        /// The card type, or null when none has that id.
        /// </returns>
        public IsaCardInfo? Find(string id)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (string.Equals(_cards[i].Identity.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return _cards[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Gets the card types that fit a slot of the given width.
        /// </summary>
        /// <param name="slotWidth">
        /// The slot's width.
        /// </param>
        /// <returns>
        /// The card types, in the order they were found.
        /// </returns>
        public List<IsaCardInfo> CardsForSlot(IsaSlotWidth slotWidth)
        {
            List<IsaCardInfo> fits = new List<IsaCardInfo>();
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].FitsSlot(slotWidth))
                {
                    fits.Add(_cards[i]);
                }
            }
            return fits;
        }

        // True when the type is in the catalogue already.
        private bool Contains(Type type)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].CardType == type) return true;
            }
            return false;
        }
    }
}
