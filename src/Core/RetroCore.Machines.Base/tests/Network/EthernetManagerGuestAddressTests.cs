//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Network;
using RetroCore.Machines.Base.Network;
using NUnit.Framework;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.Base.Tests.Network
{
    /// <summary>
    /// The manager tells a backend that filters by card address (RetroIO's
    /// <see cref="IEthernetGuestAddresses"/>, the pcap backend) each card's station address
    /// before the card has sent anything, follows a guest that changes it, and does it on the
    /// thread that polls (the emulation thread). Without this a host that still had the card's
    /// address in its ARP cache got no answers until the card's first frame (measured
    /// 2026-11-23 on the legacy ND-100 card: 0 of 4 pings).
    /// </summary>
    [TestFixture]
    public class EthernetManagerGuestAddressTests
    {
        private static readonly byte[] MacA = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
        private static readonly byte[] MacB = { 0x08, 0x00, 0x20, 0x0A, 0x0B, 0x0C };

        /// <summary>A card whose address the test sets, or clears (no address yet).</summary>
        private sealed class AddressedController : IEthernetController, IEthernetStationAddress
        {
            private byte[]? _mac;

            public AddressedController(string name, byte[]? mac)
            {
                Name = name;
                _mac = mac;
            }

            public string Name { get; }

            public event EthernetFrameHandler? FrameTransmitted;

            public void SetAddress(byte[]? mac) => _mac = mac;

            public bool TryGetStationAddress(Span<byte> address)
            {
                if (_mac == null)
                {
                    return false;
                }
                _mac.AsSpan().CopyTo(address);
                return true;
            }

            public void DeliverFrame(byte[] frame, int offset, int length) { }

            public void RaiseTransmit(byte[] frame) => FrameTransmitted?.Invoke(frame, 0, frame.Length);
        }

        /// <summary>A backend that records every guest-address call and the thread it came on.</summary>
        private sealed class AddressBackend : IEthernetBackend, IEthernetGuestAddresses
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<int> Threads = new List<int>();

            public event EthernetFrameHandler? OnFrameReceived;

            public bool IsRunning { get; private set; }

            public int SendCount { get; private set; }

            public void Send(byte[] frame, int offset, int length) => SendCount++;

            public void Start() => IsRunning = true;

            public void Stop() => IsRunning = false;

            public void Poll() { }

            public void PushReceived(byte[] frame) => OnFrameReceived?.Invoke(frame, 0, frame.Length);

            public bool AddGuestAddress(ReadOnlySpan<byte> mac)
            {
                Calls.Add("add " + Hex(mac));
                Threads.Add(Environment.CurrentManagedThreadId);
                return true;
            }

            public bool RemoveGuestAddress(ReadOnlySpan<byte> mac)
            {
                Calls.Add("remove " + Hex(mac));
                Threads.Add(Environment.CurrentManagedThreadId);
                return true;
            }
        }

        private static string Hex(ReadOnlySpan<byte> mac)
        {
            StringBuilder sb = new StringBuilder(17);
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

        [Test]
        public void TheCardAddressIsGivenOnThePollBeforeTheCardSends_AndFollowsAChange()
        {
            EthernetManager mgr = new EthernetManager();
            AddressedController nic = new AddressedController("le", MacA);
            AddressBackend backend = new AddressBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);
            Assert.That(backend.Calls, Is.Empty, "nothing is told before the emulation thread polls");

            mgr.Poll();
            Assert.That(backend.Calls, Is.EqualTo(new[] { "add 08:00:20:01:02:03" }));
            Assert.That(backend.SendCount, Is.EqualTo(0), "the card has sent nothing");
            Assert.That(backend.Threads[0], Is.EqualTo(Environment.CurrentManagedThreadId), "told on the polling thread");

            mgr.Poll();
            Assert.That(backend.Calls.Count, Is.EqualTo(1), "an unchanged address is not told again");

            nic.SetAddress(MacB);
            mgr.Poll();
            Assert.That(backend.Calls, Is.EqualTo(new[]
            {
                "add 08:00:20:01:02:03",
                "remove 08:00:20:01:02:03",
                "add 08:00:20:0a:0b:0c",
            }));
        }

        [Test]
        public void ACardWithNoAddressYetIsToldOnceItHasOne()
        {
            EthernetManager mgr = new EthernetManager();
            AddressedController nic = new AddressedController("le", null);
            AddressBackend backend = new AddressBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);

            mgr.Poll();
            Assert.That(backend.Calls, Is.Empty);

            nic.SetAddress(MacA);
            mgr.Poll();
            Assert.That(backend.Calls, Is.EqualTo(new[] { "add 08:00:20:01:02:03" }));

            nic.SetAddress(null);
            mgr.Poll();
            Assert.That(backend.Calls, Is.EqualTo(new[] { "add 08:00:20:01:02:03", "remove 08:00:20:01:02:03" }));
        }

        // Changed 2026-12-29 by Ronny's decision: each card has its own backend, so a backend is
        // told its own card and never another card's.
        [Test]
        public void ANewBackendIsToldTheCardAgain_AndARemovedCardIsTakenOff()
        {
            EthernetManager mgr = new EthernetManager();
            AddressedController first = new AddressedController("le0", MacA);
            AddressedController second = new AddressedController("le1", MacB);
            AddressBackend old = new AddressBackend();
            mgr.Register(first);
            EthernetConnection wire = mgr.Register(second);
            AddressBackend other = new AddressBackend();
            mgr.SetBackend(other);
            wire.SetBackend(old);
            mgr.Poll();

            AddressBackend fresh = new AddressBackend();
            wire.SetBackend(fresh);
            mgr.Poll();
            Assert.That(fresh.Calls, Is.EqualTo(new[] { "add 08:00:20:0a:0b:0c" }));
            Assert.That(other.Calls, Is.EqualTo(new[] { "add 08:00:20:01:02:03" }));
            Assert.That(old.Calls.Count, Is.EqualTo(1), "the old backend is left alone");

            mgr.Unregister(second);
            Assert.That(fresh.Calls.Count, Is.EqualTo(1), "nothing is told off the polling thread");
            mgr.Poll();
            Assert.That(fresh.Calls[1], Is.EqualTo("remove 08:00:20:0a:0b:0c"));
            Assert.That(fresh.Calls.Count, Is.EqualTo(2));
        }
    }
}
