//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One bus in the tree of a machine's buses, with its trace state as it was when read.
    /// </summary>
    public readonly struct BusTraceTreeRow
    {
        /// <summary>
        /// Builds a row.
        /// </summary>
        /// <param name="entry">
        /// The registry entry of the bus.
        /// </param>
        /// <param name="depth">
        /// How many steps below a top bus it hangs.
        /// </param>
        public BusTraceTreeRow(DebugBusEntry entry, int depth)
        {
            Entry = entry;
            Depth = depth;
            IBusTraceSource? trace = entry.Trace;
            HasTrace = trace != null;
            IsTracing = trace != null && trace.IsTracing;
            Count = trace != null ? BusTraceStores.Count(trace) : 0;
            Lost = trace != null ? BusTraceStores.Lost(trace) : 0;
            Capacity = trace != null ? trace.Recorder.Capacity : 0;
            Mode = trace != null ? trace.Recorder.Mode : BusTraceFullMode.KeepFirst;
            FilterText = trace != null ? trace.FilterText : string.Empty;
            FilterHelp = trace != null ? trace.FilterHelp : string.Empty;
        }

        /// <summary>
        /// Gets the registry entry of the bus.
        /// </summary>
        public DebugBusEntry Entry { get; }

        /// <summary>
        /// Gets the bus id.
        /// </summary>
        public string Id => Entry.Id;

        /// <summary>
        /// Gets how many steps below a top bus it hangs; 0 for a top bus.
        /// </summary>
        public int Depth { get; }

        /// <summary>
        /// Gets whether the bus has a trace that can record.
        /// </summary>
        public bool HasTrace { get; }

        /// <summary>
        /// Gets whether the trace is on.
        /// </summary>
        public bool IsTracing { get; }

        /// <summary>
        /// Gets how many records the trace keeps now.
        /// </summary>
        public int Count { get; }

        /// <summary>
        /// Gets how many events the trace lost since it was last cleared.
        /// </summary>
        public long Lost { get; }

        /// <summary>
        /// Gets how many records the trace holds (each of its stores, when it has two).
        /// </summary>
        public int Capacity { get; }

        /// <summary>
        /// Gets what the trace does when full.
        /// </summary>
        public BusTraceFullMode Mode { get; }

        /// <summary>
        /// Gets the trace's filter as last set; empty when it records everything.
        /// </summary>
        public string FilterText { get; }

        /// <summary>
        /// Gets one line naming the filter terms the bus understands.
        /// </summary>
        public string FilterHelp { get; }
    }

    /// <summary>
    /// The tree of a machine's buses with each trace's switch, filter and counts: what
    /// <c>bus.list</c> prints and the bus activity window's left-hand tree shows, and the two
    /// changes both make (switch a trace, set its filter). Every user works on the bus's one
    /// trace object, so a change made in one is seen by the others.
    /// </summary>
    /// <remarks>
    /// Call it on the machine thread or under the emulation engine's lock, as every user of a
    /// trace.
    /// </remarks>
    public static class BusTraceTree
    {
        /// <summary>
        /// Reads the buses as a tree, depth first, with their trace state now.
        /// </summary>
        /// <param name="registry">
        /// The machine's bus list.
        /// </param>
        /// <param name="rows">
        /// Filled with one row per bus; cleared first.
        /// </param>
        public static void Read(BusDebugRegistry registry, List<BusTraceTreeRow> rows)
        {
            rows.Clear();
            List<DebugBusEntry> ordered = new List<DebugBusEntry>();
            List<int> depths = new List<int>();
            registry.GetTree(ordered, depths);
            for (int i = 0; i < ordered.Count; i++)
            {
                rows.Add(new BusTraceTreeRow(ordered[i], depths[i]));
            }
        }

        /// <summary>
        /// Switches a bus's trace on or off.
        /// </summary>
        /// <param name="registry">
        /// The machine's bus list.
        /// </param>
        /// <param name="id">
        /// The bus id.
        /// </param>
        /// <param name="on">
        /// True to record.
        /// </param>
        /// <returns>
        /// False when no bus with a trace has that id.
        /// </returns>
        public static bool SetTracing(BusDebugRegistry registry, string id, bool on)
        {
            IBusTraceSource? trace = Find(registry, id);
            if (trace == null)
            {
                return false;
            }
            trace.SetTracing(on);
            return true;
        }

        /// <summary>
        /// Replaces what a bus's trace records.
        /// </summary>
        /// <param name="registry">
        /// The machine's bus list.
        /// </param>
        /// <param name="id">
        /// The bus id.
        /// </param>
        /// <param name="text">
        /// The filter terms; empty records everything.
        /// </param>
        /// <param name="error">
        /// Why it was refused, with the terms the bus knows; empty when taken.
        /// </param>
        /// <returns>
        /// True when the filter was taken; false leaves the old one.
        /// </returns>
        public static bool TrySetFilter(BusDebugRegistry registry, string id, string? text, out string error)
        {
            IBusTraceSource? trace = Find(registry, id);
            if (trace == null)
            {
                error = "No bus called '" + id + "' records.";
                return false;
            }
            if (!trace.TrySetFilter(text, out error))
            {
                error = error + " This bus knows: " + trace.FilterHelp;
                return false;
            }
            return true;
        }

        // The trace of the first bus with this id, or null.
        private static IBusTraceSource? Find(BusDebugRegistry registry, string id)
        {
            IReadOnlyList<DebugBusEntry> buses = registry.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id == id)
                {
                    return buses[i].Trace;
                }
            }
            return null;
        }
    }
}
