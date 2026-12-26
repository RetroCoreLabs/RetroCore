//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>
    /// Step granularity for <c>next</c>/<c>stepIn</c>/<c>stepOut</c>/<c>stepBack</c>.
    /// Most emulator debuggers default to <see cref="Instruction"/> because there's
    /// no source map.
    /// </summary>
    public enum SteppingGranularity
    {
        /// <summary>Step one statement (requires line-to-PC map).</summary>
        [EnumMember(Value = "statement")]
        Statement,

        /// <summary>Step one line.</summary>
        [EnumMember(Value = "line")]
        Line,

        /// <summary>Step exactly one machine instruction.</summary>
        [EnumMember(Value = "instruction")]
        Instruction
    }
}
