//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The processor of the Blizzard 1230 IV has a crystal of its own, 50 MHz, and the chips keep theirs. The scheduler
    // counts clocks of the board. This turns the clocks of the one into the other without losing any, and makes the
    // processor wait when it goes to the board.
    internal sealed class Blizzard1230Clock : ICpuAccessClock
    {
        // phase5, "Blizzard 1230-IV Turbo Board User's Manual", 1995.
        public const int ProcessorHz = 50_000_000;

        // Everything from here on is memory of the card.
        private const uint EndOfBoard = 0x01000000;
        private const uint Kickstart = 0xF80000;

        // ASSUMPTION: the card does a bus cycle of the 68EC020 for the processor, from the next clock of the board on:
        // three clocks, with the data after the second. No source was found for what it really does. That the memory
        // of the card never makes the processor wait is assumed too.
        private const int BoardClocksBeforeData = 2;
        private const int BoardClocksAfterData = 1;

        private readonly DeviceScheduler _scheduler;
        private readonly IBusArbiter _board;
        private readonly Blizzard1230Card _card;
        private readonly long _boardHz;

        // Time the processor has counted and the scheduler has not. One processor clock is _boardHz of it, one clock
        // of the board is ProcessorHz of it.
        private long _ahead;

        public Blizzard1230Clock(DeviceScheduler scheduler, IBusArbiter board, Blizzard1230Card card)
        {
            _scheduler = scheduler;
            _board = board;
            _card = card;
            _boardHz = (long)scheduler.CpuClockSpeed;
        }

        // The chips are brought up to now only when the processor goes to them, or when its instruction ends.
        public int BeforeAccess(int clocks, uint address, bool isWrite)
        {
            _ahead += clocks * _boardHz;
            if (IsOnCard(address)) return 0;

            CatchUp();
            int boardClocks = BoardClocksBeforeData + (_ahead > 0 ? 1 : 0);
            _scheduler.ProcessTicks(boardClocks);
            int wait = _board.RequestBus(address, isWrite);
            while (wait > 0)
            {
                _scheduler.ProcessTicks(wait);
                boardClocks += wait;
                wait = _board.RequestBus(address, isWrite);
            }
            return Pass(boardClocks, BoardClocksAfterData);
        }

        public void AfterInstruction(int clocks)
        {
            _ahead += clocks * _boardHz;
            CatchUp();
        }

        public bool Is32BitsWide(uint address) => IsOnCard(address) || _board.Is32BitsWide(address);

        public int WhileWaiting(int most)
        {
            CatchUp();
            long mostOfBoard = System.Math.Max(1, most * _boardHz / ProcessorHz);
            int boardClocks = (int)System.Math.Clamp(_scheduler.NextDueTick - _scheduler.CurrentTick, 1, mostOfBoard);
            _scheduler.ProcessTicks(boardClocks);
            return Pass(boardClocks, 0);
        }

        private bool IsOnCard(uint address) => address >= EndOfBoard || (address >= Kickstart && _card.IsKickstartInMemory);

        private void CatchUp()
        {
            if (_ahead < ProcessorHz) return;
            long boardClocks = System.Math.DivRem(_ahead, ProcessorHz, out _ahead);
            _scheduler.ProcessTicks((int)boardClocks);
        }

        // The scheduler has done this many clocks of the board, and is to do some more. Gives the whole clocks of the
        // processor that this takes.
        private int Pass(int done, int toCome)
        {
            long time = ((long)(done + toCome) * ProcessorHz) - _ahead;
            long clocks = (time + _boardHz - 1) / _boardHz;
            _ahead += (clocks * _boardHz) - ((long)done * ProcessorHz);
            return (int)clocks;
        }
    }
}
