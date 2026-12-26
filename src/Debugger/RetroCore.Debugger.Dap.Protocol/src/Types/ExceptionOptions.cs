//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Per-path exception-handling options — configures break-mode for a
    /// hierarchy-segmented exception class path.
    /// </summary>
    [DapWireType("Type")]
    public class ExceptionOptions
    {
        /// <summary>Path hierarchy (e.g., <c>["System", "Exception"]</c>).</summary>
        [JsonPropertyName("path")]
        public List<ExceptionPathSegment>? Path { get; set; }

        /// <summary>Break mode for the matching exceptions.</summary>
        [JsonPropertyName("breakMode")]
        public ExceptionBreakMode BreakMode { get; set; }
    }
}
