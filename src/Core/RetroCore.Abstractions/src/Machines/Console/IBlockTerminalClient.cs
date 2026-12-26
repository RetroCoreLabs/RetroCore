//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// The connection to a block-terminal client of the shared serial server, as the terminal's
    /// endpoint sees it: raw bytes out, and a way to end it. The server keeps reading the client and
    /// passes what arrives to the <see cref="IBlockTerminalSession"/>.
    /// </summary>
    public interface IBlockTerminalClient
    {
        /// <summary>Gets who the client is, such as <c>tn3270 from 192.168.1.20</c>.</summary>
        string Holder { get; }

        /// <summary>
        /// Gets this computer's address and port the client connected to, such as
        /// <c>127.0.0.1:3271</c>, or an empty string when the connection does not know it.
        /// </summary>
        string ServerEndPoint => string.Empty;

        /// <summary>
        /// Gets the client's address and port, such as <c>127.0.0.1:51234</c>, or an empty string
        /// when the connection does not know it.
        /// </summary>
        string ClientEndPoint => string.Empty;

        /// <summary>
        /// Sends bytes to the client as they are (telnet framing included). Never throws when the
        /// client is gone. Safe from any thread, but it waits on the network: a device must not call
        /// it from the machine thread directly.
        /// </summary>
        /// <param name="bytes">The bytes.</param>
        void Write(ReadOnlySpan<byte> bytes);

        /// <summary>Ends the connection. Safe to call more than once and from any thread.</summary>
        void Close();
    }
}
