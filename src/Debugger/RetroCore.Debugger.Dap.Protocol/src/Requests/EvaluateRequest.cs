//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>evaluate</c> — evaluate an expression in the debuggee.</summary>
    [DapWireType("Request")]
    public class EvaluateRequest
    {
        /// <summary>Expression text.</summary>
        [JsonPropertyName("expression")]
        public string Expression { get; set; } = "";

        /// <summary>Frame to evaluate in (null = global).</summary>
        [JsonPropertyName("frameId")]
        public int? FrameId { get; set; }

        /// <summary>UI context that triggered the evaluation.</summary>
        [JsonPropertyName("context")]
        public DapEvaluationContext Context { get; set; }

        /// <summary>Value formatting options.</summary>
        [JsonPropertyName("format")]
        public ValueFormat? Format { get; set; }
    }
}
