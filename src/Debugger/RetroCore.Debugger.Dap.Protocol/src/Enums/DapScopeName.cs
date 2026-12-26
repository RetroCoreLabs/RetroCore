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
    /// Canonical scope names used in the <c>scopes</c> response. These are the
    /// DAP-standard labels clients expect — adapters may of course emit
    /// additional scopes with arbitrary names.
    /// </summary>
    public enum DapScopeName
    {
        /// <summary>Unrecognised/custom scope (falls back to free-form string on the wire).</summary>
        Other = 0,

        /// <summary>Function arguments.</summary>
        [EnumMember(Value = "Arguments")]
        Arguments,

        /// <summary>Function-local variables.</summary>
        [EnumMember(Value = "Locals")]
        Locals,

        /// <summary>CPU registers — primary use case for emulator debugging.</summary>
        [EnumMember(Value = "Registers")]
        Registers,

        /// <summary>Global variables.</summary>
        [EnumMember(Value = "Globals")]
        Globals
    }
}
