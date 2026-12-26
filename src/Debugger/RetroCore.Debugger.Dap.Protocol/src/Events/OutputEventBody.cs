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

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>output</c> event.</summary>
    [DapWireType("Event")]
    public class OutputEventBody
    {
        /// <summary>Output category — tells client UI how to route/style.</summary>
        [JsonPropertyName("category")]
        public DapOutputCategory Category { get; set; }

        /// <summary>The text to display (may contain ANSI escapes when the client supports them).</summary>
        [JsonPropertyName("output")]
        public string Output { get; set; } = "";

        /// <summary>Optional grouping token for collapsible output sections.</summary>
        [JsonPropertyName("group")]
        public string? Group { get; set; }

        /// <summary>If non-zero, the client can expand to see structured data.</summary>
        [JsonPropertyName("variablesReference")]
        public int? VariablesReference { get; set; }

        /// <summary>Source file the output refers to (e.g., for <c>stdout</c> lines with source references).</summary>
        [JsonPropertyName("source")]
        public Source? Source { get; set; }

        /// <summary>Line in <see cref="Source"/>.</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }

        /// <summary>Column in <see cref="Source"/>.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Arbitrary adapter-specific structured payload.</summary>
        [JsonPropertyName("data")]
        public object? Data { get; set; }
    }
}
