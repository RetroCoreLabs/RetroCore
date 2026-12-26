//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The way from the device to the screen and keyboard the operator really looks at: today a
    /// TN3270 client over TCP (<see cref="Tn3270Server"/>), in a test an in-memory stand-in.
    /// </summary>
    /// <remarks>
    /// Records go out in the TN3270 (SNA) form, command byte first (GA23-0059-4 page 3-2), one
    /// record per call. Only the machine thread calls it.
    /// </remarks>
    public interface IDisplayStationLink
    {
        /// <summary>Send one outbound 3270 record to the station.</summary>
        /// <param name="record">The record, command byte first.</param>
        void SendRecord(ReadOnlySpan<byte> record);
    }
}
