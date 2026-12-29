//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Real-time audio statistics surfaced by an <see cref="ISoundMixer"/> —
    /// buffer health, sync quality, signal levels. Consumed by debugger / UI
    /// panels to drive oscilloscope and VU-meter displays.
    /// </summary>
    public interface IAudioStatistics
    {
        /// <summary>Total samples every chip has generated since start-up.</summary>
        long SamplesGenerated { get; }

        /// <summary>Total samples the host audio sink has consumed.</summary>
        long SamplesConsumed { get; }

        /// <summary>Samples currently queued waiting to be rendered.</summary>
        int BufferedSamples { get; }

        /// <summary>
        /// Gets how many frames can be rendered now without a gap in any chip's sound.
        /// </summary>
        /// <value>
        /// The frames; the largest number when no chip is heard, because silence is always ready.
        /// </value>
        int FramesReady { get; }

        /// <summary>
        /// Gets or sets how many frames have left the mixer and still wait in the sound device's own
        /// queue. <see cref="BufferedSamples"/> holds them too.
        /// </summary>
        /// <value>
        /// The frames; 0 for a device that takes them at the moment it plays them.
        /// </value>
        int DeviceBacklog { get; set; }

        /// <summary>Total capacity of the aggregate ring buffers (across all chips).</summary>
        int BufferCapacity { get; }

        /// <summary>Drift from the target fill level. Positive = backlog, negative = under-fed.</summary>
        double DriftSamples { get; }

        /// <summary>Drift expressed in milliseconds at the current sample rate.</summary>
        double DriftMilliseconds { get; }

        /// <summary>0.0 — completely out of sync, 1.0 — perfect sync.</summary>
        double SyncQuality { get; }

        /// <summary>Count of times the host pulled samples with an empty ring buffer.</summary>
        long UnderrunCount { get; }

        /// <summary>Count of times a chip tried to push into a full ring buffer.</summary>
        long OverrunCount { get; }

        /// <summary>Average end-to-end latency in milliseconds.</summary>
        double AverageLatencyMs { get; }

        /// <summary>Worst-case end-to-end latency observed.</summary>
        double MaxLatencyMs { get; }

        /// <summary>Peak absolute sample amplitude observed.</summary>
        float PeakLevel { get; }

        /// <summary>RMS signal level — perceived loudness.</summary>
        float RmsLevel { get; }

        /// <summary>Number of samples that exceeded <c>|1.0|</c> (clipped).</summary>
        long ClippedSamples { get; }

        /// <summary>UTC timestamp of the most recent statistics refresh.</summary>
        DateTime LastUpdateTime { get; }
    }

    /// <summary>Immutable snapshot of audio statistics for cross-thread UI use.</summary>
    public readonly struct AudioSnapshot
    {
        /// <summary>Total samples generated.</summary>
        public long SamplesGenerated { get; init; }
        /// <summary>Total samples consumed.</summary>
        public long SamplesConsumed { get; init; }
        /// <summary>Currently buffered.</summary>
        public int BufferedSamples { get; init; }
        /// <summary>Aggregate buffer capacity.</summary>
        public int BufferCapacity { get; init; }
        /// <summary>Drift in samples.</summary>
        public double DriftSamples { get; init; }
        /// <summary>Drift in milliseconds.</summary>
        public double DriftMilliseconds { get; init; }
        /// <summary>0..1 sync quality.</summary>
        public double SyncQuality { get; init; }
        /// <summary>Underruns since start.</summary>
        public long UnderrunCount { get; init; }
        /// <summary>Overruns since start.</summary>
        public long OverrunCount { get; init; }
        /// <summary>Average latency in ms.</summary>
        public double AverageLatencyMs { get; init; }
        /// <summary>Max latency in ms.</summary>
        public double MaxLatencyMs { get; init; }
        /// <summary>Peak signal level.</summary>
        public float PeakLevel { get; init; }
        /// <summary>RMS signal level.</summary>
        public float RmsLevel { get; init; }
        /// <summary>Clipped-sample count.</summary>
        public long ClippedSamples { get; init; }
        /// <summary>Snapshot timestamp.</summary>
        public DateTime Timestamp { get; init; }
    }

    /// <summary>High-level health assessment surfaced alongside the raw statistics.</summary>
    public enum AudioHealthState
    {
        /// <summary>All metrics within tolerance — audio is flowing cleanly.</summary>
        Ok,
        /// <summary>Drift is noticeable but not yet causing glitches — watch for worsening.</summary>
        SlightDrift,
        /// <summary>Ring buffer is close to empty — an underrun is about to happen.</summary>
        UnderrunImminent,
        /// <summary>Ring buffer is close to full — samples will be dropped soon.</summary>
        OverrunImminent,
        /// <summary>Output is silenced at the mixer master level.</summary>
        Muted
    }
}
