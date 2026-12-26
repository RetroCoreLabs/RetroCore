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
    /// <summary>
    /// Arguments for <c>dataBreakpointInfo</c> — client introspects whether a
    /// data breakpoint can be placed at a given address / variable, and fetches
    /// the <c>dataId</c> to use in a subsequent <c>setDataBreakpoints</c>.
    /// </summary>
    [DapWireType("Request")]
    public class DataBreakpointInfoRequest
    {
        /// <summary>Scope reference the variable lives in (zero = evaluate <see cref="Name"/> as an address expression).</summary>
        [JsonPropertyName("variablesReference")]
        public int? VariablesReference { get; set; }

        /// <summary>Variable name or address expression.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Frame id in which to evaluate <see cref="Name"/> (if it's an expression).</summary>
        [JsonPropertyName("frameId")]
        public int? FrameId { get; set; }

        /// <summary>Number of bytes to watch — set to the data size.</summary>
        [JsonPropertyName("bytes")]
        public int? Bytes { get; set; }

        /// <summary>True — treat <see cref="Name"/> as an already-resolved address.</summary>
        [JsonPropertyName("asAddress")]
        public bool? AsAddress { get; set; }

        /// <summary>Optional <c>"virtual"</c> / <c>"physical"</c> (libdap extension).</summary>
        [JsonPropertyName("mode")]
        public string? Mode { get; set; }
    }
}
