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
    /// <summary>
    /// Formatting options for frames returned by <c>stackTrace</c>. Extends
    /// <see cref="ValueFormat"/> with frame-specific toggles.
    /// </summary>
    [DapWireType("Type")]
    public class StackFrameFormat : ValueFormat
    {
        /// <summary>Include function parameters in the frame name.</summary>
        [JsonPropertyName("parameters")]
        public bool? Parameters { get; set; }

        /// <summary>Include parameter types (when <see cref="Parameters"/>).</summary>
        [JsonPropertyName("parameterTypes")]
        public bool? ParameterTypes { get; set; }

        /// <summary>Include parameter names.</summary>
        [JsonPropertyName("parameterNames")]
        public bool? ParameterNames { get; set; }

        /// <summary>Include parameter values.</summary>
        [JsonPropertyName("parameterValues")]
        public bool? ParameterValues { get; set; }

        /// <summary>Include source line numbers.</summary>
        [JsonPropertyName("line")]
        public bool? Line { get; set; }

        /// <summary>Include the module name.</summary>
        [JsonPropertyName("module")]
        public bool? Module { get; set; }

        /// <summary>Return all frames — not just the client's paging window.</summary>
        [JsonPropertyName("includeAll")]
        public bool? IncludeAll { get; set; }
    }
}
