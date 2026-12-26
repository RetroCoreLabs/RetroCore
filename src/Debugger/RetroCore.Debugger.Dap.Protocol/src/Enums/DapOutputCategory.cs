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
    /// Output event category — tells the client UI how to route/style the bytes.
    /// </summary>
    public enum DapOutputCategory
    {
        /// <summary>Debug adapter's own console — typically rendered as a separate pane.</summary>
        [EnumMember(Value = "console")]
        Console,

        /// <summary>Debuggee's stdout — typically routed to the debug console/terminal view.</summary>
        [EnumMember(Value = "stdout")]
        Stdout,

        /// <summary>Debuggee's stderr — typically styled differently (red) in the UI.</summary>
        [EnumMember(Value = "stderr")]
        Stderr,

        /// <summary>Telemetry data — clients may collect or silently discard.</summary>
        [EnumMember(Value = "telemetry")]
        Telemetry,

        /// <summary>High-priority message that clients should surface prominently.</summary>
        [EnumMember(Value = "important")]
        Important,

        /// <summary>Incremental progress text from a long-running operation.</summary>
        [EnumMember(Value = "progress")]
        Progress,

        /// <summary>Logger output — may be filtered out in UI by default.</summary>
        [EnumMember(Value = "log")]
        Log
    }
}
