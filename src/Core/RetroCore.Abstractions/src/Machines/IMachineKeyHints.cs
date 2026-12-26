//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// A running machine that says which keys on the PC keyboard do something special on it.
    /// </summary>
    /// <remarks>
    /// The normal list is written in the machine's metadata (<see cref="MachineAttribute.KeyHints"/>).
    /// A machine that is built in a way where a hint is not true (a Sun started with only a serial
    /// console has no Sun keyboard, so its abort key does nothing) changes the list in its set-up
    /// code. A host reads the list from the running machine through this interface, so it shows
    /// what holds for the machine as it was built.
    /// </remarks>
    public interface IMachineKeyHints
    {
        /// <summary>
        /// The key hints for this machine as it was built, most important first. Each one is a
        /// short text such as <c>F11+A = abort (Sun L1-A)</c>. Empty when there are none.
        /// </summary>
        IReadOnlyList<string> KeyHints { get; }
    }
}
