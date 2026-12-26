//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>gotoTargets</c> — valid target lines for a <c>goto</c>.</summary>
    [DapWireType("Request")]
    public class GotoTargetsRequest
    {
        /// <summary>Source file.</summary>
        [JsonPropertyName("source")]
        public Source Source { get; set; } = new Source();

        /// <summary>Line to query.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>Column to query.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }
    }
}
