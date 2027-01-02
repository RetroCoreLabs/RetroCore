//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// What a cassette deck is doing, as the window and the commands show it in words.
    /// </summary>
    /// <remarks>
    /// A deck gives the first of these that is true, in this order: no tape, recording, playing, at the end, waiting,
    /// stopped. So <see cref="AtEnd"/> is only given by a tape that stands still.
    /// </remarks>
    public enum TapeDeckState
    {
        /// <summary>
        /// There is no tape in the deck.
        /// </summary>
        NoTape = 0,

        /// <summary>
        /// The tape stands still and no key is down.
        /// </summary>
        Stopped = 1,

        /// <summary>
        /// The play key or the record key is down, and the computer has switched the motor off: the tape starts when
        /// the computer switches the motor on. Only a deck whose motor the computer switches
        /// (<see cref="ITapeTransport.MotorControlled"/>) gives this.
        /// </summary>
        Waiting = 2,

        /// <summary>
        /// The tape moves and the computer gets its signal.
        /// </summary>
        Playing = 3,

        /// <summary>
        /// What the computer sends is being kept.
        /// </summary>
        Recording = 4,

        /// <summary>
        /// The tape stands at its end. Rewind it to play it again.
        /// </summary>
        AtEnd = 5,
    }
}
