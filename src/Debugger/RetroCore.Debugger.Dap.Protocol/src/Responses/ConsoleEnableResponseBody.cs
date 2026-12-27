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
    /// <summary>Body returned by <c>consoleEnable</c>.</summary>
    [DapWireType("Response")]
    public class ConsoleEnableResponseBody
    {
        /// <summary>True when the console's output is now kept for <c>consoleRead</c>.</summary>
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }
    }
}
