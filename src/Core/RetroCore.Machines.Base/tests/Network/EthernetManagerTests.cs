//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroIO.Network.Ethernet;
using RetroCore.Machines.Base.Network;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Network
{
    /// <summary>
    /// Tests the machine-agnostic <see cref="EthernetManager"/>: it routes a registered
    /// controller's transmits to the attached backend and delivers the backend's received
    /// frames back to every controller, with the backend swappable centrally.
    /// </summary>
    [TestFixture]
    public class EthernetManagerTests
    {
        /// <summary>A controller test double — can raise a transmit and records deliveries.</summary>
        private sealed class FakeController : IEthernetController
        {
            public FakeController(string name) { Name = name; }

            public string Name { get; }
            public event EthernetFrameHandler? FrameTransmitted;
            public readonly List<byte[]> Delivered = new List<byte[]>();

            public void DeliverFrame(byte[] frame, int offset, int length)
            {
                byte[] copy = new byte[length];
                System.Array.Copy(frame, offset, copy, 0, length);
                Delivered.Add(copy);
            }

            public void RaiseTransmit(byte[] frame) => FrameTransmitted?.Invoke(frame, 0, frame.Length);
        }

        /// <summary>A backend test double — records sends and can push a received frame.</summary>
        private sealed class FakeBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;
            public bool IsRunning { get; private set; }
            public readonly List<byte[]> Sent = new List<byte[]>();

            public void Send(byte[] frame, int offset, int length)
            {
                byte[] copy = new byte[length];
                System.Array.Copy(frame, offset, copy, 0, length);
                Sent.Add(copy);
            }

            public void Start() => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Poll() { }
            public void PushReceived(byte[] frame) => OnFrameReceived?.Invoke(frame, 0, frame.Length);
        }

        private static byte[] Frame(byte tag) => new byte[] { tag, 0x11, 0x22, 0x33 };

        [Test]
        public void Unregister_StopsBothDirections()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController nic = new FakeController("ne2000");
            FakeBackend backend = new FakeBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);
            mgr.Start();

            mgr.Unregister(nic);
            nic.RaiseTransmit(Frame(0xAA));
            backend.PushReceived(new byte[60]);

            Assert.That(backend.Sent.Count, Is.EqualTo(0));
            Assert.That(nic.Delivered.Count, Is.EqualTo(0));
            Assert.That(mgr.Controllers.Count, Is.EqualTo(0));
        }

        [Test]
        public void Transmit_RoutesToBackend()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController nic = new FakeController("le");
            FakeBackend backend = new FakeBackend();

            mgr.Register(nic);
            mgr.SetBackend(backend);
            mgr.Start();

            nic.RaiseTransmit(Frame(0xAA));

            Assert.That(backend.Sent.Count, Is.EqualTo(1));
            Assert.That(backend.Sent[0][0], Is.EqualTo(0xAA));
            Assert.That(backend.IsRunning, Is.True);
        }

        [Test]
        public void Receive_DeliversToAllControllers()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController a = new FakeController("le0");
            FakeController b = new FakeController("le1");
            FakeBackend backend = new FakeBackend();

            mgr.Register(a);
            mgr.Register(b);
            mgr.SetBackend(backend);

            backend.PushReceived(Frame(0xBB));

            Assert.That(a.Delivered.Count, Is.EqualTo(1));
            Assert.That(b.Delivered.Count, Is.EqualTo(1));
            Assert.That(a.Delivered[0][0], Is.EqualTo(0xBB));
        }

        [Test]
        public void NoBackend_DropsTransmit()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController nic = new FakeController("le");
            mgr.Register(nic);

            // No backend attached → transmit must not throw and goes nowhere.
            Assert.DoesNotThrow(() => nic.RaiseTransmit(Frame(0xCC)));
            Assert.That(mgr.Backend, Is.Null);
        }

        [Test]
        public void SetBackend_Swap_UnsubscribesOldBackend()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController nic = new FakeController("le");
            FakeBackend first = new FakeBackend();
            FakeBackend second = new FakeBackend();

            mgr.Register(nic);
            mgr.SetBackend(first);
            mgr.SetBackend(second);

            // A frame on the OLD backend must no longer reach the controllers.
            first.PushReceived(Frame(0xDD));
            Assert.That(nic.Delivered.Count, Is.EqualTo(0));

            // The NEW backend is wired.
            second.PushReceived(Frame(0xEE));
            Assert.That(nic.Delivered.Count, Is.EqualTo(1));

            // And transmits route to the new backend.
            nic.RaiseTransmit(Frame(0xFF));
            Assert.That(second.Sent.Count, Is.EqualTo(1));
            Assert.That(first.Sent.Count, Is.EqualTo(0));
        }

        [Test]
        public void Register_IsIdempotent()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController nic = new FakeController("le");
            FakeBackend backend = new FakeBackend();

            mgr.Register(nic);
            mgr.Register(nic); // second register must not double-wire
            mgr.SetBackend(backend);

            nic.RaiseTransmit(Frame(0x01));

            Assert.That(mgr.Controllers.Count, Is.EqualTo(1));
            Assert.That(backend.Sent.Count, Is.EqualTo(1), "a re-registered controller must transmit only once");
        }
    }
}
