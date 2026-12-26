//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server; excluded from the net10.0-browser build.
#if !BROWSER
using System;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The connection to one client of the shared serial server, whatever carries it: a telnet
    /// socket (<see cref="TelnetClientLink"/>) or an SSH channel (<see cref="SshClientLink"/>).
    /// </summary>
    /// <remarks>
    /// The menu, picking a port, the menu key and leaving are the same for every kind of client, so
    /// they live once in <see cref="SharedPortClient"/>; a link only moves bytes. What a client types
    /// arrives already cleaned of the carrier's own control bytes (telnet commands); what is written
    /// goes out as it is.
    /// </remarks>
    internal abstract class SharedClientLink
    {
        /// <summary>
        /// Gets who the client is, as the port list shows it: <c>telnet from 192.168.1.20</c> or
        /// <c>ssh login lab</c>.
        /// </summary>
        internal abstract string Holder { get; }

        /// <summary>
        /// Waits for what the client types and copies it into <paramref name="buffer"/>.
        /// </summary>
        /// <param name="buffer">Where the bytes go.</param>
        /// <returns>
        /// The number of bytes copied; 0 when what arrived was only the carrier's own control bytes;
        /// -1 when the client is gone.
        /// </returns>
        internal abstract int Read(byte[] buffer);

        /// <summary>
        /// Sends bytes to the client. Never throws when the client is gone: the next
        /// <see cref="Read"/> says so.
        /// </summary>
        /// <param name="bytes">The bytes.</param>
        internal abstract void Write(ReadOnlySpan<byte> bytes);

        /// <summary>
        /// Ends the connection. Safe to call more than once and from any thread; a waiting
        /// <see cref="Read"/> returns -1.
        /// </summary>
        internal abstract void Close();
    }
}
#endif
