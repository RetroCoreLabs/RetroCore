//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500
{
    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md,
    // section 7.7, row "stopMode").
    //
    // In the old code the stop mode was a field of the register set, and the ND-500 code wrote it
    // directly: "regs.stopMode |= StopMode.WAIT", "regs.stopMode &= ~StopMode.WAIT",
    // "regs.stopMode = StopMode.NONE". In this repository the stop mode is on the CPU class and is
    // changed through EnterStopMode and ClearStopMode. This one method is what those 25 places call.
    public partial class CpuND500
    {
        /// <summary>
        /// Makes <paramref name="mode"/> the CPU's stop mode, as an assignment to the old
        /// <c>regs.stopMode</c> field did.
        /// </summary>
        /// <param name="mode">The whole new stop mode (all flags), not flags to add.</param>
        /// <remarks>
        /// The reason text is left as it is: the old field assignments did not touch it either.
        /// <c>ClearStopMode</c> empties it, so it is put back after the call.
        /// </remarks>
        public void SetStopMode(StopMode mode)
        {
            string reason = LastStopReason;
            if (mode == StopMode.NONE)
            {
                ClearStopMode();
                LastStopReason = reason;
            }
            else
            {
                EnterStopMode(mode, reason);
            }
        }
    }
}
