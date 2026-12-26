//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>setVariable</c> — mutate a named variable's value.</summary>
    [DapWireType("Request")]
    public class SetVariableRequest
    {
        /// <summary>Container reference.</summary>
        [JsonPropertyName("variablesReference")]
        public int VariablesReference { get; set; }

        /// <summary>Variable name (within the container).</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>New value — adapter parses according to the variable's type.</summary>
        [JsonPropertyName("value")]
        public string Value { get; set; } = "";

        /// <summary>Value formatting options for the returned new value.</summary>
        [JsonPropertyName("format")]
        public ValueFormat? Format { get; set; }
    }
}
