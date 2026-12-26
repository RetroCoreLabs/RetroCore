//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// Raised when an AUN datagram arrives from a peer. The span is valid only for the
    /// duration of the call — copy it to retain.
    /// </summary>
    /// <param name="from">The endpoint the datagram came from.</param>
    /// <param name="datagram">The datagram bytes (AUN header + payload).</param>
    public delegate void AunDatagramReceived(AunEndpoint from, ReadOnlySpan<byte> datagram);

    /// <summary>
    /// The datagram transport an <see cref="EconetAunGateway"/> bridges Econet over. The
    /// real implementation is a UDP socket (<see cref="UdpAunChannel"/>); tests use an
    /// in-memory loopback so the gateway can be exercised without sockets.
    /// </summary>
    public interface IAunDatagramChannel
    {
        /// <summary>Raised for each datagram received from a peer.</summary>
        event AunDatagramReceived OnDatagram;

        /// <summary>Send a datagram to a peer endpoint.</summary>
        /// <param name="to">The destination endpoint.</param>
        /// <param name="datagram">The datagram bytes to send.</param>
        void Send(AunEndpoint to, ReadOnlySpan<byte> datagram);
    }
}
