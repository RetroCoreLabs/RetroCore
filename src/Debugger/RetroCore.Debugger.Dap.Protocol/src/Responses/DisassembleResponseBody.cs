//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>disassemble</c>.</summary>
    [DapWireType("Response")]
    public class DisassembleResponseBody
    {
        /// <summary>Returned instructions, in address order.</summary>
        [JsonPropertyName("instructions")]
        public List<DisassembledInstruction> Instructions { get; set; } = new List<DisassembledInstruction>();
    }
}
