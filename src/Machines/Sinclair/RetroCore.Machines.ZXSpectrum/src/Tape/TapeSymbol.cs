//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// One symbol of a generalized data block: a short row of pulses that stands for a piece of pilot tone, a sync
    /// pulse, or one or more data bits.
    /// </summary>
    /// <remarks>
    /// "TZX format", revision 1.20, ID 19, "SYMDEF structure format".
    /// </remarks>
    public sealed class TapeSymbol
    {
        /// <summary>
        /// The first pulse is played at the opposite of the level before it: "make an edge, as usual".
        /// </summary>
        public const int EdgeAtStart = 0;

        /// <summary>
        /// The first pulse is played at the level before it: "no edge - prolongs the previous pulse".
        /// </summary>
        public const int NoEdgeAtStart = 1;

        /// <summary>
        /// The first pulse is played low.
        /// </summary>
        public const int StartLow = 2;

        /// <summary>
        /// The first pulse is played high.
        /// </summary>
        public const int StartHigh = 3;

        /// <summary>
        /// Makes a symbol.
        /// </summary>
        /// <param name="polarity">
        /// How the first pulse starts: one of the four constants of this class.
        /// </param>
        /// <param name="pulses">
        /// The pulse lengths, in T-states, without the zero that ends a short row in the file.
        /// </param>
        public TapeSymbol(int polarity, int[] pulses)
        {
            ArgumentNullException.ThrowIfNull(pulses);
            Polarity = polarity & 3;
            Pulses = pulses;
        }

        /// <summary>
        /// Gets how the first pulse starts.
        /// </summary>
        public int Polarity { get; }

        /// <summary>
        /// Gets the pulse lengths, in T-states.
        /// </summary>
        public int[] Pulses { get; }
    }
}
