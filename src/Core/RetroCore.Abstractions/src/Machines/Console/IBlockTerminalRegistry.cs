//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// The block terminals (IBM 3270 display stations) a machine offers through its shared serial
    /// server, next to the character ports of <see cref="ICharacterDeviceRegistry"/>.
    /// </summary>
    /// <remarks>
    /// <para>Added 2026-12-02 (serial-port-shared-server-design.md, "3270 terminals"): Ronny decided
    /// that 3270 terminals share the machine's one shared-server port instead of each display
    /// station listening on a port of its own. A block terminal is not a byte stream, so it is not
    /// an <see cref="IMachineConsole"/>; the server hands a 3270 client to an
    /// <see cref="IBlockTerminalEndpoint"/>, which runs the terminal protocol itself.</para>
    /// <para>Implemented by <c>CharacterDeviceManager</c> (in <c>Machines.Base</c>); the shared
    /// server finds it by asking whether its <see cref="ICharacterDeviceRegistry"/> is also one of
    /// these, so a host needs no change to offer 3270s. A separate interface, so every existing
    /// <see cref="ICharacterDeviceRegistry"/> keeps compiling unchanged.</para>
    /// <para>Safe to read from any thread.</para>
    /// </remarks>
    public interface IBlockTerminalRegistry
    {
        /// <summary>
        /// Gets the block terminals offered through the shared server now, in the order the machine
        /// registered them (its device list order). A copy taken now.
        /// </summary>
        IReadOnlyList<IBlockTerminalEndpoint> BlockTerminals { get; }
    }
}
