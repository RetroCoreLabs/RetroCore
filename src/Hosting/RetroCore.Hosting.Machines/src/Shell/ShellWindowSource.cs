//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// Holds the host's window for the <c>ui.*</c> commands. The host is built before its window, so
    /// the window is put in afterwards.
    /// </summary>
    public sealed class ShellWindowSource
    {
        /// <summary>Gets or sets the window, or null while there is none.</summary>
        public IShellWindow? Window { get; set; }
    }
}
