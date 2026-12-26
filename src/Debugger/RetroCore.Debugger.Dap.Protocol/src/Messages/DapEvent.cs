//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Messages
{
    /// <summary>
    /// Server-initiated asynchronous notification. Events arrive independently of
    /// request/response pairs — e.g., <c>stopped</c> when a breakpoint is hit,
    /// <c>output</c> when the debuggee writes to a console stream.
    /// </summary>
    public class DapEvent : DapMessage
    {
        /// <summary>Default constructor — sets <see cref="DapMessage.Type"/> to <c>"event"</c>.</summary>
        public DapEvent()
        {
            Type = "event";
        }

        /// <summary>The DAP event name (e.g., <c>"stopped"</c>, <c>"output"</c>).</summary>
        [JsonPropertyName("event")]
        public string Event { get; set; } = "";

        /// <summary>
        /// Event-specific body. Concrete body types live under <c>Events/</c>;
        /// consumers cast as needed after receiving.
        /// </summary>
        [JsonPropertyName("body")]
        public object? Body { get; set; }
    }
}
