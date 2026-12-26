//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Two cards that claim the same port, address, interrupt line or DMA channel.
    /// </summary>
    /// <remarks>
    /// A clash is a warning, never a refusal (decision D4 of the ISA design): real PCs shared some
    /// lines, and a real clash must be reproducible. <see cref="Find"/> builds the list.
    /// </remarks>
    public sealed class IsaClash
    {
        // Builds a clash between two cards' resources.
        private IsaClash(IsaCardPlan first, IsaResource firstResource, IsaCardPlan second, IsaResource secondResource)
        {
            First = first;
            FirstResource = firstResource;
            Second = second;
            SecondResource = secondResource;
            Description = Describe();
        }

        /// <summary>
        /// Gets the card in the lower-numbered slot.
        /// </summary>
        public IsaCardPlan First { get; }

        /// <summary>
        /// Gets what the first card claims that the second card claims too.
        /// </summary>
        public IsaResource FirstResource { get; }

        /// <summary>
        /// Gets the card in the higher-numbered slot.
        /// </summary>
        public IsaCardPlan Second { get; }

        /// <summary>
        /// Gets what the second card claims that the first card claims too.
        /// </summary>
        public IsaResource SecondResource { get; }

        /// <summary>
        /// Gets the clash in plain words, naming both cards and their slots (for example
        /// <c>Slot 1 (Serial port) and slot 2 (Serial port) both use I/O ports 3F8h-3FFh.</c>).
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Finds every clash between the given cards: each pair of resources of two different
        /// cards that overlap.
        /// </summary>
        /// <param name="cards">
        /// The cards, fitted or planned.
        /// </param>
        /// <returns>
        /// The clashes, in slot order; empty when there are none.
        /// </returns>
        public static List<IsaClash> Find(IReadOnlyList<IsaCardPlan> cards)
        {
            List<IsaClash> clashes = new List<IsaClash>();
            for (int a = 0; a < cards.Count; a++)
            {
                for (int b = a + 1; b < cards.Count; b++)
                {
                    IsaCardPlan first = cards[a];
                    IsaCardPlan second = cards[b];
                    if (second.SlotNumber < first.SlotNumber)
                    {
                        IsaCardPlan swap = first;
                        first = second;
                        second = swap;
                    }
                    for (int i = 0; i < first.Resources.Count; i++)
                    {
                        IsaResource left = first.Resources[i];
                        for (int j = 0; j < second.Resources.Count; j++)
                        {
                            IsaResource right = second.Resources[j];
                            if (left.Overlaps(right))
                            {
                                clashes.Add(new IsaClash(first, left, second, right));
                            }
                        }
                    }
                }
            }
            return clashes;
        }

        // The plain-words text of the clash.
        private string Describe()
        {
            string firstText = "slot " + First.SlotNumber + " (" + First.CardName + ")";
            string secondText = "slot " + Second.SlotNumber + " (" + Second.CardName + ")";
            string a = FirstResource.Describe();
            string b = SecondResource.Describe();
            string text = a == b
                ? firstText + " and " + secondText + " both use " + a + "."
                : firstText + " uses " + a + " and " + secondText + " uses " + b + ", which overlap.";
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
    }
}
