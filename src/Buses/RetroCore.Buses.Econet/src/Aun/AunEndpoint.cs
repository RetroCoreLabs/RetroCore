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
    /// An AUN (Acorn Universal Networking) peer endpoint — the host and UDP port a remote
    /// Econet station is reached at. Value type so it can key the station ↔ endpoint maps.
    /// </summary>
    public readonly struct AunEndpoint : IEquatable<AunEndpoint>
    {
        /// <summary>
        /// The de-facto standard AUN UDP port, required by RISC OS / BeebEm (AUN mode) /
        /// PiEconetBridge peers — target it explicitly when mapping such a host.
        /// </summary>
        public const int AunStandardPort = 32768;

        /// <summary>
        /// The default UDP port RetroCore binds and connects on when none is given (chosen to
        /// avoid clashing with a real AUN service; used for emulator-to-emulator links). To reach
        /// a RISC OS / BeebEm / PiEconetBridge host, map it to <see cref="AunStandardPort"/>.
        /// </summary>
        public const int DefaultPort = 25232;

        /// <summary>Construct an endpoint from a host (name or dotted IP) and UDP port.</summary>
        /// <param name="host">Host name or dotted-quad IP address.</param>
        /// <param name="port">UDP port (defaults to <see cref="DefaultPort"/>).</param>
        public AunEndpoint(string host, int port = DefaultPort)
        {
            Host = host ?? string.Empty;
            Port = port;
        }

        /// <summary>Host name or dotted-quad IP address.</summary>
        public string Host { get; }

        /// <summary>UDP port.</summary>
        public int Port { get; }

        /// <inheritdoc/>
        public bool Equals(AunEndpoint other) =>
            Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is AunEndpoint other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            (Host == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Host)) * 397 ^ Port;

        /// <inheritdoc/>
        public override string ToString() => Host + ":" + Port;
    }
}
