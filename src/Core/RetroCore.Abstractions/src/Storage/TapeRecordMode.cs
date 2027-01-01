//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// How a cassette deck comes to record.
    /// </summary>
    public enum TapeRecordMode
    {
        /// <summary>
        /// The deck cannot record now: it has no recorder, or the tape in it cannot be written.
        /// </summary>
        None = 0,

        /// <summary>
        /// The deck has a record key: <see cref="ITapeTransport.Record"/> presses it.
        /// </summary>
        Key = 1,

        /// <summary>
        /// The deck keeps what the computer sends without a key being pressed. <see cref="ITapeTransport.Note"/> says
        /// where it goes.
        /// </summary>
        ByItself = 2,
    }
}
