//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    /// <summary>
    /// Switches on TCP keep-alive probes for a line socket (TelnetServer's client, TelnetClient).
    /// </summary>
    /// <remarks>
    /// A peer that closes its connection tells us so. A peer that just goes away (power off, cable
    /// pulled, a gateway box unplugged) tells us nothing: with no traffic of our own the operating
    /// system keeps the connection "established" for ever, and the line looks up. Found 2026-12-23:
    /// an ESP32 gateway was unplugged and its connection to D100's HDLC port stayed in the
    /// connection list until D100's own frames had failed to be delivered. With keep-alive the
    /// operating system asks an idle peer whether it is there, and reports the connection broken
    /// when it does not answer; the line code then sees the drop the same way as a normal close
    /// (carrier off, see TelnetModem.SetConnected).
    /// </remarks>
    public static class TcpKeepAlive
    {
        /// <summary>Seconds a connection may be silent before the first probe is sent.</summary>
        public const int IdleSeconds = 5;

        /// <summary>Seconds between probes once they have started.</summary>
        public const int IntervalSeconds = 1;

        /// <summary>Unanswered probes before the connection is reported broken.</summary>
        public const int ProbeCount = 3;

        /// <summary>
        /// Switch keep-alive on for <paramref name="socket"/>: first probe after
        /// <see cref="IdleSeconds"/> of silence, then one every <see cref="IntervalSeconds"/>, broken
        /// after <see cref="ProbeCount"/> unanswered probes (about 8 seconds in all).
        /// </summary>
        /// <param name="socket">A connected TCP socket.</param>
        /// <returns>
        /// True when every setting was taken. False when the operating system refused one (logged
        /// as an error): the line still works, but a peer that vanishes is then found late or not at all.
        /// </returns>
        public static bool Enable(Socket socket)
        {
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, IdleSeconds);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, IntervalSeconds);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, ProbeCount);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TcpKeepAlive: could not switch keep-alive on: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }
    }
}
