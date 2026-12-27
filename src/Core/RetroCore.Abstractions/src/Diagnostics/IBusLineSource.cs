//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// A bus with control lines that anyone on it can pull: what each line is now and who holds it.
    /// It answers without a trace being on. Call from the machine thread or under the emulation
    /// engine's lock.
    /// </summary>
    public interface IBusLineSource
    {
        /// <summary>Gets the names of the lines, in the order of their bits.</summary>
        IReadOnlyList<string> LineNames { get; }

        /// <summary>
        /// Gets the line the computer pulls before it calls a device, as a place in
        /// <see cref="LineNames"/>; -1 when the bus has none. A picture of a transfer starts there and
        /// not at the first whole byte.
        /// </summary>
        int CallLine => -1;

        /// <summary>Reads every line of the bus as it is now.</summary>
        /// <param name="into">Emptied, then given one entry for each line.</param>
        void ReadLines(List<BusLineState> into);

        /// <summary>Reads a record of this bus's trace as a change of a line.</summary>
        /// <param name="record">The record.</param>
        /// <param name="change">The change.</param>
        /// <returns>False when the record is something else.</returns>
        bool TryReadChange(in BusTraceRecord record, out BusLineChange change);

        /// <summary>Reads a record of this bus's trace as a byte.</summary>
        /// <param name="record">The record.</param>
        /// <param name="mark">The byte.</param>
        /// <returns>False when the record is something else.</returns>
        bool TryReadByte(in BusTraceRecord record, out BusByteMark mark);
    }
}
