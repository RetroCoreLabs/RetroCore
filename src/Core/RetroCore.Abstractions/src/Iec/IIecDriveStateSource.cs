//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Iec
{
    /// <summary>
    /// A drive that can say what its mechanism does. Only drives that run their real ROM have one: the
    /// built-in drives answer with whole files and have no head and no motor.
    /// </summary>
    public interface IIecDriveStateSource
    {
        /// <summary>Reads the state. Call from the machine thread or under the emulation engine's lock.</summary>
        /// <returns>The state now.</returns>
        IecDriveState ReadDriveState();
    }
}
