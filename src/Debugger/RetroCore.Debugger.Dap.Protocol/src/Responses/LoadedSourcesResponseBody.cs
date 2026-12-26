//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>loadedSources</c>.</summary>
    [DapWireType("Response")]
    public class LoadedSourcesResponseBody
    {
        /// <summary>Every source the adapter knows about.</summary>
        [JsonPropertyName("sources")]
        public List<Source> Sources { get; set; } = new List<Source>();
    }
}
