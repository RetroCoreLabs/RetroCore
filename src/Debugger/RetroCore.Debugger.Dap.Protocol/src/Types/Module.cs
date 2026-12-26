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
    /// Loaded module (shared library, executable, ROM bank, symbol table).
    /// Returned by <c>modules</c>, referenced from <see cref="StackFrame.ModuleId"/>,
    /// carried on the <c>module</c> event.
    /// </summary>
    [DapWireType("Type")]
    public class Module
    {
        /// <summary>Stable adapter-assigned id — may be numeric or string.</summary>
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        /// <summary>Display name.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Filesystem path, if applicable.</summary>
        [JsonPropertyName("path")]
        public string? Path { get; set; }

        /// <summary>True when the module was compiled with optimizations.</summary>
        [JsonPropertyName("isOptimized")]
        public bool? IsOptimized { get; set; }

        /// <summary>True when the module is user code (not framework/library).</summary>
        [JsonPropertyName("isUserCode")]
        public bool? IsUserCode { get; set; }

        /// <summary>Version string.</summary>
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        /// <summary>Debug-symbol status (<c>"not loaded"</c>, <c>"loaded"</c>, <c>"stale"</c>).</summary>
        [JsonPropertyName("symbolStatus")]
        public string? SymbolStatus { get; set; }

        /// <summary>Path to the debug-symbols file.</summary>
        [JsonPropertyName("symbolFilePath")]
        public string? SymbolFilePath { get; set; }

        /// <summary>Module timestamp (ISO-8601 or adapter-specific).</summary>
        [JsonPropertyName("dateTimeStamp")]
        public string? DateTimeStamp { get; set; }

        /// <summary>Hex-formatted load address range (e.g., <c>"0x1000-0x2FFF"</c>).</summary>
        [JsonPropertyName("addressRange")]
        public string? AddressRange { get; set; }
    }
}
