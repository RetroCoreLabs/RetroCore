//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// A UDP implementation of <see cref="IAunDatagramChannel"/> — real Econet-over-IP.
    /// A background thread receives datagrams into a queue; the host drains them on the
    /// emulation thread by calling <see cref="Poll"/>, so the bus / ADLC are only ever
    /// touched from one thread. Sends go straight out.
    /// </summary>
    public sealed class UdpAunChannel : IAunDatagramChannel, IDisposable
    {
        private readonly UdpClient _udp;
        private readonly Thread _rxThread;
        private readonly ConcurrentQueue<Inbound> _inbox = new ConcurrentQueue<Inbound>();
        private volatile bool _running;

        /// <inheritdoc/>
        public event AunDatagramReceived? OnDatagram;

        /// <summary>The actual local UDP port the socket is bound to (useful when constructed with port 0 = OS-assigned).</summary>
        public int LocalPort => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

        /// <summary>Bind a UDP socket on <paramref name="listenPort"/> and start receiving.</summary>
        /// <param name="listenPort">Local UDP port to listen on (defaults to the AUN standard port).</param>
        public UdpAunChannel(int listenPort = AunEndpoint.DefaultPort)
        {
            _udp = new UdpClient(listenPort);
            _running = true;
            _rxThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "AUN-rx" };
            _rxThread.Start();
        }

        /// <inheritdoc/>
        public void Send(AunEndpoint to, ReadOnlySpan<byte> datagram)
        {
            byte[] buffer = datagram.ToArray();   // UdpClient.Send needs a byte[]
            IPAddress address = ResolveHost(to.Host);
            _udp.Send(buffer, buffer.Length, new IPEndPoint(address, to.Port));
        }

        /// <summary>
        /// Drain queued inbound datagrams, firing <see cref="OnDatagram"/> for each on the
        /// calling (emulation) thread. Call once per frame from the host loop.
        /// </summary>
        public void Poll()
        {
            while (_inbox.TryDequeue(out Inbound item))
            {
                OnDatagram?.Invoke(item.From, item.Data);
            }
        }

        private void ReceiveLoop()
        {
            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _udp.Receive(ref remote);
                    _inbox.Enqueue(new Inbound(new AunEndpoint(remote.Address.ToString(), remote.Port), data));
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!_running) break; }
            }
        }

        private static IPAddress ResolveHost(string host)
        {
            if (IPAddress.TryParse(host, out IPAddress? ip)) return ip;
            IPAddress[] addresses = Dns.GetHostAddresses(host);
            return addresses.Length > 0 ? addresses[0] : IPAddress.Loopback;
        }

        /// <summary>Stop receiving and release the socket.</summary>
        public void Dispose()
        {
            _running = false;
            _udp.Close();
            _udp.Dispose();
        }

        private readonly struct Inbound
        {
            public readonly AunEndpoint From;
            public readonly byte[] Data;

            public Inbound(AunEndpoint from, byte[] data)
            {
                From = from;
                Data = data;
            }
        }
    }
}
