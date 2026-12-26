//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Classifies why a debugger attached to a machine paused execution. Maps onto the
    /// DAP "stopped" event's <c>reason</c> field when routed through
    /// <c>RetroCore.Debugger.Dap</c>.
    /// </summary>
    public enum DebuggerStopReason
    {
        /// <summary>Not stopped — execution active.</summary>
        None,

        /// <summary>A code breakpoint at the current PC fired.</summary>
        Breakpoint,

        /// <summary>A data watchpoint on a memory or I/O address fired.</summary>
        Watchpoint,

        /// <summary>The debugger performed a single step (Over / Into / Out) and it completed.</summary>
        Step,

        /// <summary>User-initiated pause (Ctrl+C in a debugger UI, Pause button).</summary>
        Pause,

        /// <summary>CPU reached a HLT / HALT instruction.</summary>
        Halt,

        /// <summary>A CPU exception (illegal opcode, bus error, address error, unimplemented trap).</summary>
        Exception,

        /// <summary>The entry-point breakpoint on program launch fired.</summary>
        Entry,
    }
}
