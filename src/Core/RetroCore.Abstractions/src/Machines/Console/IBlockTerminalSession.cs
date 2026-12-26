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
    /// A block terminal's side of one client connection: the shared server's client thread feeds it
    /// every byte the client sends, and tells it when the client is gone.
    /// </summary>
    public interface IBlockTerminalSession
    {
        /// <summary>Takes bytes the client sent, telnet framing included. Called on one thread only.</summary>
        /// <param name="bytes">The bytes; only valid during the call.</param>
        void Feed(ReadOnlySpan<byte> bytes);

        /// <summary>The client's connection has ended; the terminal is free again. Called once.</summary>
        void ClientGone();
    }
}
