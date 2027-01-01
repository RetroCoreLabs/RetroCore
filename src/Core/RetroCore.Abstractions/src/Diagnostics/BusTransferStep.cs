//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>One step of a <see cref="BusTransfer"/>: who did what, and when.</summary>
    public sealed class BusTransferStep
    {
        /// <summary>Builds a step.</summary>
        /// <param name="record">The number of the trace record it starts with.</param>
        /// <param name="time">The time of that record.</param>
        /// <param name="member">Who did it, as the bus numbers its members; -1 for the computer.</param>
        /// <param name="text">What was done.</param>
        public BusTransferStep(long record, ulong time, int member, string text)
        {
            Record = record;
            Start = time;
            End = time;
            Member = member;
            Text = text;
        }

        /// <summary>Gets the number of the first trace record of the step.</summary>
        public long Record { get; }

        /// <summary>Gets or sets the number of the last trace record of the step; 0 when the bus does not say.</summary>
        public long LastRecord { get; set; }

        /// <summary>Gets or sets the bytes of a command or an answer, which are not data; null when it has none.</summary>
        public byte[]? Raw { get; set; }

        /// <summary>Gets the time it starts, in the trace's clock.</summary>
        public ulong Start { get; }

        /// <summary>Gets or sets the time it ends.</summary>
        public ulong End { get; set; }

        /// <summary>Gets who did it; -1 for the computer.</summary>
        public int Member { get; }

        /// <summary>Gets or sets how many bytes of data it moved; 0 when it moved none.</summary>
        public long Bytes { get; set; }

        /// <summary>Gets or sets what was done, in words.</summary>
        public string Text { get; set; }
    }
}
