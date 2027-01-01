//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// What the tape deck does when it comes to a block, apart from playing its pulses.
    /// </summary>
    /// <remarks>
    /// The kinds are the blocks of "TZX format", revision 1.20, that steer the tape: ID 20 with a pause of 0, 2A, 23,
    /// 24, 25, 26 and 27.
    /// </remarks>
    public enum TapeControl
    {
        /// <summary>
        /// Nothing: the block is played, or has nothing to play.
        /// </summary>
        None = 0,

        /// <summary>
        /// The tape stops, and goes on with the next block when it is started again.
        /// </summary>
        Stop = 1,

        /// <summary>
        /// The tape stops when the machine is a 48K, and plays on in a 128K.
        /// </summary>
        StopIf48K = 2,

        /// <summary>
        /// The tape goes on at another block, counted from this one.
        /// </summary>
        Jump = 3,

        /// <summary>
        /// The blocks from here to the loop end are played a number of times.
        /// </summary>
        LoopStart = 4,

        /// <summary>
        /// End of the blocks that a loop start repeats.
        /// </summary>
        LoopEnd = 5,

        /// <summary>
        /// Blocks somewhere else are played, each up to its return block, and then the tape goes on after this block.
        /// </summary>
        Call = 6,

        /// <summary>
        /// End of blocks that a call block plays.
        /// </summary>
        Return = 7,
    }
}
