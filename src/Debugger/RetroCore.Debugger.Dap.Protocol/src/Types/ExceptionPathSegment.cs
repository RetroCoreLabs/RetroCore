//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>One level in an <see cref="ExceptionOptions"/> path hierarchy.</summary>
    [DapWireType("Type")]
    public class ExceptionPathSegment
    {
        /// <summary>When true, match is inverted (exception names <b>NOT</b> in <see cref="Names"/>).</summary>
        [JsonPropertyName("negate")]
        public bool? Negate { get; set; }

        /// <summary>Exception class names at this hierarchy level.</summary>
        [JsonPropertyName("names")]
        public List<string>? Names { get; set; }
    }
}
