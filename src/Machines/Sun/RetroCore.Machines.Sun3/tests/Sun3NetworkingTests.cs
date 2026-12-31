//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroIO.Network.Ethernet;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Verifies the Sun-3 "le" LANCE is wired into the machine's <c>EthernetManager</c> and
    /// that the generic <c>net</c> / <c>net-device</c> options select the host backend through
    /// the <see cref="EthernetBackends"/> registry — the same path the SDL3 CLI and the
    /// Avalonia config window drive.
    /// </summary>
    [TestFixture]
    public class Sun3NetworkingTests
    {
        /// <summary>A backend test double a fake factory hands back.</summary>
        private sealed class FakeBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;
            public bool IsRunning { get; private set; }
            public void Send(byte[] frame, int offset, int length) { }
            public void Poll() { _ = OnFrameReceived; }
            public void Start() => IsRunning = true;
            public void Stop() => IsRunning = false;
        }

        [SetUp]
        public void Reset() => EthernetBackends.Clear();

        [TearDown]
        public void Cleanup() => EthernetBackends.Clear();

        [Test]
        public void Lance_IsRegistered_AsAnEthernetController()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();
            Assert.That(machine.Ethernet.Controllers.Count, Is.EqualTo(1));
            Assert.That(machine.Ethernet.Controllers[0].Name, Is.EqualTo("le"));
        }

        [Test]
        public void ConfigureFromArgs_NetNone_AttachesNoBackend()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();
            machine.ConfigureFromArgs(new[] { "--net=none" });
            Assert.That(machine.Ethernet.Backend, Is.Null);
        }

        [Test]
        public void ConfigureFromArgs_NetPcap_AttachesAndStartsTheResolvedBackend()
        {
            FakeBackend fake = new FakeBackend();
            EthernetBackends.Register(spec => spec == "pcap" ? fake : null);

            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();
            machine.ConfigureFromArgs(new[] { "--net=pcap" });

            Assert.That(machine.Ethernet.Backend, Is.SameAs(fake));
            Assert.That(fake.IsRunning, Is.True, "the manager must Start the attached backend");
        }

        [Test]
        public void ConfigureFromArgs_NetPcapWithDevice_PassesPcapColonDeviceSpec()
        {
            string? seenSpec = null;
            EthernetBackends.Register(spec => { seenSpec = spec; return new FakeBackend(); });

            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();
            machine.ConfigureFromArgs(new[] { "--net=pcap", "--net-device=Ethernet0" });

            Assert.That(seenSpec, Is.EqualTo("pcap:Ethernet0"));
        }

        [Test]
        public void ConfigureFromArgs_NetPcap_NoFactoryRegistered_IsHarmless()
        {
            // No host registered a pcap factory → no backend, but no throw either.
            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();
            Assert.DoesNotThrow(() => machine.ConfigureFromArgs(new[] { "--net=pcap" }));
            Assert.That(machine.Ethernet.Backend, Is.Null);
        }

        [Test]
        public void ConfigureFromArgs_AnUnknownNetValue_IsRefused()
        {
            // This machine used to ignore it quietly while the RISC-V machine threw; both now
            // go through EthernetManager.ApplyHostNetworking and refuse it the same way.
            EthernetBackends.Register(spec => new FakeBackend());
            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--net=slirp" }));

            Assert.That(ex!.Message, Does.Contain("Unknown net value 'slirp'"));
            Assert.That(machine.Ethernet.Backend, Is.Null);
        }
    }
}
