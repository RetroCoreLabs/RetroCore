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
    /// <summary>Arguments for <c>setExpression</c> — evaluate a left-hand expression and assign a value.</summary>
    [DapWireType("Request")]
    public class SetExpressionRequest
    {
        /// <summary>L-value expression.</summary>
        [JsonPropertyName("expression")]
        public string Expression { get; set; } = "";

        /// <summary>New value expression.</summary>
        [JsonPropertyName("value")]
        public string Value { get; set; } = "";

        /// <summary>Frame to evaluate in.</summary>
        [JsonPropertyName("frameId")]
        public int? FrameId { get; set; }

        /// <summary>Value formatting options.</summary>
        [JsonPropertyName("format")]
        public ValueFormat? Format { get; set; }
    }
}
