//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One named place on a tape: a program, a file or a part that the tape file gives a name.
    /// </summary>
    public readonly struct TapeBlockInfo
    {
        /// <summary>
        /// Makes the entry.
        /// </summary>
        /// <param name="name">
        /// The name, as the tape gives it.
        /// </param>
        /// <param name="startSeconds">
        /// Where it starts, in seconds of tape from the start.
        /// </param>
        public TapeBlockInfo(string name, double startSeconds)
        {
            Name = name;
            StartSeconds = startSeconds;
        }

        /// <summary>
        /// Gets the name, as the tape gives it.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets where it starts, in seconds of tape from the start.
        /// </summary>
        public double StartSeconds { get; }
    }
}
