//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Iec
{
    /// <summary>A serial bus that can say what the drives on it do, see <see cref="IIecDriveStateSource"/>.</summary>
    public interface IIecDriveStates
    {
        /// <summary>Reads a drive's state. Call from the machine thread or under the emulation engine's lock.</summary>
        /// <param name="device">The device number.</param>
        /// <returns>The state; null when no such device is there or it has no mechanism to show.</returns>
        IecDriveState? ReadDriveState(int device);
    }
}
