//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>Formatting options for numeric values in inspection requests.</summary>
    [DapWireType("Type")]
    public class ValueFormat
    {
        /// <summary>Render as hex when true, decimal when false/unset.</summary>
        [JsonPropertyName("hex")]
        public bool? Hex { get; set; }
    }
}
