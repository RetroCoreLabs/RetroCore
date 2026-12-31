//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>Instruction-address breakpoint request DTO.</summary>
    [DapWireType("Type")]
    public class InstructionBreakpoint
    {
        /// <summary>Opaque instruction reference — typically returned by <c>disassemble</c>.</summary>
        [JsonPropertyName("instructionReference")]
        public string InstructionReference { get; set; } = "";

        /// <summary>Signed byte offset from the reference.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>Conditional expression.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }

        /// <summary>Hit-count expression.</summary>
        [JsonPropertyName("hitCondition")]
        public string? HitCondition { get; set; }

        /// <summary>
        /// A message to send to the client instead of stopping. Parts in curly brackets are
        /// worked out in the language of break point conditions: <c>{PC}</c>, <c>{A + 1}</c>,
        /// <c>{[0x700]}</c>. The standard has this field on source break points only.
        /// </summary>
        [JsonPropertyName("logMessage")]
        public string? LogMessage { get; set; }

        /// <summary>
        /// libdap extension: whether the address is the program's own (<c>virtual</c>, the default) or the one on
        /// the bus (<c>physical</c>).
        /// </summary>
        [JsonPropertyName("addressSpace")]
        public DapDataAddressSpace? AddressSpace { get; set; }

        /// <summary>
        /// libdap extension: the program level 0 to 15 the break point is bound to, on a machine that has them.
        /// Left out, or -1, for any level.
        /// </summary>
        [JsonPropertyName("pil")]
        public sbyte? Pil { get; set; }

        /// <summary>
        /// RetroCore-custom: the processor of the machine the break point is for, by its name in the
        /// <c>cpu.list</c> command. Left out for the one this connection debugs.
        /// </summary>
        [JsonPropertyName("processor")]
        public string? Processor { get; set; }

        /// <summary>
        /// RetroCore-custom: the program it stops in, for a processor that tells programs apart:
        /// a number, or the kind and a number (<c>context:3</c>). Left out for any program.
        /// </summary>
        [JsonPropertyName("program")]
        [JsonConverter(typeof(NumberOrTextConverter))]
        public string? Program { get; set; }
    }
}
