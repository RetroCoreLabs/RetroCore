//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ONE MONOTONIC SEQUENCE NUMBER SHARED BY EVERY ND-500 DIAGNOSTIC STREAM, so lines from
    /// different logs can be ordered against each other.
    /// </summary>
    /// <remarks>
    /// WHY THIS EXISTS. The MON trail, the MPM write trace, the frame log and the heap trail are
    /// four separate files, each with its own numbering or none at all. Every one of them is
    /// individually correct and NONE of them can be ordered against another, which blocked three
    /// distinct questions in a single session (2026-08-26):
    ///
    ///   1. "were CAT's frames established before or after the first MON 422B GSWSP?"
    ///   2. "did the GETB heap-growth trap precede the grant that produced STAH?"
    ///   3. "was PST entry 13 written before or after the 3START that ran the domain?"
    ///
    /// Each was worked around with a structural argument - reasoning that a thing CANNOT have
    /// happened before another because of what it depends on. Those arguments were sound but
    /// strictly weaker than a timestamp: they answer one question each, they need a new argument
    /// every time, and two of them were wrong on the first attempt.
    ///
    /// A shared counter costs one interlocked increment per logged event - on paths that are
    /// already writing a formatted string to a file - and turns "I cannot order these" into a
    /// numeric comparison.
    ///
    /// NOT A CLOCK, A SEQUENCE. It says ORDER, never duration, and it counts only events that are
    /// actually logged, so a gap between two stamps means "other logged events happened", never
    /// "time passed". Do not read a difference of 40 as a measure of work done.
    ///
    /// PROCESS-WIDE ON PURPOSE. One counter across every CPU instance and every stream, because
    /// the whole point is cross-stream ordering; per-instance counters would reintroduce exactly
    /// the problem this removes.
    /// </remarks>
    public static class Nd500EventClock
    {
        private static long s_seq;

        /// <summary>Next sequence number. Thread-safe; the run thread and the ND-100 side both stamp.</summary>
        public static long Next() => System.Threading.Interlocked.Increment(ref s_seq);

        /// <summary>Current value WITHOUT consuming one - for a header line that wants to say where a dump starts.</summary>
        public static long Peek() => System.Threading.Interlocked.Read(ref s_seq);

        /// <summary>Reset at the start of a measured run so the numbers describe that run.</summary>
        public static void Reset() => System.Threading.Interlocked.Exchange(ref s_seq, 0);
    }
}
