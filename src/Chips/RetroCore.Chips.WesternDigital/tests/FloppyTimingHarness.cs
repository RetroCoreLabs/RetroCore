//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Timing-validation harness for the WD17XX controller. Where
    /// <see cref="FloppyTestHarness.IrqRecorder"/> only records the ORDER of
    /// /INTRQ and /DRQ edges, this harness drives a synthetic nanosecond clock and
    /// stamps every edge with the emulated time it fired — which is what lets a
    /// test assert that, in <see cref="FdcTimingMode.Accurate"/>, the interrupt
    /// lands at the time of Western Digital's data sheets (each value with its
    /// page is in <see cref="FloppyTiming"/>), not just that it eventually fired.
    ///
    /// Usage pattern:
    ///   1. construct around a controller,
    ///   2. (optionally) position the head and switch to Accurate, then
    ///      <see cref="ClearEdges"/> to drop the setup noise,
    ///   3. issue the command under test,
    ///   4. <see cref="AdvanceToNs"/> across the expected due time and assert
    ///      <see cref="FirstAssertNs"/> matches the spec.
    /// </summary>
    internal sealed class FloppyTimingHarness
    {
        /// <summary>One recorded line transition, tagged with the emulated time it occurred.</summary>
        internal readonly struct Edge
        {
            /// <summary>Which hardware line changed (/INTRQ or /DRQ).</summary>
            internal readonly InterruptType Line;
            /// <summary>New level of the line (true = asserted).</summary>
            internal readonly bool Level;
            /// <summary>Emulated time in nanoseconds at which the edge fired.</summary>
            internal readonly long AtNs;

            internal Edge(InterruptType line, bool level, long atNs)
            {
                Line = line;
                Level = level;
                AtNs = atNs;
            }
        }

        // Controller under test.
        private readonly WD17XXFDC _fdc;

        // Full ordered, timestamped edge history.
        private readonly List<Edge> _edges = new();

        // Current emulated time in nanoseconds (monotonic). Edges fired from a
        // register write/read are stamped with this value; edges fired from a
        // Clock() advance are stamped with the advanced-to time (which equals this).
        private long _nowNs;

        /// <summary>Wrap a controller and begin recording its line edges with timestamps.</summary>
        internal FloppyTimingHarness(WD17XXFDC fdc)
        {
            _fdc = fdc;
            _fdc.OnIrqtRequest += OnLine;
        }

        /// <summary>The controller under test (issue register reads/writes directly on it).</summary>
        internal WD17XXFDC Fdc => _fdc;

        /// <summary>Current emulated time in nanoseconds.</summary>
        internal long NowNs => _nowNs;

        /// <summary>Total edges recorded so far across both lines.</summary>
        internal int Count => _edges.Count;

        private void OnLine(InterruptType it, bool value) => _edges.Add(new Edge(it, value, _nowNs));

        /// <summary>
        /// Discard all recorded edges (keeps the current time). Call after head
        /// positioning / mode switching so the measured command starts from a
        /// clean history.
        /// </summary>
        internal void ClearEdges() => _edges.Clear();

        /// <summary>
        /// Advance emulated time to an absolute nanosecond timestamp and tick the
        /// controller so any due deferred edge fires. <paramref name="ns"/> must be
        /// monotonic (≥ <see cref="NowNs"/>).
        /// </summary>
        internal void AdvanceToNs(long ns)
        {
            if (ns < _nowNs) ns = _nowNs;   // never go backwards
            _nowNs = ns;
            _fdc.Clock(new SchedulerTick(ns, 0));
        }

        /// <summary>Advance emulated time by a delta in nanoseconds.</summary>
        internal void AdvanceNs(long deltaNs) => AdvanceToNs(_nowNs + deltaNs);

        /// <summary>Advance emulated time by a whole number of milliseconds.</summary>
        internal void AdvanceMs(long ms) => AdvanceNs(ms * FloppyTiming.Millisecond);

        /// <summary>Advance emulated time by a whole number of microseconds.</summary>
        internal void AdvanceUs(long us) => AdvanceNs(us * FloppyTiming.Microsecond);

        /// <summary>Side-effect-free status-register read (does not clear /INTRQ or advance transfers).</summary>
        internal byte PeekStatus() => _fdc.PeekPort(0);

        /// <summary>True if a rising edge for <paramref name="line"/> was ever recorded.</summary>
        internal bool SawAssert(InterruptType line)
        {
            for (int i = 0; i < _edges.Count; i++)
                if (_edges[i].Line == line && _edges[i].Level) return true;
            return false;
        }

        /// <summary>
        /// Emulated time (ns) of the FIRST rising edge on <paramref name="line"/>,
        /// or -1 if it never asserted.
        /// </summary>
        internal long FirstAssertNs(InterruptType line)
        {
            for (int i = 0; i < _edges.Count; i++)
                if (_edges[i].Line == line && _edges[i].Level) return _edges[i].AtNs;
            return -1;
        }

        /// <summary>
        /// Most recent latched level of <paramref name="line"/> (current pin state),
        /// or null if it never transitioned. Scans newest-to-oldest (no LINQ).
        /// </summary>
        internal bool? LastLevel(InterruptType line)
        {
            for (int i = _edges.Count - 1; i >= 0; i--)
                if (_edges[i].Line == line) return _edges[i].Level;
            return null;
        }
    }
}
