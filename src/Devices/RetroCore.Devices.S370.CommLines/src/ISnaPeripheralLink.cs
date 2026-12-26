//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// What carries the path information units (FID2 transmission header, request/response header,
    /// unit) between the SNA half of a 3274 (<see cref="Ibm3274Sna"/>) and its boundary node.
    /// </summary>
    /// <remarks>
    /// <para>Two things implement it: <see cref="Ibm3274SdlcStation"/>, the 3274's own SDLC link
    /// half on a line of a real 3705 (the frames come from the 3705's program), and the boundary
    /// function of the high-level emulation of NCP in RetroCore.Devices.S370.Comm3705, which hands
    /// the 3274 the PIUs that NCP would have sent over the line. The 3274's SNA logic is the same
    /// code in both cases; there is no second copy of it.</para>
    /// <para>Everything runs on the machine thread.</para>
    /// </remarks>
    public interface ISnaPeripheralLink
    {
        /// <summary>Raised for a whole message from the boundary node: FID2 transmission header, request/response header and unit.</summary>
        event SdlcMessageReceived? MessageReceived;

        /// <summary>Raised when the link was set or ended: the physical unit is no longer active.</summary>
        event SdlcLinkReset? LinkReset;

        /// <summary>Raised just before the link takes what waits to be sent (an SDLC poll, or a pass of the boundary node), so the units can queue first.</summary>
        event SdlcAnswering? Answering;

        /// <summary>Queue one message from the 3274 to the boundary node.</summary>
        /// <param name="message">FID2 transmission header, request/response header and unit.</param>
        /// <returns>False when the link cannot take it now (not in normal response mode, or full); the 3274 keeps it and tries at the next pass.</returns>
        bool Send(ReadOnlySpan<byte> message);

        /// <summary>A problem of the SNA side that does not stop the link, said in plain words.</summary>
        /// <param name="message">The problem.</param>
        void Report(string message);
    }
}
