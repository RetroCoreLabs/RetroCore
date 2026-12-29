//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Tests the machine-free paths of <see cref="NetworkCommandModule"/>: the adapter
    /// listing (backed by the dynamic-value registry) and the no-machine guard. Attaching
    /// a real backend needs a live machine and is covered by the EthernetManager / Sun-3
    /// tests.
    /// </summary>
    [TestFixture]
    public class NetworkCommandModuleTests
    {
        [SetUp]
        public void Reset() => MachineOptionValueProviders.Clear();

        [TearDown]
        public void Cleanup() => MachineOptionValueProviders.Clear();

        [Test]
        public void Devices_ListsHostAdapters_FromTheProvider()
        {
            MachineOptionValueProviders.Register("ethernet-adapters", () => new[] { "Intel Ethernet", "Wi-Fi" });

            NetworkCommandModule module = new NetworkCommandModule(new FakeSession());
            RecordingContext ctx = new RecordingContext();

            module.Devices(ctx);

            bool listedIntel = false;
            for (int i = 0; i < ctx.Sink.Lines.Count; i++)
            {
                if (ctx.Sink.Lines[i].Contains("Intel Ethernet")) { listedIntel = true; break; }
            }
            Assert.That(listedIntel, Is.True, "net.devices must list the host adapters from the provider");
        }

        [Test]
        public void Devices_NoProvider_SaysNoneAvailable()
        {
            NetworkCommandModule module = new NetworkCommandModule(new FakeSession());
            RecordingContext ctx = new RecordingContext();

            module.Devices(ctx);

            bool saidNone = false;
            for (int i = 0; i < ctx.Sink.Lines.Count; i++)
            {
                if (ctx.Sink.Lines[i].Contains("No Ethernet adapters")) { saidNone = true; break; }
            }
            Assert.That(saidNone, Is.True);
        }

        [Test]
        public void Pcap_NoMachine_ReportsError()
        {
            NetworkCommandModule module = new NetworkCommandModule(new FakeSession());
            RecordingContext ctx = new RecordingContext();

            module.Pcap(null, null, ctx);

            Assert.That(ctx.Sink.Errors.Count, Is.GreaterThan(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Nat_NoMachine_ReportsError()
        {
            NetworkCommandModule module = new NetworkCommandModule(new FakeSession());
            RecordingContext ctx = new RecordingContext();

            module.Nat(null, null, ctx);

            Assert.That(ctx.Sink.Errors.Count, Is.GreaterThan(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Status_NoMachine_ReportsError()
        {
            NetworkCommandModule module = new NetworkCommandModule(new FakeSession());
            RecordingContext ctx = new RecordingContext();

            module.Status(ctx);

            Assert.That(ctx.Sink.Errors.Count, Is.GreaterThan(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }
    }
}
