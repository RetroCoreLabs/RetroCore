//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base.Network;
using RetroIO.Network.Ethernet;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// <c>net.forward</c> through the command dispatcher, the way an .ini startup script runs it:
    /// add, remove, list, the bare .ini spelling <c>net.forward tcp 2323 23</c>, and the error
    /// when the machine is not on the NAT. The backend is a recording stand-in for the NAT; the
    /// NAT's own forwarding is tested in the Network package.
    /// </summary>
    [TestFixture]
    public class NetworkForwardCommandTests
    {
        [Test]
        public void TheIniSpelling_AddsTheRuleAsWritten()
        {
            Harness h = Setup(true);

            h.Dispatcher.InvokeText("net.forward tcp 2323 23", h.Ctx);

            Assert.That(h.Backend.Calls, Is.EqualTo(new[] { "add tcp 2323 23" }));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(Joined(h.Ctx.Sink.Lines), Does.Contain("added tcp 2323 23"));
        }

        [Test]
        public void AddRemoveAndList_ReachTheBackend()
        {
            Harness h = Setup(true);

            h.Dispatcher.InvokeText("net.forward add udp:127.0.0.1:5353:53", h.Ctx);
            h.Dispatcher.InvokeText("net.forward remove tcp:2323:23", h.Ctx);
            h.Dispatcher.InvokeText("net.forward del tcp:2324:23", h.Ctx);
            h.Dispatcher.InvokeText("net.forward list", h.Ctx);
            h.Dispatcher.InvokeText("net.forward", h.Ctx);

            Assert.That(h.Backend.Calls, Is.EqualTo(new[] { "add udp:127.0.0.1:5353:53", "remove tcp:2323:23", "remove tcp:2324:23", "describe", "describe" }));
            Assert.That(Joined(h.Ctx.Sink.Lines), Does.Contain("a rule, listening"));
        }

        [Test]
        public void ARefusedRule_IsAnErrorWithTheBackendsReason()
        {
            Harness h = Setup(true);
            h.Backend.Refuse = "host port 2323 on 0.0.0.0 is already in use by another program";

            h.Dispatcher.InvokeText("net.forward tcp:2323:23", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("already in use"));
        }

        [Test]
        public void WithoutTheNat_SaysToRunNetNatFirst()
        {
            Harness h = Setup(false);

            h.Dispatcher.InvokeText("net.forward tcp 2323 23", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("net.nat first"));
        }

        [Test]
        public void WithTwoCards_TheCardIsNamed_AndOnlyItsNetworkIsUsed()
        {
            Harness h = Setup(true);
            EthernetManager ethernet = h.Machine.Ethernet;
            ethernet.Register(new Card("le"));
            RecordingForwards second = new RecordingForwards();
            ethernet.Register(new Card("ne2000")).SetBackend(second, "nat");

            h.Dispatcher.InvokeText("net.forward tcp 2323 23", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("1 le, 2 ne2000").And.Contain("--card="));
            Assert.That(h.Backend.Calls, Is.Empty);

            h.Dispatcher.InvokeText("net.forward --card=ne2000 tcp 2323 23", h.Ctx);
            Assert.That(second.Calls, Is.EqualTo(new[] { "add tcp 2323 23" }));
            Assert.That(h.Backend.Calls, Is.Empty);

            h.Dispatcher.InvokeText("net.status", h.Ctx);
            string status = Joined(h.Ctx.Sink.Lines);
            Assert.That(status, Does.Contain("card 1: backend=stopped"));
            Assert.That(status, Does.Contain("card 2: backend=stopped (nat)"));

            h.Dispatcher.InvokeText("net.off --card=2", h.Ctx);
            Assert.That(ethernet.Cards[1].Backend, Is.Null);
            Assert.That(ethernet.Cards[0].Backend, Is.SameAs(h.Backend), "the other card keeps its network");
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
        }

        private sealed class Card : IEthernetController
        {
            public Card(string name) => Name = name;

            public event EthernetFrameHandler? FrameTransmitted
            {
                add { }
                remove { }
            }

            public string Name { get; }

            public void DeliverFrame(byte[] frame, int offset, int length) { }
        }

        private static string Joined(List<string> lines)
        {
            return string.Join("\n", lines);
        }

        private static Harness Setup(bool withForwarding)
        {
            FakeLoaderMachine machine = new FakeLoaderMachine();
            RecordingForwards backend = new RecordingForwards();
            machine.Ethernet.SetBackend(withForwarding ? backend : new PlainBackend());
            FakeSession session = new FakeSession { MachineToAttach = machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new NetworkCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return new Harness(dispatcher, ctx, backend, machine);
        }

        private sealed class Harness
        {
            public Harness(CommandDispatcher dispatcher, RecordingContext ctx, RecordingForwards backend, FakeLoaderMachine machine)
            {
                Dispatcher = dispatcher;
                Ctx = ctx;
                Backend = backend;
                Machine = machine;
            }

            public FakeLoaderMachine Machine { get; }

            public CommandDispatcher Dispatcher { get; }

            public RecordingContext Ctx { get; }

            public RecordingForwards Backend { get; }
        }

        // A backend with no port forwarding, as pcap or a link.
        private class PlainBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;

            public bool IsRunning => false;

            public void Send(byte[] frame, int offset, int length) => OnFrameReceived?.Invoke(frame, offset, 0);

            public void Poll() { }

            public void Start() { }

            public void Stop() { }
        }

        // Records every call, so the test sees exactly what the command handed on.
        private sealed class RecordingForwards : PlainBackend, IEthernetPortForwarding
        {
            public readonly List<string> Calls = new List<string>();

            public string Refuse = string.Empty;

            public bool AddForward(string rule, out string message)
            {
                Calls.Add("add " + rule);
                message = Refuse.Length > 0 ? Refuse : rule;
                return Refuse.Length == 0;
            }

            public bool RemoveForward(string rule, out string message)
            {
                Calls.Add("remove " + rule);
                message = rule;
                return true;
            }

            public string[] GetForwards() => new[] { "a rule" };

            public string[] DescribeForwards()
            {
                Calls.Add("describe");
                return new[] { "a rule, listening" };
            }
        }
    }
}
