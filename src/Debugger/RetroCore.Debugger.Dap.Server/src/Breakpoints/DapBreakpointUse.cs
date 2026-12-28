//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// What is kept about one break point besides where it is: whether it is switched on, how
    /// many times the machine came to it while it was on, and when it last did.
    /// </summary>
    /// <remarks>
    /// "Came to it" is counted whether the machine stopped there or not: a break point whose
    /// condition does not hold, or that only writes a log line, is counted all the same (the
    /// old ND-100 debugger counted the same way). The count and the time start again when a
    /// client sets its list of break points anew, because that makes new break points.
    /// </remarks>
    public sealed class DapBreakpointUse
    {
        // The instruction count at the last counted arrival; a second question inside the same
        // instruction (the two bytes of a 16-bit access, a CPU that asks again) is not a new one.
        private long _lastInstruction = -1;

        /// <summary>True while the break point is switched on. A new break point is on.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>How many times the machine came to the break point while it was on.</summary>
        public long Reached { get; private set; }

        /// <summary>When the machine last came to it (UTC), or null while it has not been there.</summary>
        public DateTime? LastReachedUtc { get; private set; }

        /// <summary>
        /// Notes that the machine came to the break point.
        /// </summary>
        /// <param name="instruction">The CPU's count of instructions run so far; the same count twice is one arrival.</param>
        public void NoteReached(long instruction)
        {
            if (instruction == _lastInstruction) return;
            _lastInstruction = instruction;
            Reached++;
            // The time is for the person at the debugger, so it is the host's clock.
            LastReachedUtc = DateTime.UtcNow;
        }

        /// <summary>The last arrival as text in the round-trip form, or null.</summary>
        /// <returns>For example <c>2026-12-28T01:02:03.0000000Z</c>.</returns>
        public string? LastReachedText()
        {
            return LastReachedUtc.HasValue ? LastReachedUtc.Value.ToString("O", CultureInfo.InvariantCulture) : null;
        }
    }
}
