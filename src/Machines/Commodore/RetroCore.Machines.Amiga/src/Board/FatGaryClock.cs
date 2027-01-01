//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.Amiga.Board
{
    // The 68030 of an Amiga 3000 or 4000/030 runs at 25 MHz, half of a crystal of its own (amiga-internals, machines/a3000 and
    // machines/a4000). RAMSEY and Fat Gary give it the fast memory and the ROM without the chips' bus.
    internal sealed class FatGaryClock : ProcessorCrystalClock
    {
        public const int ProcessorHz = 25_000_000;

        // A 68060 in the slot of the Amiga 4000: twice the clock of the board.
        public const int FastProcessorHz = 2 * ProcessorHz;

        // The fast memory of the board ends before this address.
        public const uint EndOfFastMemory = 0x08000000;
        public const uint LowestFastMemory = 0x07000000;

        private const uint EndOfBoard = 0x01000000;
        private const uint Kickstart = 0xF80000;

        // Chip memory lies below, memory of Zorro II cards between the two, and from the second on come the registers and the
        // I/O cards, up to the ROM.
        private const uint EndOfChipMemory = 0x200000;
        private const uint EndOfCardMemory = 0xA00000;

        private const int ShortestCycle = 2;

        // The cycles below are in clocks of the board, 25 MHz.
        // RAMSEY's plain cycle (A3000+ System Specification, section 2.2.2). Its burst and page-detect modes are
        // not counted.
        private const int FastMemoryCycle = 5;

        // ASSUMPTION: the jumper J151 stands on 200 ns, five clocks. The other place is 160 ns.
        private const int RomCycle = 5;

        // The waits in clocks of the processor: the memory is no faster when the processor is.
        private readonly int _fastMemoryWaits;
        private readonly int _romWaits;

        public FatGaryClock(DeviceScheduler scheduler, IBusArbiter board, int processorHz)
            : base(scheduler, board, processorHz)
        {
            int clocksPerBoardClock = processorHz / ProcessorHz;
            _fastMemoryWaits = (FastMemoryCycle * clocksPerBoardClock) - ShortestCycle;
            _romWaits = (RomCycle * clocksPerBoardClock) - ShortestCycle;
        }

        // The board pulls CIIN for what must be read from the chips each time. Buster does it for Zorro II I/O and not for
        // Zorro II memory (amiga-internals, chips/buster). ASSUMPTION: Fat Gary does it for the registers, and for data
        // in chip memory, which the chips write too. Its part of the line is in no document that was found.
        public override bool MayCache(uint address, bool isInstruction)
        {
            if (address < EndOfChipMemory) return isInstruction;
            return address < EndOfCardMemory || address >= Kickstart;
        }

        protected override int WaitForOwn(uint address)
        {
            if (address >= EndOfBoard) return address >= LowestFastMemory && address < EndOfFastMemory ? _fastMemoryWaits : 0;
            return address >= Kickstart ? _romWaits : OnTheBoard;
        }
    }
}
