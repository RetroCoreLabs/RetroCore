//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Optional extension implemented by an <see cref="IMachineConsole"/>
    /// that retains recent TX bytes in a ring buffer. Renderers /
    /// transports that attach mid-session can replay the history so they
    /// don't miss the PROM banner / boot log emitted before they
    /// subscribed.
    /// </summary>
    /// <remarks>
    /// <para><b>Why an opt-in interface.</b> History buffering costs RAM
    /// per port (default 16 KB on the Z8530 channel adapter). High-rate
    /// streams (HDLC at 1 Mbps, SBus DMA bursts) can disable it by
    /// setting the buffer size to 0. The base
    /// <see cref="IMachineConsole"/> contract stays free of this
    /// memory tax — only adapters that opt in implement the extension.</para>
    ///
    /// <para><b>Replay semantics.</b> <see cref="ReplayHistory"/> invokes
    /// the supplied handler synchronously for every byte still in the
    /// ring, in emission order. After replay the port resumes normal
    /// <see cref="IMachineConsole.OnByteOutput"/> dispatch — so the
    /// renderer's typical flow is: attach handler ➜ ReplayHistory
    /// ➜ subscribe. There is no "replay-then-subscribe" race because
    /// new TX bytes during replay are also stored in the ring and will
    /// be observed via the normal event path immediately after.</para>
    /// </remarks>
    public interface IConsoleHistory
    {
        /// <summary>Maximum bytes the port retains in its TX history ring. Zero means history is disabled.</summary>
        int HistoryCapacity { get; }

        /// <summary>Number of bytes currently held in the ring (≤ <see cref="HistoryCapacity"/>).</summary>
        int HistoryCount { get; }

        /// <summary>
        /// Invoke <paramref name="handler"/> synchronously for every byte
        /// still in the history ring, oldest first. Safe to call before
        /// or after subscribing to <see cref="IMachineConsole.OnByteOutput"/>;
        /// callers should typically replay then subscribe so they observe
        /// the full byte stream without gaps.
        /// </summary>
        /// <param name="handler">Per-byte callback to receive each historical byte.</param>
        void ReplayHistory(ConsoleByteOutput handler);

        /// <summary>Clear the ring without affecting future TX bytes — useful for renderers that want a "session restart" feel.</summary>
        void ClearHistory();
    }
}
