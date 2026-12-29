//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A machine whose cartridges can have buttons of their own, such as the freeze button of an Action
    /// Replay.
    /// </summary>
    public interface ICartridgeButtonMachine : ICartridgeMachine
    {
        /// <summary>Gets the names of the buttons on the cartridge in the slot; empty when it has none.</summary>
        IReadOnlyList<string> CartridgeButtons { get; }

        /// <summary>
        /// Presses a button of the cartridge for a moment of the machine's time. The machine lets go by itself.
        /// </summary>
        /// <param name="name">A name from <see cref="CartridgeButtons"/>, upper or lower case.</param>
        /// <returns><see langword="false"/> when the cartridge has no such button.</returns>
        bool PressCartridgeButton(string name);
    }
}
