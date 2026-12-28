//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// The turns of the 68000 on the Atari ST's bus: it gets the bus once every four clocks, and the
    /// video chips have the other half.
    /// </summary>
    /// <remarks>
    /// <para>"The 68000 has access to the address and data buses every 4 cycles (which explains why all
    /// instruction cycle times are multiples of four: a NOP takes 4 cycles as specified in the 68000
    /// manual, but EXG takes 8 cycles instead of the 6 specified in the manual)": Alien (ST Connexion),
    /// "Overscan Techniques", ST Magazine 51, 1991 (alive.atari.org/alive9/ovrscn1.php).</para>
    /// <para><b>Assumed:</b> the ROM and the chips are reached in the same turns as the memory. The
    /// extra clocks that the MFP and the ACIAs ask for are not counted.</para>
    /// </remarks>
    internal sealed class AtariStBusTurns : IBusArbiter
    {
        // The 68000 reports an access two clocks into its bus cycle, and the cycle starts on a turn.
        private const int ClocksIntoBusCycle = 2;
        private const int ClocksPerTurn = 4;

        private readonly DeviceScheduler _scheduler;

        /// <summary>
        /// Connects the turns to the machine's time.
        /// </summary>
        /// <param name="scheduler">
        /// The machine's scheduler, set to the clock of the 68000. The video chips start on its first
        /// clock too, so their turns stay in step.
        /// </param>
        public AtariStBusTurns(DeviceScheduler scheduler)
        {
            _scheduler = scheduler;
        }

        /// <inheritdoc/>
        public int RequestBus(uint address, bool isWrite)
        {
            return (int)((ClocksIntoBusCycle - _scheduler.CurrentTick) & (ClocksPerTurn - 1));
        }
    }
}
