//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>
    /// Body returned by <c>listProcessors</c> (RetroCore-custom).
    /// </summary>
    [DapWireType("Response")]
    public class ListProcessorsResponseBody
    {
        /// <summary>
        /// Gets or sets the processors of the machine, the main one first.
        /// </summary>
        [JsonPropertyName("processors")]
        public List<ProcessorInfo> Processors { get; set; } = new List<ProcessorInfo>();
    }
}
