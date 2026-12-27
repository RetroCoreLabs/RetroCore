//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The far end of one HDLC card's TCP line, held by the test: a listening socket on a port the
    /// system picks (so parallel runs never collide), the card connects to it as a client, and the
    /// test reads and writes the raw line bytes. Frames are decoded with <see cref="HdlcLineCodec"/>.
    /// </summary>
    internal sealed class HdlcLoopbackPeer : IDisposable
    {
        private readonly TcpListener listener;
        private Socket? socket;
        private readonly byte[] readBuffer = new byte[8192];

        public HdlcLoopbackPeer()
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        /// <summary>The port the card must connect to.</summary>
        public int Port { get; }

        /// <summary>The proxy string that makes a card connect here.</summary>
        public string ClientProxy => $"CLIENT;127.0.0.1;{Port}";

        /// <summary>Frames the card sent, decoded.</summary>
        public HdlcLineCodec Received { get; } = new HdlcLineCodec();

        /// <summary>Every raw byte the card sent, in order.</summary>
        public System.Collections.Generic.List<byte> RawReceived { get; } = new System.Collections.Generic.List<byte>();

        /// <summary>Wait (up to the timeout) for the card's connection.</summary>
        public bool Accept(TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                if (listener.Pending())
                {
                    socket = listener.AcceptSocket();
                    socket.NoDelay = true;
                    return true;
                }
                System.Threading.Thread.Sleep(1);
            }
            return false;
        }

        /// <summary>Put bytes on the line towards the card.</summary>
        public void Send(ReadOnlySpan<byte> bytes)
        {
            if (socket == null) throw new InvalidOperationException("no connection");
            int sent = 0;
            while (sent < bytes.Length)
            {
                sent += socket.Send(bytes.Slice(sent));
            }
        }

        /// <summary>Read whatever the card has sent so far (does not wait).</summary>
        public void Pump()
        {
            if (socket == null) return;
            while (socket.Available > 0)
            {
                int n = socket.Receive(readBuffer);
                if (n <= 0) return;
                for (int i = 0; i < n; i++)
                {
                    RawReceived.Add(readBuffer[i]);
                }
                Received.Feed(readBuffer.AsSpan(0, n));
            }
        }

        public void Dispose()
        {
            try { socket?.Shutdown(SocketShutdown.Both); } catch (SocketException) { }
            socket?.Dispose();
            listener.Stop();
        }
    }
}
