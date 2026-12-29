//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// A terminal whose set-up memory decides whether it starts on its host line or in local mode,
    /// where the keyboard only writes on its own screen.
    /// </summary>
    public interface IHostLineTerminal
    {
        /// <summary>
        /// Puts the terminal's Online switch on in its set-up memory, as an operator does in the
        /// set-up menu. It counts from the next start of the terminal. The change is not marked to be
        /// saved; the terminal saves it with the next set-up change an operator makes.
        /// </summary>
        void SwitchOnline();
    }
}
