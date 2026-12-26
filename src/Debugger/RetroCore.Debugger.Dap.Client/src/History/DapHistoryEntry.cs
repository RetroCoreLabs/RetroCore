//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Client.History
{
    /// <summary>Direction of a history entry.</summary>
    public enum DapHistoryDirection
    {
        /// <summary>Client → server (outgoing request).</summary>
        OutgoingRequest,

        /// <summary>Server → client (response to a prior request).</summary>
        IncomingResponse,

        /// <summary>Server → client (unsolicited event).</summary>
        IncomingEvent,
    }

    /// <summary>
    /// Single entry in <see cref="DapHistoryManager"/>. Captures the direction,
    /// message, and wall-clock timestamp for debugging / support dumps.
    /// </summary>
    public readonly struct DapHistoryEntry
    {
        /// <summary>Wall-clock timestamp when the entry was recorded.</summary>
        public DateTimeOffset Timestamp { get; }

        /// <summary>Direction of the message.</summary>
        public DapHistoryDirection Direction { get; }

        /// <summary>The message itself. Never null.</summary>
        public DapMessage Message { get; }

        /// <summary>Construct a history record.</summary>
        public DapHistoryEntry(DapHistoryDirection direction, DapMessage message)
        {
            Timestamp = DateTimeOffset.UtcNow;
            Direction = direction;
            Message = message;
        }
    }
}
