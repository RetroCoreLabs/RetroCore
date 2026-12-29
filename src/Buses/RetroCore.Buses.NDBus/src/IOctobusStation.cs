//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Interface for Octobus stations that can respond to messages.
    /// Implement this to create device emulators that respond on the Octobus.
    /// </summary>
    public interface IOctobusStation
    {
        /// <summary>Station number on the Octobus (1-76 octal)</summary>
        byte StationNumber { get; }

        /// <summary>Station type for broadcast message matching</summary>
        OctobusStationType StationType { get; }

        /// <summary>
        /// Handle incoming Octobus frame addressed to this station.
        /// Called when a frame is sent to this station's number or broadcast to its type.
        /// </summary>
        /// <param name="frame">The 16-bit frame received</param>
        /// <param name="sourceStation">Station number of the sender</param>
        /// <returns>Response frame(s) to send back, or null/empty for no response (timeout)</returns>
        ushort[]? HandleFrame(ushort frame, byte sourceStation);

        /// <summary>
        /// Handle Ident request - return station identity response.
        /// Called when an Ident message (C=1, E=0, K=0, M=0) is received.
        /// </summary>
        /// <param name="identNumber">The ident number from the request</param>
        /// <param name="sourceStation">Station number of the requester</param>
        /// <returns>Response frame with this station as source</returns>
        ushort HandleIdentRequest(byte identNumber, byte sourceStation);
    }
}
