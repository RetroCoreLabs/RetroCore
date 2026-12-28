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
    /// Arguments of <c>setBreakpointEnabled</c> (RetroCore-custom): switches one break point
    /// off or on by its number. A break point that is switched off stays in the list, is not
    /// counted and never stops the machine.
    /// </summary>
    /// <remarks>
    /// Break points on instructions and break points on data (memory, registers, I/O ports,
    /// change of level) are numbered apart, so the request says which list the number is from.
    /// </remarks>
    [DapWireType("Request")]
    public class SetBreakpointEnabledRequest
    {
        /// <summary>The value of <see cref="Kind"/> for a break point on an instruction.</summary>
        public const string InstructionKind = "instruction";

        /// <summary>The value of <see cref="Kind"/> for a break point on data.</summary>
        public const string DataKind = "data";

        /// <summary>Which list the number is from: <c>instruction</c> (also when left out) or <c>data</c>.</summary>
        [JsonPropertyName("kind")]
        public string? Kind { get; set; }

        /// <summary>The break point's number, as its list shows it.</summary>
        [JsonPropertyName("breakpointId")]
        public int BreakpointId { get; set; }

        /// <summary>True to switch it on, false to switch it off.</summary>
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }
    }
}
