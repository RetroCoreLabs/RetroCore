//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Tests.Samples;
using RetroCore.Abstractions.Machines.OperatorPanel;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared <c>panel.*</c> commands, through the whole command stack both hosts build
    /// (<see cref="CliIntegrationBootstrap"/>).
    /// </summary>
    [TestFixture]
    public sealed class OperatorPanelCommandModuleTests
    {
        [Test]
        public void Panel_commands_are_registered_by_the_shared_bootstrap()
        {
            CliBootstrapResult r = Boot(out TestSink sink);

            Assert.That(r.Dispatcher.InvokeText("panel.keys", r.Context).Success, Is.True);
            Assert.That(sink.Lines[sink.Lines.Count - 1], Does.Contain("no machine is attached"));
        }

        [Test]
        public void A_machine_without_keys_says_so_and_has_no_key_to_press()
        {
            CliBootstrapResult r = Boot(out TestSink sink);
            r.Session.Attach(r.Catalogue.FindById("fakez80")!);

            r.Dispatcher.InvokeText("panel.keys", r.Context);
            Assert.That(sink.Lines[sink.Lines.Count - 1], Does.Contain("has no operator panel keys"));

            r.Dispatcher.InvokeText("panel.press load", r.Context);
            Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("no key named 'load'"));
        }

        [Test]
        public void Keys_are_listed_and_a_press_calls_the_machine()
        {
            PanelMachine m = new PanelMachine();
            Harness h = new Harness(m);

            h.Run("panel.keys");
            string all = string.Join("\n", h.Sink.Lines);
            Assert.That(all, Does.Contain("key  boot"));
            Assert.That(all, Does.Contain("key  poke <address>"));
            Assert.That(all, Does.Contain("lamp busy").And.Contain("off"));

            h.Run("panel.press boot");
            Assert.That(m.Presses, Is.EqualTo(new[] { "boot:" }));
            Assert.That(h.Sink.Lines[h.Sink.Lines.Count - 1], Is.EqualTo("booted"));

            h.Run("panel.keys");
            Assert.That(string.Join("\n", h.Sink.Lines), Does.Contain("lamp busy  [BUSY]  lit"), "the lamp follows the machine");
        }

        [Test]
        public void A_key_with_an_argument_gets_it_and_refuses_to_run_without_it()
        {
            PanelMachine m = new PanelMachine();
            Harness h = new Harness(m);

            h.Run("panel.press poke");
            Assert.That(m.Presses, Is.Empty, "nothing pressed without the argument");
            Assert.That(h.Sink.Errors[h.Sink.Errors.Count - 1], Does.Contain("needs a address"));

            h.Run("panel.press POKE 1A");
            Assert.That(m.Presses, Is.EqualTo(new[] { "poke:1A" }), "names match whatever the case");
        }

        [Test]
        public void A_key_that_cannot_work_now_reports_why()
        {
            PanelMachine m = new PanelMachine();
            Harness h = new Harness(m);

            h.Run("panel.press jam");
            Assert.That(h.Sink.Errors[h.Sink.Errors.Count - 1], Is.EqualTo("jammed"));
        }

        [Test]
        public void Both_panel_commands_ask_for_the_machine_thread()
        {
            PanelMachine m = new PanelMachine();
            Harness h = new Harness(m);
            h.Ctx.OnMachineThread = false;

            h.Run("panel.press boot");
            Assert.That(h.Ctx.Marshalled, Is.EqualTo(1), "panel.press went through InvokeOnMachineThread");
            h.Run("panel.keys");
            Assert.That(h.Ctx.Marshalled, Is.EqualTo(2), "panel.keys went through InvokeOnMachineThread");
        }

        private static CliBootstrapResult Boot(out TestSink sink)
        {
            sink = new TestSink();
            return CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new TestPrompter() });
        }

        /// <summary>A machine with two keys, a failing key and a lamp; records each press.</summary>
        private sealed class PanelMachine : IOperatorPanelMachine
        {
            private readonly OperatorPanelElement[] _panel;
            private bool _busy;

            public PanelMachine()
            {
                _panel = new OperatorPanelElement[]
                {
                    new OperatorKey("boot", "BOOT", "Boot the machine.", a => { Presses.Add("boot:" + a); _busy = true; return "booted"; }),
                    new OperatorKey("poke", "POKE", "Poke an address.", a => { Presses.Add("poke:" + a); return "poked"; })
                    {
                        ArgumentName = "address",
                        ArgumentHelp = "hex address.",
                    },
                    new OperatorKey("jam", "JAM", "Always fails.", _ => throw new InvalidOperationException("jammed")),
                    new OperatorLamp("busy", "BUSY", "Lit after boot.", () => _busy),
                };
            }

            public List<string> Presses { get; } = new List<string>();

            public IReadOnlyList<OperatorPanelElement> OperatorPanel => _panel;
        }

        /// <summary>The panel module on its own, with a context whose host is a given machine.</summary>
        private sealed class Harness
        {
            private readonly RetroCore.Commands.Dispatch.CommandDispatcher _dispatcher;

            public Harness(object machine)
            {
                RetroCore.Commands.Registry.CommandRegistry registry = new RetroCore.Commands.Registry.CommandRegistry();
                registry.AddModule(new Panel.OperatorPanelCommandModule());
                _dispatcher = new RetroCore.Commands.Dispatch.CommandDispatcher(registry);
                Ctx = new HostContext(machine, Sink);
                registry.BindContext(Ctx);
            }

            public TestSink Sink { get; } = new TestSink();

            public HostContext Ctx { get; }

            public void Run(string line) => _dispatcher.InvokeText(line, Ctx);
        }

        private sealed class HostContext : ICommandContext
        {
            public HostContext(object host, ICommandOutputSink sink)
            {
                Host = host;
                Output = sink;
            }

            public event ContextChanged? HostChanged;

            public object? Host { get; }

            public ICommandOutputSink Output { get; }

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NullServices();

            public bool OnMachineThread { get; set; } = true;

            public int Marshalled { get; private set; }

            public bool IsOnMachineThread => OnMachineThread;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                Marshalled++;
                action();
                _ = HostChanged;
            }

            private sealed class NullServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        private sealed class TestSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class TestPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        // Keep the sample machines loaded so the catalogue scan finds fakez80.
        private static readonly Type _pinZ80 = typeof(FakeZ80Machine);
    }
}
