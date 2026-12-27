//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>A stretch of time in which one line was pulled low by the same members, see <see cref="BusLinePicture"/>.</summary>
    public readonly struct BusLineSpan
    {
        /// <summary>Builds a stretch.</summary>
        /// <param name="line">The line, as a place in <see cref="BusLinePicture.LineNames"/>.</param>
        /// <param name="start">When it starts.</param>
        /// <param name="end">When it ends.</param>
        /// <param name="holders">Who pulls: bit 0 for the computer, bit n + 1 for member n; 0 when it is not known.</param>
        public BusLineSpan(int line, ulong start, ulong end, ulong holders)
        {
            Line = line;
            Start = start;
            End = end;
            Holders = holders;
        }

        /// <summary>Gets the line, as a place in <see cref="BusLinePicture.LineNames"/>.</summary>
        public int Line { get; }

        /// <summary>Gets when it starts.</summary>
        public ulong Start { get; }

        /// <summary>Gets when it ends.</summary>
        public ulong End { get; }

        /// <summary>Gets who pulls: bit 0 for the computer, bit n + 1 for member n; 0 when it is not known.</summary>
        public ulong Holders { get; }

        /// <summary>Gets the first member that pulls, the computer first; -2 when it is not known.</summary>
        public int FirstHolder => Holders == 0 ? -2 : System.Numerics.BitOperations.TrailingZeroCount(Holders) - 1;
    }
}
