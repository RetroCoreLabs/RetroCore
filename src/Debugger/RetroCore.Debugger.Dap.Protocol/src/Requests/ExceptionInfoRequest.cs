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
    /// <summary>Arguments for <c>exceptionInfo</c> — detail an exception that stopped a thread.</summary>
    [DapWireType("Request")]
    public class ExceptionInfoRequest
    {
        /// <summary>Thread whose current exception to describe.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }
    }
}
