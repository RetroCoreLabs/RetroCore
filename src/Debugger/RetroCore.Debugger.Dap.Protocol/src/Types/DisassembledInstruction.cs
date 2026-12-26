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
    /// <summary>One disassembled instruction — the unit returned by <c>disassemble</c>.</summary>
    [DapWireType("Type")]
    public class DisassembledInstruction
    {
        /// <summary>Hex-formatted instruction address (e.g., <c>"0x1234"</c>).</summary>
        [JsonPropertyName("address")]
        public string Address { get; set; } = "";

        /// <summary>Raw instruction bytes, hex-formatted (e.g., <c>"3e 05"</c>). Requires <c>supportsDisassembleInstructionBytes</c>.</summary>
        [JsonPropertyName("instructionBytes")]
        public string? InstructionBytes { get; set; }

        /// <summary>Disassembled mnemonic + operands.</summary>
        [JsonPropertyName("instruction")]
        public string Instruction { get; set; } = "";

        /// <summary>Nearest symbol to the address, if any.</summary>
        [JsonPropertyName("symbol")]
        public string? Symbol { get; set; }

        /// <summary>Source file the instruction maps to, if known.</summary>
        [JsonPropertyName("location")]
        public Source? Location { get; set; }

        /// <summary>Source line number.</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }

        /// <summary>Source column.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Inclusive end line.</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Inclusive end column.</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }

        /// <summary>
        /// RetroCore extension: how sure the debugger is that this line is a real instruction
        /// start. <c>current</c> = the program counter; <c>executed</c> = the CPU really started
        /// an instruction here (recent-instruction history); <c>decoded</c> = decoded forward
        /// from a known start, lines up but not seen running; <c>unsure</c> = decoded from a
        /// guessed start above the reference, may be cut out of other instructions or data.
        /// Null from a server that does not fill it.
        /// </summary>
        [JsonPropertyName("origin")]
        public string? Origin { get; set; }

        /// <summary>Hint for how to present the instruction (<c>"normal"</c>, <c>"invalid"</c>).</summary>
        [JsonPropertyName("presentationHint")]
        public string? PresentationHint { get; set; }
    }
}
