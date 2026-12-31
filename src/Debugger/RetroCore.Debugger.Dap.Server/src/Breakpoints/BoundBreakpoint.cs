//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// A break point whose address alone does not decide: on a physical address, on a program level or in one
    /// program. There are few of these, so they are held against each instruction one after the other.
    /// </summary>
    public sealed class BoundBreakpoint
    {
        /// <summary>
        /// Where it stops. A field: it is read for each instruction while such a break point is set.
        /// </summary>
        public readonly BreakpointPlace Place;

        /// <summary>
        /// Creates the break point, switched on.
        /// </summary>
        /// <param name="entry">
        /// Its line in the table.
        /// </param>
        /// <param name="check">
        /// Its condition, hit count and message, or null when it stops every time.
        /// </param>
        public BoundBreakpoint(DapBreakpointTable.BreakpointEntry entry, DapBreakpointCheck? check)
        {
            Entry = entry;
            Place = entry.Place;
            Check = check;
        }

        /// <summary>
        /// Gets its line in the table.
        /// </summary>
        public DapBreakpointTable.BreakpointEntry Entry { get; }

        /// <summary>
        /// Gets its condition, hit count and message, or null when it stops every time.
        /// </summary>
        public DapBreakpointCheck? Check { get; }

        /// <summary>
        /// Gets on or off, count and last time.
        /// </summary>
        public DapBreakpointUse Use { get; } = new DapBreakpointUse();
    }
}
