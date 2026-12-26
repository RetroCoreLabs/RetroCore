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
    /// <summary>Body of the <c>exited</c> event — the debuggee process ended.</summary>
    [DapWireType("Event")]
    public class ExitedEventBody
    {
        /// <summary>Process exit code (0 = success, non-zero = error).</summary>
        [JsonPropertyName("exitCode")]
        public int ExitCode { get; set; }
    }
}
