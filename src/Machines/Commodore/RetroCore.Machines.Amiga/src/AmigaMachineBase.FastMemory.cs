//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga
{
    // The fast memory of a card in the trapdoor of the Amiga 1200. The chips cannot reach it, so the
    // processor never waits for it.
    public abstract partial class AmigaMachineBase
    {
        private const string FastMemoryOption = "--fastram=";

        // $200000-$9FFFFF is all the room there is for cards with 24 address lines.
        private const int MostFastKilobytes = 8192;

        private FastMemoryCard[] _fastMemory = Array.Empty<FastMemoryCard>();

        private void PowerOnFastMemory()
        {
            for (int i = 0; i < _fastMemory.Length; i++) _fastMemory[i].PowerOff();
        }

        // True when the option was for this part and the machine must start again.
        private bool TakeFastMemoryOption(string option)
        {
            if (!option.StartsWith(FastMemoryOption, StringComparison.Ordinal)) return false;
            string size = option.Substring(FastMemoryOption.Length).Trim();
            if (size != "0" && size != "1024" && size != "2048" && size != "4096" && size != "6144" && size != "8192")
                throw new ArgumentException("--fastram must be 0, 1024, 2048, 4096, 6144 or 8192, not " + size, nameof(option));
            FitFastMemory(int.Parse(size, CultureInfo.InvariantCulture));
            return true;
        }

        // An Autoconfig card is a power of two in size, so 6 MB shows itself as 4 MB and 2 MB. The larger one
        // comes first: Kickstart gives a card the lowest free address that is a multiple of its size.
        // ASSUMPTION: the card tells the maker and product numbers of Commodore's own memory cards. The real trapdoor
        // cards have numbers of their makers; Kickstart looks only at the "add to the free memory" bit.
        private void FitFastMemory(int kilobytes)
        {
            FastMemoryCard[] cards = new FastMemoryCard[System.Numerics.BitOperations.PopCount((uint)kilobytes)];
            int next = 0;
            for (int size = MostFastKilobytes; next < cards.Length; size /= 2)
            {
                if ((kilobytes & size) == 0) continue;
                cards[next] = new FastMemoryCard(_board.Bus, "Fast RAM, " + (size / 1024) + " MB", size * 1024, A590Board.MemoryProduct);
                next++;
            }
            // First out of the slot: that takes the old memory off the bus.
            _board.Expansion.SetCards(cards);
            _fastMemory = cards;
        }
    }
}
