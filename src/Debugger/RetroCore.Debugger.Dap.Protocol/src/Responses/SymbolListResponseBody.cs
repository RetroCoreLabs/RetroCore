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
    /// <summary>Body returned by the <c>libdap</c>-custom <c>symbolList</c> request.</summary>
    [DapWireType("Response")]
    public class SymbolListResponseBody
    {
        /// <summary>Symbols the adapter currently has loaded.</summary>
        [JsonPropertyName("symbols")]
        public List<DapSymbol> Symbols { get; set; } = new List<DapSymbol>();
    }

    /// <summary>One symbol table entry as produced by <c>libdap</c>.</summary>
    public class DapSymbol
    {
        /// <summary>Symbol name.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Hex-formatted address.</summary>
        [JsonPropertyName("address")]
        public string Address { get; set; } = "";

        /// <summary>Symbol kind (<c>"function"</c>, <c>"label"</c>, <c>"variable"</c>).</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>Source file the symbol was defined in, if known.</summary>
        [JsonPropertyName("sourcePath")]
        public string? SourcePath { get; set; }

        /// <summary>Source line, if known.</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }
    }
}
