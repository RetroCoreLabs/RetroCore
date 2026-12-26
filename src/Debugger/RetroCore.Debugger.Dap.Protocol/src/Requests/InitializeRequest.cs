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
    /// <summary>Arguments for <c>initialize</c> — first request sent by the client to negotiate capabilities.</summary>
    [DapWireType("Request")]
    public class InitializeRequest
    {
        /// <summary>Client identifier (<c>"vscode"</c>, <c>"retrocore-console"</c>, ...).</summary>
        [JsonPropertyName("clientID")]
        public string? ClientId { get; set; }

        /// <summary>Client display name.</summary>
        [JsonPropertyName("clientName")]
        public string? ClientName { get; set; }

        /// <summary>Adapter identifier the client is speaking to.</summary>
        [JsonPropertyName("adapterID")]
        public string AdapterId { get; set; } = "";

        /// <summary>Locale for UI-facing strings.</summary>
        [JsonPropertyName("locale")]
        public string? Locale { get; set; }

        /// <summary><c>"path"</c> or <c>"uri"</c>.</summary>
        [JsonPropertyName("pathFormat")]
        public string PathFormat { get; set; } = "path";

        /// <summary>Client uses 1-based line numbers (typical for VS Code).</summary>
        [JsonPropertyName("linesStartAt1")]
        public bool LinesStartAt1 { get; set; } = true;

        /// <summary>Client uses 1-based columns.</summary>
        [JsonPropertyName("columnsStartAt1")]
        public bool ColumnsStartAt1 { get; set; } = true;

        /// <summary>Client honours <c>Variable.type</c>.</summary>
        [JsonPropertyName("supportsVariableType")]
        public bool SupportsVariableType { get; set; }

        /// <summary>Client supports paged variable inspection.</summary>
        [JsonPropertyName("supportsVariablePaging")]
        public bool SupportsVariablePaging { get; set; }

        /// <summary>Client supports the <c>runInTerminal</c> reverse request.</summary>
        [JsonPropertyName("supportsRunInTerminalRequest")]
        public bool SupportsRunInTerminalRequest { get; set; }

        /// <summary>Client supports <c>memoryReference</c> fields.</summary>
        [JsonPropertyName("supportsMemoryReferences")]
        public bool SupportsMemoryReferences { get; set; }

        /// <summary>Client supports <c>progressStart/Update/End</c> events.</summary>
        [JsonPropertyName("supportsProgressReporting")]
        public bool SupportsProgressReporting { get; set; }

        /// <summary>Client supports the <c>invalidated</c> event.</summary>
        [JsonPropertyName("supportsInvalidatedEvent")]
        public bool SupportsInvalidatedEvent { get; set; }

        /// <summary>Client supports the <c>memory</c> event.</summary>
        [JsonPropertyName("supportsMemoryEvent")]
        public bool SupportsMemoryEvent { get; set; }

        /// <summary>Client supports <c>startDebugging</c> reverse request.</summary>
        [JsonPropertyName("supportsStartDebuggingRequest")]
        public bool SupportsStartDebuggingRequest { get; set; }

        /// <summary>Client supports ANSI escape rendering in output events.</summary>
        [JsonPropertyName("supportsANSIStyling")]
        public bool SupportsAnsiStyling { get; set; }
    }
}
