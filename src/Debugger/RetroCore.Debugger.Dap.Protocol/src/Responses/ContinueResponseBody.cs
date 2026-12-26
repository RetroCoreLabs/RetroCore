//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>continue</c>.</summary>
    [DapWireType("Response")]
    public class ContinueResponseBody
    {
        /// <summary>True — the continue affected all threads.</summary>
        [JsonPropertyName("allThreadsContinued")]
        public bool? AllThreadsContinued { get; set; }
    }
}
