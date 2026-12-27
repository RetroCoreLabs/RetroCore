//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Concurrent;
using System.Collections.Generic;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Test backend for the ND Ethernet II cards: no wire. Frames the card sends are recorded;
    /// frames the test injects wait in a queue and are handed to the card by <see cref="Poll"/>,
    /// exactly like RetroIO's real backends (pcap, NAT, links), which never call the card from
    /// their own threads. Records the thread every received frame was handed over on, so a test
    /// can prove delivery happens on the emulation thread.
    /// </summary>
    internal sealed class FakeEthernetBackend : IEthernetBackend, IEthernetGuestAddresses
    {
        private readonly ConcurrentQueue<byte[]> _inbound = new ConcurrentQueue<byte[]>();
        private readonly object _sentLock = new object();
        private readonly List<byte[]> _sent = new List<byte[]>();
        private readonly List<string> _addressCalls = new List<string>();

        /// <inheritdoc/>
        public event EthernetFrameHandler? OnFrameReceived;

        /// <inheritdoc/>
        public bool IsRunning { get; private set; }

        /// <summary>Number of Poll calls.</summary>
        public int Polls { get; private set; }

        /// <summary>Managed thread id of the last Poll that handed over a frame, or -1.</summary>
        public int DeliveryThreadId { get; private set; } = -1;

        /// <summary>Frames received from the card, in order.</summary>
        public byte[][] Sent
        {
            get
            {
                lock (_sentLock)
                {
                    return _sent.ToArray();
                }
            }
        }

        /// <summary>
        /// Every IEthernetGuestAddresses call in order, as "add 08:00:26:d2:00:00" or
        /// "remove ...", with the managed thread id it came on after a '@'.
        /// </summary>
        public string[] AddressCalls => _addressCalls.ToArray();

        /// <summary>Frames injected and not yet handed over.</summary>
        public int Waiting => _inbound.Count;

        /// <inheritdoc/>
        public void Start() { IsRunning = true; }

        /// <inheritdoc/>
        public void Stop() { IsRunning = false; }

        /// <inheritdoc/>
        public void Send(byte[] frame, int offset, int length)
        {
            byte[] copy = new byte[length];
            System.Array.Copy(frame, offset, copy, 0, length);
            lock (_sentLock)
            {
                _sent.Add(copy);
            }
        }

        /// <inheritdoc/>
        public void Poll()
        {
            Polls++;
            while (_inbound.TryDequeue(out byte[]? frame))
            {
                DeliveryThreadId = System.Environment.CurrentManagedThreadId;
                OnFrameReceived?.Invoke(frame, 0, frame.Length);
            }
        }

        /// <inheritdoc/>
        public bool AddGuestAddress(System.ReadOnlySpan<byte> mac)
        {
            _addressCalls.Add("add " + Hex(mac) + "@" + System.Environment.CurrentManagedThreadId);
            return true;
        }

        /// <inheritdoc/>
        public bool RemoveGuestAddress(System.ReadOnlySpan<byte> mac)
        {
            _addressCalls.Add("remove " + Hex(mac) + "@" + System.Environment.CurrentManagedThreadId);
            return true;
        }

        private static string Hex(System.ReadOnlySpan<byte> mac)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(17);
            for (int i = 0; i < mac.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(':');
                }
                sb.Append(mac[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Queues a frame "from the wire"; any thread. The card sees it at its next Poll.</summary>
        public void Inject(byte[] frame, int length)
        {
            byte[] copy = new byte[length];
            System.Array.Copy(frame, 0, copy, 0, length);
            _inbound.Enqueue(copy);
        }
    }
}
