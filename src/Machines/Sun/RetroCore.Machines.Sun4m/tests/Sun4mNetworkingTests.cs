//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroIO.Network.Ethernet;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The "le" LANCE is registered with the machine's shared EthernetManager, and the generic
    /// <c>net</c> / <c>net-device</c> options pick the host network through the same code as the
    /// Sun-3 and the RISC-V machine (bus tracing design, phase 0 item 5). Before, the LANCE was
    /// on no network at all: its frames went nowhere and the net.* commands found no card.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class Sun4mNetworkingTests
    {
        /// <summary>
        /// A backend test double a fake factory hands back; it can push a frame in.
        /// </summary>
        private sealed class FakeBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;
            public bool IsRunning { get; private set; }
            public void Send(byte[] frame, int offset, int length) { }
            public void Poll() { }
            public void Start() => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Receive(byte[] frame) => OnFrameReceived?.Invoke(frame, 0, frame.Length);
        }

        [SetUp]
        public void Reset() => EthernetBackends.Clear();

        [TearDown]
        public void Cleanup() => EthernetBackends.Clear();

        [Test]
        public void Sun4mMachine_Lance_IsOnTheEthernetManager_AndNetOptionsApply()
        {
            AssertWiredLikeTheSun3(() => new Sun4mMachine("openbios"), (m, args) => ((Sun4mMachine)m).ConfigureFromArgs(args));
        }

        [Test]
        public void Lx_Lance_IsOnTheEthernetManager_AndNetOptionsApply()
        {
            AssertWiredLikeTheSun3(() => new Sun4mLxMachine(), (m, args) => ((Sun4mLxMachine)m).ConfigureFromArgs(args));
        }

        [Test]
        public void Ss5_Lance_IsOnTheEthernetManager_AndNetOptionsApply()
        {
            AssertWiredLikeTheSun3(() => new Sun4mSs5Machine(new byte[0x1000]), (m, args) => ((Sun4mSs5Machine)m).ConfigureFromArgs(args));
        }

        /// <summary>
        /// The checks every machine of this package must pass.
        /// </summary>
        private static void AssertWiredLikeTheSun3(Func<MachineBase> create, Action<MachineBase, string[]> configure)
        {
            MachineBase plain = create();
            Assert.That(plain.Ethernet.Controllers.Count, Is.EqualTo(1));
            Assert.That(plain.Ethernet.Controllers[0].Name, Is.EqualTo("le"));

            FakeBackend fake = new FakeBackend();
            string? seenSpec = null;
            EthernetBackends.Register(spec => { seenSpec = spec; return fake; });
            MachineBase wired = create();
            configure(wired, new[] { "--net=pcap", "--net-device=Ethernet0" });
            Assert.That(seenSpec, Is.EqualTo("pcap:Ethernet0"));
            Assert.That(wired.Ethernet.Backend, Is.SameAs(fake));
            Assert.That(fake.IsRunning, Is.True, "the manager must Start the attached backend");

            // A frame from the wire reaches the registered card.
            fake.Receive(new byte[64]);
            Assert.That(wired.Ethernet.RxFrames, Is.EqualTo(1L));

            configure(wired, new[] { "--net=none" });
            Assert.That(wired.Ethernet.Backend, Is.Null);

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => configure(create(), new[] { "--net=slirp" }));
            Assert.That(ex!.Message, Does.Contain("Unknown net value 'slirp'"));

            // An argument list that names neither option leaves the network as it is.
            MachineBase untouched = create();
            configure(untouched, new[] { "--net=pcap" });
            configure(untouched, Array.Empty<string>());
            Assert.That(untouched.Ethernet.Backend, Is.SameAs(fake));
        }
    }
}
