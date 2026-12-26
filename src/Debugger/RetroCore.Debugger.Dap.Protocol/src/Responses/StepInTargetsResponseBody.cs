//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>stepInTargets</c>.</summary>
    [DapWireType("Response")]
    public class StepInTargetsResponseBody
    {
        /// <summary>Available step-in targets.</summary>
        [JsonPropertyName("targets")]
        public List<StepInTarget> Targets { get; set; } = new List<StepInTarget>();
    }

    /// <summary>A possible step-in destination.</summary>
    public class StepInTarget
    {
        /// <summary>Adapter-stable target id, passed to <c>stepIn.targetId</c>.</summary>
        [JsonPropertyName("id")]
        public int Id { get; set; }

        /// <summary>Label shown in the UI menu.</summary>
        [JsonPropertyName("label")]
        public string Label { get; set; } = "";
    }
}
