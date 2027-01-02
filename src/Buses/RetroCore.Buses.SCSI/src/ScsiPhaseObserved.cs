//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Raised when the sniffer observes a SCSI bus phase transition.
    /// </summary>
    /// <param name="phase">
    /// The new information-transfer phase.
    /// </param>
    public delegate void ScsiPhaseObserved(ScsiPhase phase);
}
