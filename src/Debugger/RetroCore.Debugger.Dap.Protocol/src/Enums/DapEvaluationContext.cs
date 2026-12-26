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
    /// Context in which an <c>evaluate</c> request was issued. Adapters typically
    /// format the result differently depending on where the client will render it.
    /// </summary>
    public enum DapEvaluationContext
    {
        /// <summary>Watch window — format like a variable value.</summary>
        [EnumMember(Value = "watch")]
        Watch,

        /// <summary>REPL / debug-console input.</summary>
        [EnumMember(Value = "repl")]
        Repl,

        /// <summary>Hover tooltip — short, unambiguous formatting preferred.</summary>
        [EnumMember(Value = "hover")]
        Hover,

        /// <summary>Copy-to-clipboard context — plain-text formatting.</summary>
        [EnumMember(Value = "clipboard")]
        Clipboard,

        /// <summary>The variables view requested this evaluation (used for lazy child load).</summary>
        [EnumMember(Value = "variables")]
        Variables
    }
}
