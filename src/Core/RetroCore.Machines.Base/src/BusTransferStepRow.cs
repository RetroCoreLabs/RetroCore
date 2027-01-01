//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>One step of a <see cref="BusTransferRow"/>, in words.</summary>
    public sealed class BusTransferStepRow
    {
        /// <summary>Builds a step.</summary>
        /// <param name="member">Who did it, as the bus numbers its members; -1 for the computer.</param>
        /// <param name="who">Its name.</param>
        /// <param name="text">What was done.</param>
        /// <param name="bytes">How many bytes, in words; empty for none.</param>
        /// <param name="took">How long it took.</param>
        /// <param name="start">When it starts, in the trace's clock.</param>
        public BusTransferStepRow(int member, string who, string text, string bytes, string took, ulong start)
        {
            Member = member;
            Who = who;
            Text = text;
            Bytes = bytes;
            Took = took;
            Start = start;
            End = start;
        }

        /// <summary>Gets the number of its first record.</summary>
        public long Record { get; init; }

        /// <summary>Gets the number of its last record.</summary>
        public long LastRecord { get; init; }

        /// <summary>Gets when it ended, in the trace's clock.</summary>
        public ulong End { get; init; }

        /// <summary>Gets whether it has bytes that can be shown: data, or the bytes of a command or an answer.</summary>
        public bool HasBytes { get; init; }

        /// <summary>Gets who did it; -1 for the computer.</summary>
        public int Member { get; }

        /// <summary>Gets its name.</summary>
        public string Who { get; }

        /// <summary>Gets what was done.</summary>
        public string Text { get; }

        /// <summary>Gets how many bytes, in words; empty for none.</summary>
        public string Bytes { get; }

        /// <summary>Gets how long it took; empty for a step seen at one moment only.</summary>
        public string Took { get; }

        /// <summary>Gets when it starts, in the trace's clock.</summary>
        public ulong Start { get; }
    }
}
