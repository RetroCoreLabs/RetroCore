//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroIO.Network.Ethernet;
using RetroCore.Machines.Base.Network;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Network
{
    /// <summary>
    /// Two things every machine gets from <see cref="EthernetManager"/>: short received frames
    /// padded to the 60 bytes a real wire delivers, and one shared way to apply the
    /// <c>net</c> / <c>net-device</c> options.
    /// </summary>
    [TestFixture]
    public class EthernetManagerHostNetworkingTests
    {
        [SetUp]
        public void Reset() => EthernetBackends.Clear();

        [TearDown]
        public void Cleanup() => EthernetBackends.Clear();

        [Test]
        public void AShortReceivedFrameIsPaddedTo60BytesWithZeros()
        {
            // A 42-byte ARP reply, as a software adapter delivers it (measured 2026-09-27).
            EthernetManager mgr = new EthernetManager();
            RecordingController nic = new RecordingController();
            PushBackend backend = new PushBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);

            byte[] arp = new byte[42];
            for (int i = 0; i < arp.Length; i++)
            {
                arp[i] = 0x5A;
            }
            backend.Push(arp, 0, arp.Length);

            Assert.That(nic.Delivered.Count, Is.EqualTo(1));
            Assert.That(nic.Delivered[0].Length, Is.EqualTo(EthernetManager.MinEthernetFrameBytes));
            Assert.That(nic.Delivered[0][41], Is.EqualTo(0x5A));
            for (int i = arp.Length; i < EthernetManager.MinEthernetFrameBytes; i++)
            {
                Assert.That(nic.Delivered[0][i], Is.EqualTo(0), "pad byte " + i);
            }
            Assert.That(mgr.RuntFramesPadded, Is.EqualTo(1));
        }

        /// <summary>
        /// A frame that comes in while the machine runs does not wait for the end of the picture.
        /// </summary>
        [TestCase(true, TestName = "AFrameFromTheHostWaitsAtMostAMillisecond_CardFirst")]
        [TestCase(false, TestName = "AFrameFromTheHostWaitsAtMostAMillisecond_SchedulerFirst")]
        public void AFrameFromTheHostWaitsAtMostAMillisecond(bool cardFirst)
        {
            const int ClockHz = 1_000_000;
            EthernetManager mgr = new EthernetManager();
            RecordingController nic = new RecordingController();
            PushBackend backend = new PushBackend();
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            if (cardFirst) mgr.Register(nic);
            mgr.ConnectScheduler(scheduler);
            if (!cardFirst) mgr.Register(nic);
            mgr.SetBackend(backend);

            scheduler.ProcessTicks(ClockHz / 100);
            backend.Waiting = new byte[60];
            scheduler.ProcessTicks(ClockHz / 1000);
            Assert.That(nic.Delivered.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// A machine without a network card gets no poll.
        /// </summary>
        [Test]
        public void WithoutACard_NothingIsPolled()
        {
            EthernetManager mgr = new EthernetManager();
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            mgr.ConnectScheduler(scheduler);
            Assert.That(scheduler.GetScheduledDeviceInfo(), Is.EqualTo(new DeviceScheduler(1_000_000).GetScheduledDeviceInfo()));
        }

        [Test]
        public void PaddingHonoursTheOffsetAndLeavesNoOldBytesBehind()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingController nic = new RecordingController();
            PushBackend backend = new PushBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);

            // First a 50-byte frame of 0xEE, then a 20-byte frame of 0x11 starting at offset 3:
            // the second one must not carry 0xEE from the first in its padding.
            byte[] first = new byte[50];
            Array.Fill(first, (byte)0xEE);
            backend.Push(first, 0, first.Length);

            byte[] buffer = new byte[30];
            Array.Fill(buffer, (byte)0x11);
            buffer[0] = 0x99;
            backend.Push(buffer, 3, 20);

            byte[] second = nic.Delivered[1];
            Assert.That(second.Length, Is.EqualTo(EthernetManager.MinEthernetFrameBytes));
            Assert.That(second[0], Is.EqualTo(0x11));
            Assert.That(second[19], Is.EqualTo(0x11));
            Assert.That(second[20], Is.EqualTo(0x00));
            Assert.That(second[49], Is.EqualTo(0x00));
        }

        [Test]
        public void A60ByteOrLongerFrameIsPassedThroughUntouched()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingController nic = new RecordingController();
            PushBackend backend = new PushBackend();
            mgr.Register(nic);
            mgr.SetBackend(backend);

            backend.Push(new byte[60], 0, 60);
            backend.Push(new byte[1514], 0, 1514);

            Assert.That(nic.Delivered[0].Length, Is.EqualTo(60));
            Assert.That(nic.Delivered[1].Length, Is.EqualTo(1514));
            Assert.That(mgr.RuntFramesPadded, Is.EqualTo(0));
        }

        [Test]
        public void ApplyHostNetworking_None_DetachesAndStopsTheOldBackend()
        {
            EthernetManager mgr = new EthernetManager();
            PushBackend backend = new PushBackend();
            mgr.SetBackend(backend);
            mgr.Start();

            mgr.ApplyHostNetworking("none", "");

            Assert.That(mgr.Backend, Is.Null);
            Assert.That(backend.IsRunning, Is.False, "the adapter the old backend held must be closed");
        }

        [Test]
        public void ApplyHostNetworking_Pcap_AsksTheFactoryAndStartsTheBackend()
        {
            PushBackend fake = new PushBackend();
            string? seen = null;
            EthernetBackends.Register(spec => { seen = spec; return fake; });
            EthernetManager mgr = new EthernetManager();

            mgr.ApplyHostNetworking("PCAP", " Ethernet 2 ");

            Assert.That(seen, Is.EqualTo("pcap:Ethernet 2"));
            Assert.That(mgr.Backend, Is.SameAs(fake));
            Assert.That(fake.IsRunning, Is.True);
        }

        [Test]
        public void ApplyHostNetworking_Nat_AsksTheFactoryForNatWithoutTheAdapter()
        {
            PushBackend fake = new PushBackend();
            string? seen = null;
            EthernetBackends.Register(spec => { seen = spec; return fake; });
            EthernetManager mgr = new EthernetManager();

            mgr.ApplyHostNetworking("NAT", "Ethernet 2");

            Assert.That(seen, Is.EqualTo("nat"), "net-device names a pcap adapter only");
            Assert.That(mgr.Backend, Is.SameAs(fake));
            Assert.That(fake.IsRunning, Is.True);
        }

        [Test]
        public void ApplyHostNetworking_LinksToOtherEmulators_AskTheFactoryWithTheWholeValueAndNoAdapter()
        {
            string[] values = { "tcp:gateway:3094", "listen:4000", "hub", "udp:239.3.9.4:3094" };
            for (int i = 0; i < values.Length; i++)
            {
                EthernetBackends.Clear();
                PushBackend fake = new PushBackend();
                string? seen = null;
                EthernetBackends.Register(spec => { seen = spec; return fake; });
                EthernetManager mgr = new EthernetManager();

                mgr.ApplyHostNetworking(values[i].ToUpperInvariant(), "Ethernet 2");

                Assert.That(seen, Is.EqualTo(values[i]), "net-device names a pcap adapter only");
                Assert.That(mgr.Backend, Is.SameAs(fake));
                Assert.That(fake.IsRunning, Is.True);
            }
        }

        [Test]
        public void ApplyHostNetworking_Tap_KeepsTheInterfaceNameAsWritten()
        {
            // Linux interface names are case-sensitive: "Rc0" and "rc0" are two interfaces.
            PushBackend fake = new PushBackend();
            string? seen = null;
            EthernetBackends.Register(spec => { seen = spec; return fake; });
            EthernetManager mgr = new EthernetManager();

            mgr.ApplyHostNetworking(" TAP:Rc0 ", "Ethernet 2");

            Assert.That(seen, Is.EqualTo("tap:Rc0"));
            Assert.That(mgr.Backend, Is.SameAs(fake));
            string mode = "";
            string device = "";
            Assert.That(HostNetworkOptions.TryRead("--net=Tap:Rc0", ref mode, ref device), Is.True);
            Assert.That(mode, Is.EqualTo("tap:Rc0"));
        }

        /// <summary>
        /// A TAP card that is not there stops neither the machine nor its other options: the
        /// machine runs without a network, and the manager says what is missing and how to make it.
        /// </summary>
        [Test]
        [Platform("Linux")]
        public void ApplyHostNetworking_ACardThatIsNotThere_IsSaidAndDoesNotThrow()
        {
            EthernetBackends.Register(spec => new PushBackend { StartError = new InvalidOperationException(spec + ": cannot attach (error 1).") });
            EthernetManager mgr = new EthernetManager();

            Assert.DoesNotThrow(() => mgr.ApplyHostNetworking("tap:NoSuchCard7", ""));

            Assert.That(mgr.Backend, Is.Null, "no wire");
            Assert.That(mgr.HostNetworkProblem, Does.Contain("NoSuchCard7 does not exist"));
            Assert.That(mgr.HostNetworkProblem, Does.Contain("sudo ip tuntap add dev NoSuchCard7 mode tap user $USER"));
            Assert.That(mgr.HostNetworkProblem, Does.Contain("sudo ip link set NoSuchCard7 up"));
        }

        /// <summary>
        /// A card that is there but cannot be opened keeps the reason the backend gives, with no
        /// advice to make it. Every Linux computer has the card <c>lo</c>.
        /// </summary>
        [Test]
        [Platform("Linux")]
        public void ApplyHostNetworking_ACardThatIsInUse_KeepsTheReason()
        {
            EthernetBackends.Register(spec => new PushBackend { StartError = new InvalidOperationException("another program already has it open.") });
            EthernetManager mgr = new EthernetManager();

            mgr.ApplyHostNetworking("tap:lo", "");

            Assert.That(mgr.HostNetworkProblem, Is.EqualTo("No network. another program already has it open."));
        }

        /// <summary>
        /// The problem goes away with the next network that works.
        /// </summary>
        [Test]
        public void HostNetworkProblem_IsClearedByAWorkingNetwork()
        {
            EthernetBackends.Register(spec => spec == "nat" ? new PushBackend() : new PushBackend { StartError = new InvalidOperationException("no card") });
            EthernetManager mgr = new EthernetManager();
            mgr.ApplyHostNetworking("tcp:gateway:3094", "");
            Assert.That(mgr.HostNetworkProblem, Does.Contain("no card"));

            mgr.ApplyHostNetworking("nat", "");

            Assert.That(mgr.HostNetworkProblem, Is.Null);
        }

        /// <summary>
        /// A setup has one network for all cards without settings of their own: it holds the network only
        /// while the cards agree, and it holds port forwards only for one card.
        /// </summary>
        [Test]
        public void CardOfTheSetup_IsThereWhileTheCardsAgree()
        {
            EthernetBackends.Register(spec => new PushBackend());
            EthernetManager mgr = new EthernetManager();
            EthernetConnection one = mgr.Register(new RecordingController());
            Assert.That(mgr.HasOneCardForTheSetup, Is.True);
            EthernetConnection two = mgr.Register(new RecordingController());
            mgr.ApplyHostNetworking("nat", "");
            Assert.That(mgr.CardOfTheSetup, Is.SameAs(one));
            Assert.That(mgr.CardOfTheSetup!.NetSetting, Is.EqualTo("nat"));
            Assert.That(mgr.HasOneCardForTheSetup, Is.False);

            two.ApplyHostNetworking("none", "");
            Assert.That(mgr.CardOfTheSetup, Is.Null, "one option cannot say nat and none");

            mgr.SettingsCard = "2";
            Assert.That(mgr.CardOfTheSetup, Is.SameAs(two));
            Assert.That(mgr.HasOneCardForTheSetup, Is.True);
        }

        /// <summary>
        /// The network set before there was a card goes over to a card that brings its own connection,
        /// with the reason why it is not there.
        /// </summary>
        [Test]
        public void Adopt_TakesTheSettingAndTheProblemOver()
        {
            EthernetBackends.Register(spec => new PushBackend { StartError = new InvalidOperationException("no card") });
            EthernetManager mgr = new EthernetManager();
            mgr.ApplyHostNetworking("tcp:gateway:3094", "");
            // Adopt is for a card that is on its connection already.
            EthernetConnection own = new EthernetManager().Register(new RecordingController());
            mgr.Adopt(own, "own");

            Assert.That(mgr.First, Is.SameAs(own));
            Assert.That(own.NetSetting, Is.EqualTo("tcp:gateway:3094"));
            Assert.That(mgr.HostNetworkProblem, Does.Contain("no card"));
        }

        [Test]
        public void ApplyHostNetworking_ALinkWithNoFactory_IsRefusedByName()
        {
            // Unlike pcap (a driver the computer may lack), a link needs nothing outside this
            // program, so a host that did not register it is a mistake that must show.
            EthernetManager mgr = new EthernetManager();

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => mgr.ApplyHostNetworking("tcp:gateway", ""));

            Assert.That(ex!.Message, Does.Contain("tcp:gateway"));
            Assert.That(mgr.Backend, Is.Null);
        }

        [Test]
        public void ApplyHostNetworking_PcapWithNoFactory_IsNoBackendAndNoError()
        {
            EthernetManager mgr = new EthernetManager();
            Assert.DoesNotThrow(() => mgr.ApplyHostNetworking("pcap", ""));
            Assert.That(mgr.Backend, Is.Null);
        }

        [Test]
        public void ApplyHostNetworking_AnUnknownValueIsRefused()
        {
            // Even when some factory would take the spec: the value is not one the machines offer.
            EthernetBackends.Register(spec => new PushBackend());
            EthernetManager mgr = new EthernetManager();

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => mgr.ApplyHostNetworking("slirp", ""));

            Assert.That(ex!.Message, Does.Contain("slirp"));
            Assert.That(ex.Message, Does.Contain("none, nat, pcap"), "the message lists every value the machines offer, nat included since phase 1 of the NAT");
            Assert.That(mgr.Backend, Is.Null);
        }

        [Test]
        public void TryRead_ReadsBothOptionsAndNothingElse()
        {
            string mode = "";
            string device = "";

            Assert.That(HostNetworkOptions.TryRead("--net=PCAP", ref mode, ref device), Is.True);
            Assert.That(HostNetworkOptions.TryRead("--net-device= Ethernet 2 ", ref mode, ref device), Is.True);
            Assert.That(HostNetworkOptions.TryRead("--display=bw", ref mode, ref device), Is.False);

            Assert.That(mode, Is.EqualTo("pcap"));
            Assert.That(device, Is.EqualTo("Ethernet 2"));
        }

        [Test]
        public void TryReadAll_ReadsBothOptionsFromAList_LaterWins()
        {
            bool seen = HostNetworkOptions.TryReadAll(
                new[] { "--display=bw", "--net=none", "--net-device=eth0", "--net=PCAP" },
                out string mode, out string device);

            Assert.That(seen, Is.True);
            Assert.That(mode, Is.EqualTo("pcap"));
            Assert.That(device, Is.EqualTo("eth0"));
        }

        [Test]
        public void TryReadAll_ListWithoutEitherOption_ReportsNotSeen()
        {
            Assert.That(HostNetworkOptions.TryReadAll(new[] { "--display=bw" }, out string mode, out string device), Is.False);
            Assert.That(mode, Is.Empty);
            Assert.That(device, Is.Empty);
            Assert.That(HostNetworkOptions.TryReadAll(null, out _, out _), Is.False);
        }

        /// <summary>
        /// A controller that keeps a copy of every frame it is given.
        /// </summary>
        private sealed class RecordingController : IEthernetController
        {
            public readonly List<byte[]> Delivered = new List<byte[]>();

            public event EthernetFrameHandler? FrameTransmitted;

            public string Name => "test";

            public void DeliverFrame(byte[] frame, int offset, int length)
            {
                byte[] copy = new byte[length];
                Array.Copy(frame, offset, copy, 0, length);
                Delivered.Add(copy);
            }

            public void Transmit(byte[] frame) => FrameTransmitted?.Invoke(frame, 0, frame.Length);
        }

        /// <summary>
        /// A backend the test pushes received frames through.
        /// </summary>
        private sealed class PushBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;

            public bool IsRunning { get; private set; }

            public void Send(byte[] frame, int offset, int length) { }

            // A frame the wire has brought, for the next Poll.
            public byte[]? Waiting { get; set; }

            public void Poll()
            {
                byte[]? frame = Waiting;
                Waiting = null;
                if (frame != null) Push(frame, 0, frame.Length);
            }

            // What a card that cannot be opened answers.
            public Exception? StartError { get; set; }

            public void Start()
            {
                if (StartError != null) throw StartError;
                IsRunning = true;
            }

            public void Stop() => IsRunning = false;

            public void Push(byte[] frame, int offset, int length) => OnFrameReceived?.Invoke(frame, offset, length);
        }
    }
}
