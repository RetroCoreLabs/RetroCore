//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// <c>device.add ETH 0 --net=select</c>: the menu of the host's network cards. The list of
    /// cards is made up, and the tests that choose a card ask for the answer only, so no real
    /// network card is opened.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100NetworkMenuTests
    {
        private static readonly string[] Cards =
        {
            "Loopback: test card  [192.168.199.1]",
            "Office: wired card  [10.0.0.7, 192.168.1.5]",
            "Radio: no address",
        };

        private ND100Machine _machine = null!;
        private ND100CommandModule _module = null!;
        private CommandDispatcher _dispatcher = null!;
        private Context _ctx = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _module = new ND100CommandModule { NetworkCards = () => Cards };
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(_module);
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new Context(_machine);
            registry.BindContext(_ctx);
        }

        [Test]
        public void Choose_ShowsEveryCardWithItsNumber_AndGivesTheChosenOne()
        {
            _ctx.Asker.Answer = 2;

            Assert.That(_module.TryChooseNetwork("select", _ctx, out string? chosen), Is.True);

            Assert.That(chosen, Is.EqualTo("pcap:2"));
            Assert.That(_ctx.Asker.Lines, Is.EqualTo(new[]
            {
                "0. " + Cards[0], "1. " + Cards[1], "2. " + Cards[2], "N. No network",
            }));
            Assert.That(_ctx.Lines, Is.EqualTo(new[] { "Selected network #2." }));
        }

        [TestCase("select", 3, TestName = "Choose_WithoutAnAddress_StartsOnNoNetwork")]
        [TestCase("select:192.168.1", 1, TestName = "Choose_WithAnAddress_StartsOnTheCardOnThatNetwork_InWholeNumbers")]
        [TestCase("select:10.", 1, TestName = "Choose_WithAnAddressEndingInADot_StartsOnTheCardOnThatNetwork")]
        [TestCase("select:172.16", 3, TestName = "Choose_WithAnAddressNoCardHas_StartsOnNoNetwork")]
        public void Choose_StartsOnTheRightLine(string spec, int expectedStart)
        {
            Assert.That(_module.TryChooseNetwork(spec, _ctx, out string? chosen), Is.True);

            Assert.That(_ctx.Asker.Start, Is.EqualTo(expectedStart));
            Assert.That(chosen, Is.EqualTo(expectedStart == 3 ? null : "pcap:" + expectedStart), "Enter takes the line the menu starts on");
        }

        [Test]
        public void DeviceAdd_WithTheMenuLeft_AddsTheCardWithoutANetwork_AndAsksOffTheMachineThread()
        {
            int before = _machine.GetHardwareDevices().Length;
            _ctx.Asker.Answer = null;
            _ctx.Asker.TakeStart = false;

            CommandOutcome(true, "device.add ETH 0 --net=select:192.168.1");

            Assert.That(_ctx.Asker.AskedOnMachineThread, Is.False, "the machine must not stand still while the menu waits");
            Assert.That(_ctx.TimesOnMachineThread, Is.EqualTo(1), "the card is put in by the machine's own thread");
            Assert.That(_machine.GetHardwareDevices().Length, Is.EqualTo(before + 1));
            Assert.That(_ctx.Lines[0], Is.EqualTo("No selection - ETH added without a network."));
            Assert.That(_ctx.Lines[1], Does.StartWith("Added: ").And.Not.Contains("net="));
        }

        [Test]
        public void DeviceAdd_OnAPcWithNoNetworkCards_AsksNothing_AndAddsTheCard()
        {
            _module.NetworkCards = () => Array.Empty<string>();
            int before = _machine.GetHardwareDevices().Length;

            CommandOutcome(true, "device.add ETH 0 --net=select");

            Assert.That(_ctx.Asker.Lines, Is.Null);
            Assert.That(_ctx.Lines[0], Is.EqualTo("No host network interfaces found (is Npcap installed?). ETH added without a network."));
            Assert.That(_machine.GetHardwareDevices().Length, Is.EqualTo(before + 1));
        }

        private void CommandOutcome(bool expected, string line)
        {
            Assert.That(_dispatcher.InvokeText(line, _ctx).Success, Is.EqualTo(expected), string.Join("; ", _ctx.Errors));
            Assert.That(_ctx.Errors.Count == 0, Is.EqualTo(expected), string.Join("; ", _ctx.Errors));
        }

        /// <summary>Answers the menu, and remembers what it was asked and on which thread.</summary>
        private sealed class MenuAnswer : ICommandPrompter
        {
            private readonly Context _owner;

            public MenuAnswer(Context owner) => _owner = owner;

            public int? Answer { get; set; }

            public bool TakeStart { get; set; } = true;

            public IReadOnlyList<string>? Lines { get; private set; }

            public int Start { get; private set; }

            public bool AskedOnMachineThread { get; private set; }

            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;

            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
            {
                Lines = options;
                Start = defaultIndex;
                AskedOnMachineThread = _owner.IsOnMachineThread;
                return Answer ?? (TakeStart ? defaultIndex : null);
            }

            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        /// <summary>A context off the machine's thread, as a typed command has.</summary>
        private sealed class Context : ICommandContext, IServiceProvider, ICommandOutputSink
        {
            public Context(object host)
            {
                Host = host;
                Asker = new MenuAnswer(this);
            }

            public event ContextChanged? HostChanged;

            public object? Host { get; }

            public MenuAnswer Asker { get; }

            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public ICommandOutputSink Output => this;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services => this;

            public bool IsOnMachineThread { get; private set; }

            public int TimesOnMachineThread { get; private set; }

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                TimesOnMachineThread++;
                IsOnMachineThread = true;
                action();
                IsOnMachineThread = false;
                _ = HostChanged;
            }

            public object? GetService(Type serviceType) => serviceType == typeof(ICommandPrompter) ? Asker : null;

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
