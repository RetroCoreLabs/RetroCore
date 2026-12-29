//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>What <see cref="DriveCommandTable"/> needs of a computer on the serial bus.</summary>
    internal interface IDriveCommandHost
    {
        /// <summary>Opens a channel with a text.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="text">The text.</param>
        void Open(int channel, string text);

        /// <summary>Sends bytes to a channel; on channel 15 they are a command.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="data">The bytes.</param>
        void Write(int channel, byte[] data);

        /// <summary>Reads a channel to its end.</summary>
        /// <param name="channel">The channel.</param>
        /// <returns>The bytes.</returns>
        byte[] Read(int channel);

        /// <summary>Closes a channel.</summary>
        /// <param name="channel">The channel.</param>
        void Close(int channel);

        /// <summary>Reads the status line.</summary>
        /// <returns>The line without its carriage return.</returns>
        string Status();
    }
}
