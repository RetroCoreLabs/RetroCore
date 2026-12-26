//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// What a station link knows about the TCP connection behind it, for the greeting screen
    /// (<see cref="Ibm3270Greeting"/>). A link that does not have this is greeted with "not known"
    /// in those places.
    /// </summary>
    public interface IDisplayStationPeer
    {
        /// <summary>
        /// Gets this computer's address and port the client connected to, such as
        /// <c>127.0.0.1:3270</c>, or an empty string when the link does not know it.
        /// </summary>
        string ServerEndPoint { get; }

        /// <summary>
        /// Gets the client's address and port, such as <c>127.0.0.1:51234</c> (only the address
        /// when the port is not known), or an empty string when the link does not know it.
        /// </summary>
        string ClientEndPoint { get; }

        /// <summary>Gets the terminal type the client gave, such as <c>IBM-3279-2-E</c>, or an empty string.</summary>
        string TerminalType { get; }

        /// <summary>
        /// Gets the display model (2 to 5) the client's session runs at, which sets the size of
        /// the display's alternate screen, or 0 when the link does not know it (the display then
        /// keeps the model it was set up with).
        /// </summary>
        int Model { get; }
    }
}
