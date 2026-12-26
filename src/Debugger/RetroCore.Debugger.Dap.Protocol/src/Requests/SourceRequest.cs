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
    /// <summary>Arguments for <c>source</c> — fetch source text for a <see cref="Source"/> reference.</summary>
    [DapWireType("Request")]
    public class SourceRequest
    {
        /// <summary>Reference number (from <c>Source.SourceReference</c>).</summary>
        [JsonPropertyName("sourceReference")]
        public int? SourceReference { get; set; }

        /// <summary>Full source descriptor (preferred — adapter may use <c>source.path</c> directly).</summary>
        [JsonPropertyName("source")]
        public Source? Source { get; set; }
    }
}
