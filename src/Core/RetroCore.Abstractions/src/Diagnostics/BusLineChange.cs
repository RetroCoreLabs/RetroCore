//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>A record of a bus trace read as a change of a line: who pulled it or let it go.</summary>
    public readonly struct BusLineChange
    {
        /// <summary>Builds a change.</summary>
        /// <param name="line">The line, as a place in <see cref="IBusLineSource.LineNames"/>.</param>
        /// <param name="member">Who did it, as the bus numbers its members; -1 for the computer.</param>
        /// <param name="pulls">True when it pulls the line, false when it lets go.</param>
        /// <param name="linesLow">Every line after the change, one bit each; a set bit is a line pulled low.</param>
        public BusLineChange(int line, int member, bool pulls, uint linesLow)
        {
            Line = line;
            Member = member;
            Pulls = pulls;
            LinesLow = linesLow;
        }

        /// <summary>Gets the line, as a place in <see cref="IBusLineSource.LineNames"/>.</summary>
        public int Line { get; }

        /// <summary>Gets who did it; -1 for the computer.</summary>
        public int Member { get; }

        /// <summary>Gets whether it pulls the line; otherwise it lets go.</summary>
        public bool Pulls { get; }

        /// <summary>Gets every line after the change, one bit each; a set bit is a line pulled low.</summary>
        public uint LinesLow { get; }
    }
}
