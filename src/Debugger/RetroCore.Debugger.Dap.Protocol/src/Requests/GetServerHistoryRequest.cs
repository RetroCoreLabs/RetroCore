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
    /// <summary>
    /// Arguments of <c>getServerHistory</c> (RetroCore-custom): the last requests, answers and
    /// events the debugger server has handled. The request itself is not put in that list.
    /// </summary>
    [DapWireType("Request")]
    public class GetServerHistoryRequest
    {
        /// <summary>At most this many lines, the newest ones. Left out or 0: all the server holds.</summary>
        [JsonPropertyName("maxEntries")]
        public int? MaxEntries { get; set; }

        /// <summary>
        /// Only lines whose name or error message holds this text (capital and small letters
        /// count as the same). Left out: all lines.
        /// </summary>
        [JsonPropertyName("filter")]
        public string? Filter { get; set; }
    }
}
