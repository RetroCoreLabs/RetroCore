//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// A bus that can record what happens on it into a <see cref="BusTraceRecorder"/>, with one
    /// on/off switch and one recording filter. The <c>bus.*</c> commands, the MCP tools and the
    /// bus activity window all use the same instance, so there is one state, not one per user.
    /// </summary>
    /// <remarks>
    /// <para>Call every member from the machine thread, or under the emulation engine's lock: the
    /// recorder is written on the machine thread and is not built for a second one.</para>
    /// <para>The filter limits what is RECORDED, not what is shown: an event the filter turns
    /// away never reaches the recorder.</para>
    /// <para>Records are raw; <see cref="DescribeRecord"/> turns one into words when the trace is
    /// read, so recording costs no text work.</para>
    /// </remarks>
    public interface IBusTraceSource
    {
        /// <summary>
        /// Gets the bus's name, as the machine registered it.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets whether the bus is recording.
        /// </summary>
        bool IsTracing { get; }

        /// <summary>
        /// Gets the store the bus records into.
        /// </summary>
        BusTraceRecorder Recorder { get; }

        /// <summary>
        /// Gets the store for line changes, on a bus that keeps them apart so that they never push out
        /// its commands and bytes; null on a bus with one store. Both stores number their records from
        /// one counter, so a reader puts them in order by number.
        /// </summary>
        BusTraceRecorder? LineRecorder => null;

        /// <summary>
        /// Gets the filter as it was last set, in the words of <see cref="TrySetFilter"/>; empty
        /// when everything is recorded.
        /// </summary>
        string FilterText { get; }

        /// <summary>
        /// Gets one line saying which filter terms this bus understands.
        /// </summary>
        string FilterHelp { get; }

        /// <summary>
        /// Switches recording on or off. While off the bus pays no more than one flag check per
        /// event.
        /// </summary>
        /// <param name="on">
        /// True to record.
        /// </param>
        void SetTracing(bool on);

        /// <summary>
        /// Replaces the recording filter.
        /// </summary>
        /// <param name="text">
        /// Terms separated by spaces, all of which must match; each term is <c>key:value,value</c>
        /// and any of its values may match. Empty or null records everything.
        /// </param>
        /// <param name="error">
        /// Why the text was refused, in plain words; empty when it was taken.
        /// </param>
        /// <returns>
        /// True when the filter was taken; false leaves the old filter in place.
        /// </returns>
        bool TrySetFilter(string? text, out string error);

        /// <summary>
        /// Says in words what one record means.
        /// </summary>
        /// <param name="record">
        /// A record from <see cref="Recorder"/>.
        /// </param>
        /// <returns>
        /// One line of text, without the record's number or time.
        /// </returns>
        string DescribeRecord(in BusTraceRecord record);
    }
}
