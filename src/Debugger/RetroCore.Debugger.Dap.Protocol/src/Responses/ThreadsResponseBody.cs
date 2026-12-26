//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>threads</c>.</summary>
    [DapWireType("Response")]
    public class ThreadsResponseBody
    {
        /// <summary>Known threads.</summary>
        [JsonPropertyName("threads")]
        public List<Types.Thread> Threads { get; set; } = new List<Types.Thread>();
    }
}
