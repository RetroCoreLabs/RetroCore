//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The processor of the Blizzard 1230 IV has a crystal of its own, and reaches the memory of the card without the board.
    internal sealed class Blizzard1230Clock : ProcessorCrystalClock
    {
        // phase5, "Blizzard 1230-IV Turbo Board User's Manual", 1995.
        public const int ProcessorHz = 50_000_000;

        // Everything from here on is memory of the card.
        private const uint EndOfBoard = 0x01000000;
        private const uint Kickstart = 0xF80000;

        private readonly Blizzard1230Card _card;

        public Blizzard1230Clock(DeviceScheduler scheduler, IBusArbiter board, Blizzard1230Card card)
            : base(scheduler, board, ProcessorHz)
        {
            _card = card;
        }

        // ASSUMPTION: the memory of the card never makes the processor wait. No source was found.
        protected override int WaitForOwn(uint address) => address >= EndOfBoard || (address >= Kickstart && _card.IsKickstartInMemory) ? 0 : OnTheBoard;
    }
}
