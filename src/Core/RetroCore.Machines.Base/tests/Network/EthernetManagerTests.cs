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
            public int Polls { get; private set; }
            public void Poll() => Polls++;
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

        // Changed 2026-12-29 by Ronny's decision: each card has its own connection. Until then the
        // cards of a machine shared one, and this test was Receive_DeliversToAllControllers.
        [Test]
        public void TwoCards_EachHasItsOwnNetwork()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController a = new FakeController("le0");
            FakeController b = new FakeController("le1");
            FakeBackend netA = new FakeBackend();
            FakeBackend netB = new FakeBackend();
            mgr.Register(a).SetBackend(netA);
            mgr.Register(b).SetBackend(netB);

            netA.PushReceived(Frame(0xBB));
            netB.PushReceived(Frame(0xCC));
            b.RaiseTransmit(Frame(0xDD));

            Assert.That(a.Delivered.Count, Is.EqualTo(1));
            Assert.That(a.Delivered[0][0], Is.EqualTo(0xBB));
            Assert.That(b.Delivered.Count, Is.EqualTo(1));
            Assert.That(b.Delivered[0][0], Is.EqualTo(0xCC));
            Assert.That(netA.Sent.Count, Is.EqualTo(0));
            Assert.That(netB.Sent.Count, Is.EqualTo(1));
            Assert.That(mgr.Cards[0].TxFrames, Is.EqualTo(0));
            Assert.That(mgr.Cards[1].TxFrames, Is.EqualTo(1));
        }

        [Test]
        public void Poll_ReachesEveryCardsBackend()
        {
            EthernetManager mgr = new EthernetManager();
            FakeBackend netA = new FakeBackend();
            FakeBackend netB = new FakeBackend();
            mgr.Register(new FakeController("le0")).SetBackend(netA);
            mgr.Register(new FakeController("le1")).SetBackend(netB);

            mgr.Poll();

            Assert.That(netA.Polls, Is.EqualTo(1));
            Assert.That(netB.Polls, Is.EqualTo(1));
        }

        [Test]
        public void ACardPutBack_HasItsNetworkAgain()
        {
            EthernetManager mgr = new EthernetManager();
            FakeController a = new FakeController("le0");
            FakeController b = new FakeController("le1");
            FakeBackend netA = new FakeBackend();
            FakeBackend netB = new FakeBackend();
            mgr.Register(a).SetBackend(netA);
            mgr.Register(b).SetBackend(netB);

            mgr.Unregister(a);
            mgr.Unregister(b);
            Assert.That(mgr.Cards.Count, Is.EqualTo(0));
            mgr.Register(b);
            mgr.Register(a);

            a.RaiseTransmit(Frame(0x0A));
            Assert.That(netA.Sent.Count, Is.EqualTo(1));
            Assert.That(netB.Sent.Count, Is.EqualTo(0));
        }

        [Test]
        public void ACardWithItsOwnConnection_IsListed_GetsWhatWaited_AndPollsItself()
        {
            EthernetManager machine = new EthernetManager();
            FakeBackend backend = new FakeBackend();
            machine.First.SetBackend(backend, "nat");
            FakeController nic = new FakeController("inside the card");
            EthernetConnection own = new EthernetManager().Register(nic);

            machine.Adopt(own, "ethernet0");
            machine.Adopt(own, "ethernet0"); // twice is once

            Assert.That(machine.Cards.Count, Is.EqualTo(1));
            Assert.That(machine.Cards[0].Name, Is.EqualTo("ethernet0"));
            Assert.That(machine.First, Is.SameAs(own));
            Assert.That(own.Backend, Is.SameAs(backend));
            Assert.That(own.Spec, Is.EqualTo("nat"));
            nic.RaiseTransmit(Frame(0x01));
            Assert.That(backend.Sent.Count, Is.EqualTo(1));
            machine.Poll();
            Assert.That(backend.Polls, Is.EqualTo(0), "the card fetches its frames itself");
        }

        [Test]
        public void TryFind_NeedsNoNameForOneCard_AndSaysWhichThereAreForMore()
        {
            EthernetManager mgr = new EthernetManager();
            Assert.That(mgr.TryFind(null, out _, out _), Is.True, "no card yet: the connection that waits");
            Assert.That(mgr.TryFind("1", out _, out string none), Is.False);
            Assert.That(none, Does.Contain("no network card"));

            EthernetConnection first = mgr.Register(new FakeController("le"));
            Assert.That(mgr.TryFind("", out EthernetConnection found, out _), Is.True);
            Assert.That(found, Is.SameAs(first));

            EthernetConnection second = mgr.Register(new FakeController("ne2000"));
            Assert.That(mgr.TryFind(null, out _, out string which), Is.False);
            Assert.That(which, Does.Contain("1 le, 2 ne2000"));
            Assert.That(mgr.TryFind("2", out found, out _), Is.True);
            Assert.That(found, Is.SameAs(second));
            Assert.That(mgr.TryFind("LE", out found, out _), Is.True);
            Assert.That(found, Is.SameAs(first));
            Assert.That(mgr.TryFind("3", out _, out _), Is.False);

            mgr.Register(new FakeController("ne2000"));
            Assert.That(mgr.TryFind("ne2000", out _, out string twice), Is.False);
            Assert.That(twice, Does.Contain("use the number"));
        }

        [Test]
        public void CloseAll_StopsEveryCardsBackend()
        {
            EthernetManager mgr = new EthernetManager();
            FakeBackend netA = new FakeBackend();
            FakeBackend netB = new FakeBackend();
            mgr.Register(new FakeController("le0")).SetBackend(netA);
            mgr.Register(new FakeController("le1")).SetBackend(netB);
            netA.Start();
            netB.Start();

            mgr.CloseAll();

            Assert.That(netA.IsRunning, Is.False);
            Assert.That(netB.IsRunning, Is.False);
            Assert.That(mgr.Cards[1].Backend, Is.Null);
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
