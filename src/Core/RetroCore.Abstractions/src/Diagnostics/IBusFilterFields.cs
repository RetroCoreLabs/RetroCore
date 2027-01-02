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
    /// A bus that says what it can filter on, and gives the number of each such field for a recorded event. With this
    /// <see cref="BusRecordFilter"/> filters the events of any bus the same way.
    /// </summary>
    public interface IBusFilterFields
    {
        /// <summary>
        /// Gets the fields, in the order they are shown. The list never changes while the machine runs.
        /// </summary>
        IReadOnlyList<BusFilterField> FilterFields { get; }

        /// <summary>
        /// Gives the number a recorded event has for a field.
        /// </summary>
        /// <param name="record">The event.</param>
        /// <param name="field">The index of the field in <see cref="FilterFields"/>.</param>
        /// <returns>
        /// The number: for a field of names 0 to 62, the bit of <see cref="BusFilterValue.Mask"/>; for a field of
        /// numbers the number itself. <see cref="BusRecordFilter.NoValue"/> when the field says nothing about this
        /// event (the port of an interrupt); a term on that field then leaves the event alone.
        /// </returns>
        long FilterFieldValue(in BusTraceRecord record, int field);
    }
}
