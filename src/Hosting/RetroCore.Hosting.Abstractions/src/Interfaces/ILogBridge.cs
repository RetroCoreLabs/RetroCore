//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Subscribable log stream that adapts the purpose-built
    /// <c>RetroCore.Common.Logger</c> (or any other source) so
    /// multiple UI surfaces can render log entries without each hand-wiring
    /// the source's static events.
    ///
    /// <para>A runner typically registers one bridge instance in the service
    /// container; each UI surface that wants to display log entries subscribes
    /// via <see cref="Subscribe"/>, picks its minimum level, and renders in
    /// its native way (stderr, dockable pane, file, network).</para>
    /// </summary>
    public interface ILogBridge
    {
        /// <summary>Raised for every entry whose level meets the current filter set by <see cref="Subscribe"/>.</summary>
        event LogEntryReceived? OnEntry;

        /// <summary>
        /// Begins receiving log entries at or above <paramref name="minimum"/>.
        /// When called multiple times, the lowest level across all subscribers
        /// wins — the bridge widens the filter to satisfy every consumer.
        /// </summary>
        /// <param name="minimum">The minimum severity the caller wants to receive.</param>
        void Subscribe(LogLevel minimum);

        /// <summary>
        /// Removes the most recent subscription recorded by <see cref="Subscribe"/>.
        /// When all subscribers are gone the bridge disconnects from its source
        /// (e.g., detaches from <c>Logger.OnLogDebugger</c>).
        /// </summary>
        void Unsubscribe();
    }
}
