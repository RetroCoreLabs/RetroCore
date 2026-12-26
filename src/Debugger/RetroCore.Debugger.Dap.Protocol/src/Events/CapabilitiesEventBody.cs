//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>capabilities</c> event — adapter pushed new capabilities mid-session.</summary>
    [DapWireType("Event")]
    public class CapabilitiesEventBody
    {
        /// <summary>Updated capability set (replaces the previous one).</summary>
        [JsonPropertyName("capabilities")]
        public Capabilities Capabilities { get; set; } = new Capabilities();
    }
}
