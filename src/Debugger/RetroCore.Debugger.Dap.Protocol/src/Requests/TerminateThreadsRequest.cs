//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>terminateThreads</c> — kill specific threads without ending the whole session.</summary>
    [DapWireType("Request")]
    public class TerminateThreadsRequest
    {
        /// <summary>IDs of threads to terminate (empty = all).</summary>
        [JsonPropertyName("threadIds")]
        public List<int>? ThreadIds { get; set; }
    }
}
