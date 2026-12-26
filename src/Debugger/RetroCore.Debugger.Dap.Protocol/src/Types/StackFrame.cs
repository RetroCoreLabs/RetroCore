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
    /// One frame in a thread's call stack. Matches the DAP spec plus
    /// <c>instructionPointerReference</c> / <c>moduleId</c> for emulator use cases.
    /// </summary>
    [DapWireType("Type")]
    public class StackFrame
    {
        /// <summary>Adapter-stable frame id — used with <c>scopes</c>, <c>evaluate</c>, <c>setVariable</c>.</summary>
        [JsonPropertyName("id")]
        public int Id { get; set; }

        /// <summary>Frame display name (function name + signature).</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Source file the frame was compiled from, if known.</summary>
        [JsonPropertyName("source")]
        public Source? Source { get; set; }

        /// <summary>1-based line number.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>1-based column number.</summary>
        [JsonPropertyName("column")]
        public int Column { get; set; }

        /// <summary>Inclusive end line of the frame's statement.</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Inclusive end column of the frame's statement.</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }

        /// <summary>True if <c>restartFrame</c> is supported on this frame.</summary>
        [JsonPropertyName("canRestart")]
        public bool? CanRestart { get; set; }

        /// <summary>Opaque reference to the current instruction — used by <c>disassemble</c>.</summary>
        [JsonPropertyName("instructionPointerReference")]
        public string? InstructionPointerReference { get; set; }

        /// <summary>Id of the module the frame belongs to, if any.</summary>
        [JsonPropertyName("moduleId")]
        public string? ModuleId { get; set; }

        /// <summary>UI hint (<c>"normal"</c>, <c>"label"</c>, <c>"subtle"</c>).</summary>
        [JsonPropertyName("presentationHint")]
        public string? PresentationHint { get; set; }
    }
}
