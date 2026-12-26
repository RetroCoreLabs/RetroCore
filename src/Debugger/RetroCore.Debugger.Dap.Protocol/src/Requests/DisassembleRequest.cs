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
    /// <summary>Arguments for <c>disassemble</c>.</summary>
    [DapWireType("Request")]
    public class DisassembleRequest
    {
        /// <summary>Reference (hex address, variable, instruction handle).</summary>
        [JsonPropertyName("memoryReference")]
        public string MemoryReference { get; set; } = "";

        /// <summary>Signed byte offset from reference.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>Signed instruction offset from the adjusted reference.</summary>
        [JsonPropertyName("instructionOffset")]
        public int? InstructionOffset { get; set; }

        /// <summary>Number of instructions to return.</summary>
        [JsonPropertyName("instructionCount")]
        public int InstructionCount { get; set; }

        /// <summary>True — fill in symbol names / source locations when available.</summary>
        [JsonPropertyName("resolveSymbols")]
        public bool? ResolveSymbols { get; set; }

        /// <summary>
        /// Program Interrupt Level (libdap extension) for ND-100 PIL-scoped
        /// disassembly. Wire encoding: optional <c>@N</c> suffix on
        /// <see cref="MemoryReference"/>, or this structured field. -1 = current PIL.
        /// </summary>
        [JsonPropertyName("pil")]
        public sbyte Pil { get; set; } = -1;
    }
}
