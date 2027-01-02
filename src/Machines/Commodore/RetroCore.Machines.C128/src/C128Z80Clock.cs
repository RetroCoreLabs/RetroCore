//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Z80;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// The clock the Z80 of the C128 reports its bus cycles to: it gives the chips their clocks up to the
    /// T-state in which the Z80 moves data, so a chip register is read and written as the chip is at that moment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The Z80 runs at twice the clock of the chips (VIC, VDC, SID, both CIAs and the serial bus): the scheduler
    /// gets one clock for two T-states, and an odd T-state is kept for the next call, so no half clock is lost.
    /// </para>
    /// <para>
    /// Nothing on the board holds the Z80 back here: every cycle begins at once.
    /// </para>
    /// </remarks>
    internal sealed class C128Z80Clock : IZ80BusClock
    {
        // ── Fields ──

        private readonly DeviceScheduler _scheduler;

        // T-states the Z80 has done and the chips have not: 0, or 1 when the last count was odd.
        private int _ahead;

        // ── Constructors ──

        /// <summary>
        /// Connects the Z80 to the scheduler of the machine.
        /// </summary>
        /// <param name="scheduler">
        /// The scheduler that clocks the chips, one tick for two T-states of the Z80.
        /// </param>
        public C128Z80Clock(DeviceScheduler scheduler)
        {
            _scheduler = scheduler;
        }

        // ── Public methods ──

        /// <summary>
        /// Forgets the odd T-state that was kept: for the reset of the machine.
        /// </summary>
        public void Reset()
        {
            _ahead = 0;
        }

        /// <inheritdoc/>
        public int BeforeCycle(Z80BusCycle cycle, ushort address, int tStates)
        {
            _ahead += tStates;
            return 0;
        }

        /// <inheritdoc/>
        public void Pass(int tStates)
        {
            _ahead += tStates;
            CatchUp();
        }

        /// <inheritdoc/>
        public void EndInstruction(int tStates)
        {
            _ahead += tStates;
            CatchUp();
        }

        // ── Private methods ──

        // Gives the chips the clocks of the T-states the Z80 has done: one clock for two T-states.
        private void CatchUp()
        {
            int clocks = _ahead >> 1;
            _ahead &= 1;
            if (clocks > 0)
            {
                _scheduler.ProcessTicks(clocks);
            }
        }
    }
}
