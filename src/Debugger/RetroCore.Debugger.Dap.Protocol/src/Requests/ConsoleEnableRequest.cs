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
    /// <summary>
    /// Arguments for the <c>libdap</c>-custom <c>consoleEnable</c> request — toggles
    /// I/O capture on a terminal device so the debugger can intercept console
    /// output and keystrokes from the debuggee.
    /// </summary>
    [DapWireType("Request")]
    public class ConsoleEnableRequest
    {
        /// <summary>IOX base address of the terminal device (emulator-specific).</summary>
        [JsonPropertyName("terminal")]
        public int Terminal { get; set; }

        /// <summary>True — enable capture; false — release control back to the debuggee.</summary>
        [JsonPropertyName("enable")]
        public bool Enable { get; set; }
    }
}
