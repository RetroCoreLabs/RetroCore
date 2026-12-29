//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Compares the screen card settings a Sun shows with the cards that are in it.
    /// </summary>
    internal static class SunScreenSlotCheck
    {
        /// <summary>
        /// Checks that a new machine holds the cards its settings give as standard, and that the slots
        /// are the ones expected.
        /// </summary>
        /// <param name="machine">
        /// A machine built the way a host builds it.
        /// </param>
        /// <param name="slots">
        /// The slot numbers a user can choose a card for.
        /// </param>
        public static void TheStandardCardsAreThoseOfTheSettings(MachineBase machine, params int[] slots)
        {
            List<string> expected = new List<string>();
            List<int> found = new List<int>();
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machine.GetType());
            for (int i = 0; i < options.Count; i++)
            {
                string name = options[i].Name;
                if (!name.StartsWith("slot", System.StringComparison.Ordinal)) continue;
                found.Add(int.Parse(name.AsSpan(4)));
                string? card = options[i].Default switch { "cgthree" => "cgthree", "turbogx+" => "TurboGX+", "empty" => null, _ => "?" };
                if (card != null) expected.Add($"{card} (slot {name.AsSpan(4)})");
            }
            found.Sort();
            Assert.That(found, Is.EqualTo(slots), "the slots with a setting");

            List<string> cards = new List<string>();
            IMultiDisplayMachine screens = (IMultiDisplayMachine)machine;
            for (int i = 0; i < screens.Displays.Count; i++)
            {
                string name = screens.ScreenName(i)!;
                if (name.Contains("(slot ", System.StringComparison.Ordinal)) cards.Add(name);
            }
            Assert.That(cards, Is.EquivalentTo(expected), "the cards in a new machine");
        }

        /// <summary>
        /// Counts the dots of the text and the logo: every dot that has another colour than the bottom
        /// right corner.
        /// </summary>
        /// <remarks>
        /// Not the top left corner: the boot PROM tests a frame buffer with four coloured dots there, and
        /// on a screen it does not write on they stay.
        /// </remarks>
        /// <param name="display">
        /// The screen.
        /// </param>
        /// <returns>
        /// The number of dots.
        /// </returns>
        public static int DrawnDots(IDisplayChip display)
        {
            uint[]? pixels = display.GetDisplayBuffer();
            if (pixels == null) return 0;
            int count = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != pixels[^1]) count++;
            }
            return count;
        }
    }
}
