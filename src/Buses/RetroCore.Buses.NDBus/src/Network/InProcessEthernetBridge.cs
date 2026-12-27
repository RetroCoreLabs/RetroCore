//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Concurrent;
using System.Collections.Generic;
using RetroIO.Network.Ethernet;

namespace RetroCore.Buses.NDBus.Network
{
    /// <summary>
    /// A deterministic, in-process virtual Ethernet SEGMENT that several emulated
    /// controllers can share WITHOUT any sockets. It is the in-process twin of RetroIO's
    /// TCP hub and UDP multicast links: every frame a member transmits is fanned out to
    /// every OTHER member on the same wire.
    ///
    /// Purpose: two (or more) ND100 machines - each with its own NDBusEthernetII card -
    /// can be wired together in a single unit-test process to exercise the real
    /// COSMOS/XMSG two-node handshake (connect-to, routing liveness) with NO host NIC and
    /// NO timing nondeterminism from UDP/TCP. Attach one <see cref="InProcessEthernetBridge"/>
    /// endpoint per card via <c>NDBusEthernetII.AttachNetwork(bridge, name)</c>.
    ///
    /// Self-echo: a member NEVER receives its own transmit (the wire delivers to all-but-
    /// sender). Each node must still have a DISTINCT MAC (distinct ND system number)
    /// or the two cards are indistinguishable on the segment.
    /// </summary>
    public sealed class InProcessEthernetWire
    {
        // All endpoints currently plugged into this segment. Guarded by _lock.
        private readonly List<InProcessEthernetBridge> _endpoints = new List<InProcessEthernetBridge>();
        private readonly object _lock = new object();

        /// <summary>Create a new endpoint (backend) plugged into this wire.</summary>
        /// <param name="name">Human label for the endpoint (e.g. "node100").</param>
        public InProcessEthernetBridge CreateEndpoint(string name)
        {
            var ep = new InProcessEthernetBridge(this, name);
            lock (_lock)
                _endpoints.Add(ep);
            return ep;
        }

        internal void Broadcast(byte[] data, int offset, int length, InProcessEthernetBridge sender)
        {
            InProcessEthernetBridge[] targets;
            lock (_lock)
                targets = _endpoints.ToArray();

            for (int i = 0; i < targets.Length; i++)
            {
                InProcessEthernetBridge t = targets[i];
                if (t == sender) continue;      // never echo back to the transmitter
                if (!t.IsRunning) continue;     // endpoint not started / already stopped

                // Per-receiver copy: exactly `length` bytes starting at `offset`.
                byte[] copy = new byte[length];
                System.Array.Copy(data, offset, copy, 0, length);
                t.Enqueue(copy);
            }
        }
    }

    /// <summary>
    /// One member of an <see cref="InProcessEthernetWire"/>. Like every RetroIO backend it never
    /// calls the card from the sender's thread: a frame from another member waits in a queue and
    /// is handed over by <see cref="Poll"/>, which the receiving card calls on its own emulation
    /// thread. Two machines run on two threads in the two-node harnesses, so this matters.
    /// </summary>
    public sealed class InProcessEthernetBridge : IEthernetBackend
    {
        private readonly InProcessEthernetWire _wire;
        private readonly string _name;
        private readonly ConcurrentQueue<byte[]> _received = new ConcurrentQueue<byte[]>();
        private volatile bool _running;

        internal InProcessEthernetBridge(InProcessEthernetWire wire, string name)
        {
            _wire = wire;
            _name = name;
        }

        /// <inheritdoc/>
        public event EthernetFrameHandler? OnFrameReceived;

        /// <inheritdoc/>
        public bool IsRunning => _running;

        /// <summary>Label shown in status text.</summary>
        public string Description => "in-process-bridge:" + _name;

        /// <inheritdoc/>
        public void Start() { _running = true; }

        /// <inheritdoc/>
        public void Stop() { _running = false; }

        /// <inheritdoc/>
        public void Send(byte[] frame, int offset, int length)
        {
            if (!_running) return;
            _wire.Broadcast(frame, offset, length, this);
        }

        /// <inheritdoc/>
        public void Poll()
        {
            while (_received.TryDequeue(out byte[]? frame))
            {
                OnFrameReceived?.Invoke(frame, 0, frame.Length);
            }
        }

        internal void Enqueue(byte[] frame)
        {
            _received.Enqueue(frame);
        }
    }
}
