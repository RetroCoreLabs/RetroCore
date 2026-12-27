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
    /// <summary>Body returned by <c>consoleRead</c>.</summary>
    [DapWireType("Response")]
    public class ConsoleReadResponseBody
    {
        /// <summary>
        /// What the console has printed since the last read, one character per byte. Empty when
        /// nothing was printed or the output is not being kept.
        /// </summary>
        [JsonPropertyName("output")]
        public string Output { get; set; } = "";
    }
}
