//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// One flag the channels raise while they may have an interruption to give, so the CPU asks
    /// them between two instructions only then.
    /// </summary>
    public sealed class S370InterruptionSignal
    {
        /// <summary>True while an interruption condition may be pending. A field: it is read before every instruction.</summary>
        public bool Raised;
    }

    /// <summary>
    /// Channels that keep an <see cref="S370InterruptionSignal"/>.
    /// </summary>
    public interface IS370InterruptionSignal
    {
        /// <summary>
        /// Gets the signal. It must be raised whenever
        /// <see cref="IS370Channels.TryTakeInterruption"/> could give an interruption for any mask;
        /// it may be raised when that gives nothing.
        /// </summary>
        S370InterruptionSignal InterruptionSignal { get; }
    }
}
