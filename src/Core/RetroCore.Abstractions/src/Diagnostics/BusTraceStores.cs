//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// The stores of one bus trace taken as one: most buses have one, a bus with a store of its own
    /// for line changes has two (<see cref="IBusTraceSource.LineRecorder"/>). The commands and the
    /// windows count, clear and set up a trace through here, so none of them forgets the second.
    /// </summary>
    public static class BusTraceStores
    {
        /// <summary>Counts the records kept now.</summary>
        /// <param name="trace">The trace.</param>
        /// <returns>The number in all its stores.</returns>
        public static int Count(IBusTraceSource trace)
        {
            BusTraceRecorder? lines = trace.LineRecorder;
            return trace.Recorder.Count + (lines != null ? lines.Count : 0);
        }

        /// <summary>Counts the records lost since the trace was cleared.</summary>
        /// <param name="trace">The trace.</param>
        /// <returns>The number in all its stores.</returns>
        public static long Lost(IBusTraceSource trace)
        {
            BusTraceRecorder? lines = trace.LineRecorder;
            return trace.Recorder.Lost + (lines != null ? lines.Lost : 0);
        }

        /// <summary>Forgets every record.</summary>
        /// <param name="trace">The trace.</param>
        public static void Clear(IBusTraceSource trace)
        {
            trace.Recorder.Clear();
            trace.LineRecorder?.Clear();
        }

        /// <summary>
        /// Sets how many records each store keeps and what it does when full. A new size forgets what
        /// was kept.
        /// </summary>
        /// <param name="trace">The trace.</param>
        /// <param name="capacity">The records each store keeps.</param>
        /// <param name="mode">What each does when full.</param>
        public static void SetUp(IBusTraceSource trace, int capacity, BusTraceFullMode mode)
        {
            SetUp(trace.Recorder, capacity, mode);
            BusTraceRecorder? lines = trace.LineRecorder;
            if (lines != null)
            {
                SetUp(lines, capacity, mode);
            }
        }

        private static void SetUp(BusTraceRecorder recorder, int capacity, BusTraceFullMode mode)
        {
            if (capacity != recorder.Capacity)
            {
                recorder.Resize(capacity);
            }
            recorder.Mode = mode;
        }
    }
}
