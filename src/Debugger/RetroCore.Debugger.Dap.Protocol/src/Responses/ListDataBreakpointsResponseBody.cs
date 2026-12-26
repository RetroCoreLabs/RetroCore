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
    /// <summary>
    /// Body returned by <c>listDataBreakpoints</c> (RetroCore-custom). Each
    /// entry packs the address into <see cref="Breakpoint.InstructionReference"/>
    /// (opaque to the wire) and a human-readable access-type / address-space
    /// string into <see cref="Breakpoint.Message"/> — the standard
    /// <see cref="Breakpoint"/> type has no typed fields for watchpoint metadata.
    /// </summary>
    [DapWireType("Response")]
    public class ListDataBreakpointsResponseBody
    {
        /// <summary>Authoritative list of installed data breakpoints (watchpoints).</summary>
        [JsonPropertyName("breakpoints")]
        public List<Breakpoint> Breakpoints { get; set; } = new List<Breakpoint>();
    }
}
