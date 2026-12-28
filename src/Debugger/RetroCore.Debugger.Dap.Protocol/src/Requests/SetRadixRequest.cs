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
    /// Arguments for <c>setRadix</c>: the number base values are shown in. Not part of the DAP
    /// standard; the name and the words are libdap's, as nd100x and nd500x take them.
    /// </summary>
    [DapWireType("Request")]
    public class SetRadixRequest
    {
        /// <summary><c>octal</c>, <c>decimal</c> or <c>hex</c>.</summary>
        [JsonPropertyName("radix")]
        public string? Radix { get; set; }
    }
}
