//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>continued</c> event.</summary>
    [DapWireType("Event")]
    public class ContinuedEventBody
    {
        /// <summary>Thread that resumed.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>True — all threads resumed (not just <see cref="ThreadId"/>).</summary>
        [JsonPropertyName("allThreadsContinued")]
        public bool? AllThreadsContinued { get; set; }
    }
}
