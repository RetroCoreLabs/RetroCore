//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Debugger.Dap.Protocol.Serialization
{
    /// <summary>
    /// Marks a class as a DAP wire type — a request DTO, response-body DTO, event-body
    /// DTO, or complex type that appears on the wire. The parity test suite reflects
    /// over the Protocol assembly looking for this attribute and runs a JSON round-trip
    /// assertion on every decorated type; forgetting to decorate a new DTO means it
    /// won't be covered by the generic round-trip test.
    /// </summary>
    /// <remarks>
    /// No runtime effect on serialization itself — <see cref="System.Text.Json"/>
    /// ignores it. This is purely a discovery marker for tests.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class DapWireTypeAttribute : Attribute
    {
        /// <summary>
        /// Optional short category label (e.g., <c>"Request"</c>, <c>"Event"</c>)
        /// so parity reports can group the types. When omitted the test defaults to
        /// inferring the category from the type name or namespace.
        /// </summary>
        public string? Category { get; }

        /// <summary>Default — no category.</summary>
        public DapWireTypeAttribute() { }

        /// <summary>Mark with an explicit category label.</summary>
        public DapWireTypeAttribute(string category) { Category = category; }
    }
}
