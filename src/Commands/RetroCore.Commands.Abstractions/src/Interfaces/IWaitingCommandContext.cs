//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// A context whose caller is a thread of its own that may be held up for a while, such as a call
    /// from the MCP server. A command that waits for something to happen in the running machine waits
    /// on this caller's thread; for any other caller it returns at once and writes its answer later,
    /// so it never holds up the window or the machine.
    /// </summary>
    public interface IWaitingCommandContext : ICommandContext
    {
        /// <summary>
        /// Runs a command line, its output going where this context's goes. For what must happen after
        /// the waiting has begun, such as typing at the machine.
        /// </summary>
        /// <param name="line">The command line.</param>
        /// <returns>Empty when it went well, else what went wrong.</returns>
        string RunCommand(string line);
    }
}
