//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// One bus seen as a stream of activity for a <see cref="BusActivityMap"/>. Each bus package
    /// provides its own implementation (memory, IEC, SCSI, ATA, Econet) that knows the bus's
    /// events, what its positions mean, and how to name them. A viewer needs none of that: it
    /// picks a source, attaches, pumps on a timer, and paints the map.
    /// </summary>
    /// <remarks>
    /// Bus events arrive on the emulation thread. An implementation must not touch the map there;
    /// it queues (see <see cref="BusActivityRing"/>) and records during <see cref="Pump"/>, which
    /// the viewer calls on its own thread. That keeps the map lock-free and the hot path cheap.
    /// </remarks>
    public interface IBusActivitySource
    {
        /// <summary>Name shown in the bus picker (the registry's name, e.g. "Memory", "SCSI #1").</summary>
        string Name { get; }

        /// <summary>What a position on this bus is, for the axis label: "Address", "Port", "Register", "Line", "Station".</summary>
        string PositionLabel { get; }

        /// <summary>How many positions the bus has. The map is sized from this.</summary>
        ulong Extent { get; }

        /// <summary>The kinds this bus can record, as a mask; a viewer offers filters for these only.</summary>
        BusActivityKind Kinds { get; }

        /// <summary>True between <see cref="Attach"/> and <see cref="Detach"/>.</summary>
        bool IsAttached { get; }

        /// <summary>Samples lost because the viewer pumped too slowly.</summary>
        long Dropped { get; }

        /// <summary>Start listening to the bus and recording into <paramref name="map"/> on each <see cref="Pump"/>.</summary>
        /// <param name="map">The map to fill. Its <see cref="BusActivityMap.Extent"/> should equal <see cref="Extent"/>.</param>
        void Attach(BusActivityMap map);

        /// <summary>Stop listening and release whatever the bus was given.</summary>
        void Detach();

        /// <summary>Drain queued events into the map. Viewer thread. Returns how many were drained.</summary>
        /// <param name="recent">Optional sink for the drained samples; may be null.</param>
        /// <returns>Samples recorded.</returns>
        int Pump(IBusActivityRecentSink? recent);

        /// <summary>Plain words for a position, for hover text and the recent-events list: "0x0400", "ATN", "Status", "station 254".</summary>
        /// <param name="position">A bus position.</param>
        /// <returns>The description.</returns>
        string DescribePosition(ulong position);

        /// <summary>Plain words for one sample, for the recent-events list.</summary>
        /// <param name="sample">The sample.</param>
        /// <returns>The description.</returns>
        string DescribeSample(BusActivitySample sample);
    }
}
