//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Why a tape deck is not playing.
    /// </summary>
    public enum TapeStopCause
    {
        /// <summary>
        /// The deck has not been started, or was stopped by hand.
        /// </summary>
        Stopped = 0,

        /// <summary>
        /// The deck is playing.
        /// </summary>
        Playing = 1,

        /// <summary>
        /// The tape ran to its end.
        /// </summary>
        EndOfTape = 2,

        /// <summary>
        /// A block on the tape stopped the deck, as a game with several parts asks for. The deck goes on with the next
        /// block when it is started again.
        /// </summary>
        StopBlock = 3,
    }
}
