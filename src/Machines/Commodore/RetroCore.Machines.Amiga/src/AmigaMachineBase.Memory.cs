//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga
{
    // The memory of the Amiga 1200: chip memory, and fast memory of a card in the trapdoor. The chips cannot reach
    // the fast memory, so the processor never waits for it.
    public abstract partial class AmigaMachineBase
    {
        private const string ChipMemoryOption = "--chipram=";
        private const string FastMemoryOption = "--fastram=";

        // What Kickstart counts to, and what the real chips reach.
        private const int MostRealChipKilobytes = 2048;

        // $200000-$9FFFFF is all the room there is for cards with 24 address lines.
        private const int MostFastKilobytes = 8192;

        private FastMemoryCard[] _fastMemory = Array.Empty<FastMemoryCard>();
        private int _chipKilobytes = MostRealChipKilobytes;
        private int _fastKilobytes;

        private void PowerOnFastMemory()
        {
            for (int i = 0; i < _fastMemory.Length; i++) _fastMemory[i].PowerOff();
        }

        // True when there was an option for the memory or the processor card and the machine must start again. All are looked
        // at before anything is changed, because they depend on each other.
        private bool TakeTrapdoorOptions(string[] args)
        {
            ProcessorCardChoice card = _processorCard;
            int chip = _chipKilobytes;
            int fast = _fastKilobytes;
            bool hasFloatingPoint = _hasFloatingPoint;
            bool isFloatingPointAsked = false;
            bool found = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(ChipMemoryOption, StringComparison.Ordinal))
                {
                    string size = args[i].Substring(ChipMemoryOption.Length).Trim();
                    if (size != "2048" && size != "4096" && size != "8192")
                        throw new ArgumentException("--chipram must be 2048, 4096 or 8192, not " + size, nameof(args));
                    chip = int.Parse(size, CultureInfo.InvariantCulture);
                    found = true;
                }
                else if (args[i].StartsWith(FastMemoryOption, StringComparison.Ordinal))
                {
                    string size = args[i].Substring(FastMemoryOption.Length).Trim();
                    if (size != "0" && size != "1024" && size != "2048" && size != "4096" && size != "6144" && size != "8192")
                        throw new ArgumentException("--fastram must be 0, 1024, 2048, 4096, 6144 or 8192, not " + size, nameof(args));
                    fast = int.Parse(size, CultureInfo.InvariantCulture);
                    found = true;
                }
                else if (args[i].StartsWith(ProcessorCardOption, StringComparison.Ordinal))
                {
                    card = ReadProcessorCard(args[i].Substring(ProcessorCardOption.Length).Trim());
                    found = true;
                }
                else if (ReadFloatingPointOption(args[i], ref hasFloatingPoint))
                {
                    isFloatingPointAsked = true;
                    found = true;
                }
            }
            // Kickstart puts a card at the lowest free address from $200000. It cannot know of chip memory there.
            if (chip > MostRealChipKilobytes && fast != 0)
                throw new ArgumentException("More than 2 MB of chip memory leaves no room for fast memory: use --fastram=0 with --chipram=" + chip, nameof(args));
            if (card.IsFitted && fast != 0)
                throw new ArgumentException("There is one trapdoor: use --fastram=0 with a processor card, which has its own memory.", nameof(args));
            // It leaves with the card it sits on.
            if (!card.IsFitted && !isFloatingPointAsked) hasFloatingPoint = false;
            if (!card.IsFitted && hasFloatingPoint)
                throw new ArgumentException("The socket for the 68882 is on the processor card: use --cpucard with --fpu=68882.", nameof(args));
            if (!found) return false;
            RomSlotResult? cardRom = card.IsFitted && card != _processorCard ? BlizzardRom(card) : null;
            if (!card.IsFitted) RemoveProcessorCard();
            if (chip != _chipKilobytes) FitChipMemory(chip);
            if (fast != _fastKilobytes) FitFastMemory(fast);
            if (cardRom != null) FitProcessorCard(card, cardRom);
            _hasFloatingPoint = hasFloatingPoint;
            return true;
        }

        private void FitChipMemory(int kilobytes)
        {
            _board.FitChipRam(kilobytes * 1024);
            _timing.ChipRamBanks = (uint)kilobytes / 64;
            _chipKilobytes = kilobytes;
        }

        // Kickstart counts to 2 MB and no further. The rest is added to its list when it looks for cards for the first
        // time after a reset: then the list is made, and nothing has been put at the end of the memory yet.
        private void WaitForKickstartsMemoryList()
        {
            _board.Empty.NextCardAreaRead = _chipKilobytes > MostRealChipKilobytes ? () => KickstartMemoryList.AddChipMemory(_board.ChipRam) : null;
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
            _fastKilobytes = kilobytes;
        }
    }
}
