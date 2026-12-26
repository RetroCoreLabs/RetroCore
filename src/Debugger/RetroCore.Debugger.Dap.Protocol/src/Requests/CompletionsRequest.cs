//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>completions</c> — ask the adapter for debug-console completion candidates.</summary>
    [DapWireType("Request")]
    public class CompletionsRequest
    {
        /// <summary>Full text being edited.</summary>
        [JsonPropertyName("text")]
        public string Text { get; set; } = "";

        /// <summary>Cursor column in <see cref="Text"/> (1-based).</summary>
        [JsonPropertyName("column")]
        public int Column { get; set; }

        /// <summary>Cursor line in <see cref="Text"/>.</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }

        /// <summary>Frame to resolve symbols in.</summary>
        [JsonPropertyName("frameId")]
        public int? FrameId { get; set; }
    }
}
