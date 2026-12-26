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

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>dataBreakpointInfo</c>.</summary>
    [DapWireType("Response")]
    public class DataBreakpointInfoResponseBody
    {
        /// <summary>Opaque token the client passes to <c>setDataBreakpoints.dataId</c>.</summary>
        [JsonPropertyName("dataId")]
        public string? DataId { get; set; }

        /// <summary>Human-readable description (shown as tooltip in the UI).</summary>
        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        /// <summary>Access types the adapter will honour on this data id.</summary>
        [JsonPropertyName("accessTypes")]
        public List<DapDataAccessType>? AccessTypes { get; set; }

        /// <summary>True — the adapter can persist this breakpoint across restarts.</summary>
        [JsonPropertyName("canPersist")]
        public bool? CanPersist { get; set; }
    }
}
