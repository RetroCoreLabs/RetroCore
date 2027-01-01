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
    // A processor with a crystal of its own, while the chips keep theirs. The scheduler counts clocks of the board. This
    // turns the clocks of the one into the other without losing any, and makes the processor wait when it goes to the board.
    internal abstract class ProcessorCrystalClock : ICpuAccessClock
    {
        // What WaitForOwn answers for an address on the board's bus.
        protected const int OnTheBoard = -1;

        // ASSUMPTION: the board does a bus cycle of the 68EC020 for the processor, from its next clock on: three clocks,
        // with the data after the second. No source was found for what the real machines do.
        private const int BoardClocksBeforeData = 2;
        private const int BoardClocksAfterData = 1;

        private readonly DeviceScheduler _scheduler;
        private readonly IBusArbiter _board;
        private readonly long _processorHz;
        private readonly long _boardHz;

        // Time the processor has counted and the scheduler has not. One processor clock is _boardHz of it, one clock
        // of the board is _processorHz of it.
        private long _ahead;

        protected ProcessorCrystalClock(DeviceScheduler scheduler, IBusArbiter board, int processorHz)
        {
            _scheduler = scheduler;
            _board = board;
            _processorHz = processorHz;
            _boardHz = (long)scheduler.CpuClockSpeed;
        }

        // How many of its own clocks the processor waits for an address that it reaches without the board's bus, or
        // OnTheBoard.
        protected abstract int WaitForOwn(uint address);

        // The chips are brought up to now only when the processor goes to them, or when its instruction ends.
        public int BeforeAccess(int clocks, uint address, bool isWrite)
        {
            _ahead += clocks * _boardHz;
            int own = WaitForOwn(address);
            if (own >= 0)
            {
                _ahead += own * _boardHz;
                return own;
            }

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

        public bool Is32BitsWide(uint address) => WaitForOwn(address) >= 0 || _board.Is32BitsWide(address);

        public virtual bool MayCache(uint address, bool isInstruction) => true;

        public int WhileWaiting(int most)
        {
            CatchUp();
            long mostOfBoard = System.Math.Max(1, most * _boardHz / _processorHz);
            int boardClocks = (int)System.Math.Clamp(_scheduler.NextDueTick - _scheduler.CurrentTick, 1, mostOfBoard);
            _scheduler.ProcessTicks(boardClocks);
            return Pass(boardClocks, 0);
        }

        private void CatchUp()
        {
            if (_ahead < _processorHz) return;
            long boardClocks = System.Math.DivRem(_ahead, _processorHz, out _ahead);
            _scheduler.ProcessTicks((int)boardClocks);
        }

        // The scheduler has done this many clocks of the board, and is to do some more. Gives the whole clocks of the
        // processor that this takes.
        private int Pass(int done, int toCome)
        {
            long time = ((long)(done + toCome) * _processorHz) - _ahead;
            long clocks = (time + _boardHz - 1) / _boardHz;
            _ahead += (clocks * _boardHz) - ((long)done * _processorHz);
            return (int)clocks;
        }
    }
}
