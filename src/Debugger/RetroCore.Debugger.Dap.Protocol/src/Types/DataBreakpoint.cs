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
    /// <summary>
    /// Data breakpoint (watchpoint) request DTO. The <see cref="AddressSpace"/>
    /// field is a <c>libdap</c> extension — upstream DAP only has a single
    /// (implicit virtual) address space.
    /// </summary>
    [DapWireType("Type")]
    public class DataBreakpoint
    {
        /// <summary>The start of a <see cref="DataId"/> that names a CPU register: <c>reg:A</c>.</summary>
        public const string RegisterPrefix = "reg:";

        /// <summary>
        /// Added to the number of a break point on a register, so that it is never the number of
        /// a break point on memory or on an instruction. A client may show the number without it.
        /// </summary>
        public const int RegisterNumberBase = 0x40000000;

        /// <summary>Opaque data identifier returned by <c>dataBreakpointInfo</c>.</summary>
        [JsonPropertyName("dataId")]
        public string DataId { get; set; } = "";

        /// <summary>Read / Write / ReadWrite.</summary>
        [JsonIgnore]
        public DapDataAccessType AccessType
        {
            get => _accessType;
            set
            {
                _accessType = value;
                HasAccessType = true;
            }
        }

        private DapDataAccessType _accessType;

        /// <summary>
        /// Whether <see cref="AccessType"/> was given. The standard lets a client leave it out.
        /// </summary>
        [JsonIgnore]
        public bool HasAccessType { get; private set; }

        // On the wire the field is there only when it was given.
        [JsonInclude]
        [JsonPropertyName("accessType")]
        private DapDataAccessType? AccessTypeOnTheWire
        {
            get => HasAccessType ? _accessType : null;
            set
            {
                if (value.HasValue) AccessType = value.Value;
            }
        }

        /// <summary>Conditional expression.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }

        /// <summary>Hit-count expression.</summary>
        [JsonPropertyName("hitCondition")]
        public string? HitCondition { get; set; }

        /// <summary>
        /// A message to send to the client instead of stopping. Parts in curly brackets are
        /// worked out in the language of break point conditions: <c>{PC}</c>, <c>{A + 1}</c>,
        /// <c>{[0x700]}</c>, and on a break point on memory <c>{ADDRESS}</c> and <c>{VALUE}</c>. The standard has this field on source break points only.
        /// </summary>
        [JsonPropertyName("logMessage")]
        public string? LogMessage { get; set; }

        /// <summary>Virtual (default) / physical / ispace / dspace — libdap extension.</summary>
        [JsonPropertyName("addressSpace")]
        public DapDataAddressSpace AddressSpace { get; set; }

        /// <summary>
        /// Program Interrupt Level (libdap extension). Used by ND-100 to filter
        /// watchpoints to a specific PIL context. Wire encoding: optional <c>@N</c>
        /// suffix on the <see cref="DataId"/> string, or this structured field.
        /// -1 = match any PIL / current PIL; 0–15 = specific level. Machines
        /// without PIL support report <c>verified=false</c> when this is non-negative.
        /// </summary>
        [JsonPropertyName("pil")]
        public sbyte Pil { get; set; } = -1;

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
