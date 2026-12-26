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
    /// Client-to-server request. Carries a <see cref="Command"/> name and an
    /// opaque <see cref="Arguments"/> payload whose concrete type depends on the
    /// command (see the <c>Requests/</c> folder for the typed DTOs).
    /// </summary>
    public class DapRequest : DapMessage
    {
        /// <summary>Default constructor — sets <see cref="DapMessage.Type"/> to <c>"request"</c>.</summary>
        public DapRequest()
        {
            Type = "request";
        }

        /// <summary>The DAP command name (e.g., <c>"initialize"</c>, <c>"setBreakpoints"</c>).</summary>
        [JsonPropertyName("command")]
        public string Command { get; set; } = "";

        /// <summary>
        /// Typed argument payload for the command. Stored as <see cref="object"/> so
        /// this base type can be serialized/deserialized in a generic pipeline;
        /// consumers cast to the concrete <c>*Arguments</c> class after parsing.
        /// </summary>
        [JsonPropertyName("arguments")]
        public object? Arguments { get; set; }
    }
}
