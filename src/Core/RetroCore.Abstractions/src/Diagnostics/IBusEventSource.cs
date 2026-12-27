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
    /// A bus trace that knows events in the words of its bus ("a transfer ended with an error"),
    /// for waiting for one or stopping the machine at one. A bus without it can still be waited on
    /// for words in its records (<see cref="BusTraceWatch"/>).
    /// </summary>
    public interface IBusEventSource
    {
        /// <summary>Gets one line naming the event words this bus knows.</summary>
        string EventHelp { get; }

        /// <summary>Says whether a word of an event is one this bus knows, with values it can read.</summary>
        /// <param name="term">The word, with no values when it stands alone.</param>
        /// <param name="error">Why it was refused, in plain words; empty when taken.</param>
        /// <returns>True when it is taken.</returns>
        bool CheckEventTerm(in BusTraceFilterTerm term, out string error);

        /// <summary>
        /// Says whether a record that was just made is the event. Called on the machine's thread, once
        /// for each record in the order they are made.
        /// </summary>
        /// <param name="terms">The words, all of which must fit; each was taken by <see cref="CheckEventTerm"/>.</param>
        /// <param name="record">The record.</param>
        /// <returns>True when it is.</returns>
        bool EventMatches(IReadOnlyList<BusTraceFilterTerm> terms, in BusTraceRecord record);

        /// <summary>
        /// Puts a record that was just made into words as an event: what ended with it, when a transfer
        /// did. Called on the machine's thread, right after <see cref="EventMatches"/>.
        /// </summary>
        /// <param name="record">The record.</param>
        /// <returns>The words.</returns>
        string DescribeEvent(in BusTraceRecord record);
    }
}
