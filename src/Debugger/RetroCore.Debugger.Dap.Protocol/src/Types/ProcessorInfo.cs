//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// One processor of the machine in the answer of <c>listProcessors</c> (RetroCore-custom).
    /// </summary>
    [DapWireType("Type")]
    public class ProcessorInfo
    {
        /// <summary>
        /// Gets or sets the id of the processor in the <c>threads</c> answer. Left out for a processor that is
        /// debugged over a port of its own.
        /// </summary>
        [JsonPropertyName("threadId")]
        public int? ThreadId { get; set; }

        /// <summary>
        /// Gets or sets the name, as break points and the <c>cpu.list</c> command use it.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>
        /// Gets or sets the kind of processor.
        /// </summary>
        [JsonPropertyName("type")]
        public string Type { get; set; } = "";

        /// <summary>
        /// Gets or sets a value indicating whether it is the main processor of the machine.
        /// </summary>
        [JsonPropertyName("primary")]
        public bool Primary { get; set; }

        /// <summary>
        /// Gets or sets the TCP port of a processor that is debugged over a port of its own.
        /// </summary>
        [JsonPropertyName("port")]
        public int? Port { get; set; }

        /// <summary>
        /// Gets or sets the address spaces an instruction break point can name.
        /// </summary>
        [JsonPropertyName("instructionAddressSpaces")]
        public List<DapDataAddressSpace> InstructionAddressSpaces { get; set; } = new List<DapDataAddressSpace>();

        /// <summary>
        /// Gets or sets the ways to name one program. Empty when the processor has none.
        /// </summary>
        [JsonPropertyName("programs")]
        public List<ProgramKindInfo> Programs { get; set; } = new List<ProgramKindInfo>();
    }

    /// <summary>
    /// One way a processor tells programs apart, with the value now.
    /// </summary>
    [DapWireType("Type")]
    public class ProgramKindInfo
    {
        /// <summary>
        /// Gets or sets the word in front of the value: <c>context</c> in <c>#context:3</c>.
        /// </summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "";

        /// <summary>
        /// Gets or sets what the value is, in plain words.
        /// </summary>
        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        /// <summary>
        /// Gets or sets the program that runs now, as a break point takes it (<c>context:3</c>). Left out while
        /// address translation is off.
        /// </summary>
        [JsonPropertyName("current")]
        public string? Current { get; set; }
    }
}
