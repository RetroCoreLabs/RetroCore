//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The host side of the shared server's 3270 mode (serial-port-shared-server-design.md,
    /// "3270 terminals", added 2026-12-02): every <c>console.mux.3270...</c> line applies through
    /// the command stack both programs build (<see cref="CliIntegrationBootstrap"/>, used by
    /// retrocore-cli and the RetroCore window app alike), the help lists every line,
    /// <c>console.mux status</c> lists the 3270 display stations, and the startup script class
    /// reads and writes the lines.
    /// </summary>
    /// <remarks>
    /// The status test starts a real telnet side on port 0 (a free port) and stops it in the test.
    /// </remarks>
    [TestFixture]
    public sealed class SharedServer3270HostTests
    {
        /// <summary>
        /// Each 3270 line, typed as a startup script line, sets its option in the host's running
        /// options; a value the line does not take is refused with an error and changes nothing.
        /// </summary>
        [Test]
        public void EachLine_Applies_ThroughTheCommandStackBothProgramsBuild()
        {
            CliBootstrapResult r = Bootstrap(out ConsoleAutoAttach attach, out Sink sink);
            SharedSerialServerOptions o = attach.MuxOptions;

            Invoke(r, "console.mux.3270 off");
            Assert.That(o.Block3270Mode, Is.EqualTo(SharedServer3270Mode.Off));
            Invoke(r, "console.mux.3270 on");
            Assert.That(o.Block3270Mode, Is.EqualTo(SharedServer3270Mode.On));
            Invoke(r, "console.mux.3270.extended off");
            Assert.That(o.Accept3270Extended, Is.False);
            Invoke(r, "console.mux.3270.wait 3500");
            Assert.That(o.TerminalTypeWaitMilliseconds, Is.EqualTo(3500));
            Invoke(r, "console.mux.3270.model 4");
            Assert.That(o.Default3270Model, Is.EqualTo(4));
            Invoke(r, "console.mux.3270.assign named");
            Assert.That(o.Assign3270, Is.EqualTo(SharedServer3270Assign.NamedOnly));
            Invoke(r, "console.mux.3270.grouped-to-any on");
            Assert.That(o.Grouped3270ToAnyClient, Is.True);
            Invoke(r, "console.mux.3270.busy-text No screen free, come back after lunch.");
            Assert.That(o.Busy3270Text, Is.EqualTo("No screen free, come back after lunch."), "the whole rest of the line");
            Assert.That(sink.Errors, Is.Empty, string.Join(" | ", sink.Errors));

            r.Dispatcher.InvokeText("console.mux.3270.model 9", r.Context);
            Assert.That(string.Join(" | ", sink.Errors), Does.Contain("from 2 to 5"));
            Assert.That(o.Default3270Model, Is.EqualTo(4), "a refused line changes nothing");
        }

        /// <summary>
        /// Every 3270 setting is a command of its own (so a startup script line runs), and
        /// <c>console.mux.3270</c> with no value lists every one with its help line and value now.
        /// </summary>
        [Test]
        public void Help_ListsEvery3270Line_AndEachIsACommand()
        {
            CliBootstrapResult r = Bootstrap(out _, out Sink sink);
            KeyValuePair<string, string>[] help = SharedSerialServerOptions.Help3270();
            Assert.That(help.Length, Is.EqualTo(7));
            for (int i = 0; i < help.Length; i++)
            {
                Assert.That(r.Registry.FindCommand(help[i].Key), Is.Not.Null, help[i].Key + " is a command");
            }

            Invoke(r, "console.mux.3270");
            string text = string.Join("\n", sink.Lines);
            for (int i = 0; i < help.Length; i++)
            {
                Assert.That(text, Does.Contain(help[i].Key + " " + help[i].Value), help[i].Key);
            }
            Assert.That(text, Does.Contain("now: auto"), "the values now are shown too");
        }

        /// <summary>
        /// <c>console.mux status</c> lists the machine's 3270 display stations under the serial
        /// ports: address, model, group, free or busy and who holds it, and whether 3270 mode is on.
        /// </summary>
        [Test]
        public void Status_ListsTheStations_WithModelGroupAndHolder()
        {
            CliBootstrapResult r = Bootstrap(out ConsoleAutoAttach attach, out Sink sink);
            BareMachine machine = new BareMachine(new RetroCore.SystemBus.SystemBus());
            machine.CharacterDevices.RegisterBlockTerminal(new StandInStation("0C0", 2, string.Empty, null));
            machine.CharacterDevices.RegisterBlockTerminal(new StandInStation("0C1", 3, "TSO", "tn3270 from 127.0.0.1"));
            attach.OnMachineAttached(machine);
            Assert.That(attach.StartMux(0), Does.StartWith("started:"));
            try
            {
                Invoke(r, "console.mux status");
                string text = string.Join("\n", sink.Lines);
                Assert.That(text, Does.Contain("3270 display stations (3270 mode on):"), "auto turns it on with a station shared");
                Assert.That(text, Does.Contain("3270 0C0  model 2, no group  free"));
                Assert.That(text, Does.Contain("3270 0C1  model 3, group TSO  busy - tn3270 from 127.0.0.1"));
            }
            finally
            {
                attach.StopMux();
                attach.OnMachineDetached();
            }
        }

        /// <summary>
        /// A machine sharing no 3270 shows no 3270 part in the status, as before 3270 mode existed.
        /// </summary>
        [Test]
        public void Status_WithNoStationAndModeAuto_ShowsNo3270Part()
        {
            CliBootstrapResult r = Bootstrap(out ConsoleAutoAttach attach, out Sink sink);
            attach.OnMachineAttached(new BareMachine(new RetroCore.SystemBus.SystemBus()));
            Assert.That(attach.StartMux(0), Does.StartWith("started:"));
            try
            {
                Invoke(r, "console.mux status");
                Assert.That(string.Join("\n", sink.Lines), Does.Not.Contain("3270"));
            }
            finally
            {
                attach.StopMux();
                attach.OnMachineDetached();
            }
        }

        /// <summary>
        /// The startup script class reads the 3270 lines, writes back only the ones that differ
        /// from their defaults (before the lines that start the server), and refuses a busy text
        /// with a line break.
        /// </summary>
        [Test]
        public void Script_ReadsAndWritesThe3270Lines()
        {
            SharedSerialServerScript s = SharedSerialServerScript.Read(
                "console.mux.3270 off\nconsole.mux.3270.model 3\nconsole.mux.3270.busy-text Go away\nconsole.mux 2300 telnet local\n");
            Assert.That(s.Options3270.Block3270Mode, Is.EqualTo(SharedServer3270Mode.Off));
            Assert.That(s.Options3270.Default3270Model, Is.EqualTo(3));
            Assert.That(s.Options3270.Busy3270Text, Is.EqualTo("Go away"));
            Assert.That(s.TelnetOn, Is.True);
            Assert.That(s.Lines(), Is.EqualTo(new[]
            {
                "console.mux.3270 off",
                "console.mux.3270.model 3",
                "console.mux.3270.busy-text Go away",
                "console.mux 2300 telnet local",
            }));
            Assert.That(s.Problem(), Is.Null);

            Assert.That(SharedSerialServerScript.Read("console.mux 2300\n").Lines(), Is.EqualTo(new[] { "console.mux 2300 telnet local" }),
                "defaults write no 3270 line");

            s.Options3270.Busy3270Text = "two\nlines";
            Assert.That(s.Problem(), Does.Contain("line break"));
        }

        private static CliBootstrapResult Bootstrap(out ConsoleAutoAttach attach, out Sink sink)
        {
            attach = new ConsoleAutoAttach();
            sink = new Sink();
            return CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new NoPrompter(),
                ExtraServices = new object[] { attach, new NoClipboard(), new ConsoleTransportRegistry() },
            });
        }

        private static void Invoke(CliBootstrapResult r, string line)
        {
            r.Dispatcher.InvokeText(line, r.Context);
        }

        /// <summary>A bare machine with a character-device manager and nothing else.</summary>
        private sealed class BareMachine : RetroCore.Machines.Base.MachineBase
        {
            public BareMachine(RetroCore.SystemBus.SystemBus bus) : base(bus, new BareCpu(bus)) { }

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>A CPU that never runs.</summary>
        private sealed class BareCpu : RetroCore.CPU.Base.CpuBase
        {
            public BareCpu(RetroCore.Abstractions.ISystemBus bus) : base(bus) { }
        }

        /// <summary>A 3270 display station that only says what it is; no client is connected to it here.</summary>
        private sealed class StandInStation : IBlockTerminalEndpoint
        {
            public StandInStation(string address, int model, string group, string? holder)
            {
                Address = address;
                Model = model;
                Group = group;
                Holder = holder;
            }

            public string Kind => "3270";

            public string Address { get; }

            public int Model { get; }

            public string Group { get; }

            public bool IsBusy => Holder != null;

            public string? Holder { get; }

            public IBlockTerminalSession? TryConnect(BlockTerminalRequest request, IBlockTerminalClient client) => null;

            public IBlockTerminalSession ShowMessage(BlockTerminalRequest request, IBlockTerminalClient client, string message)
                => throw new InvalidOperationException("No client connects in these tests.");
        }

        private sealed class NoClipboard : IClipboardSource
        {
            public bool HasText => false;

            public string GetText() => string.Empty;

            public void SetText(string text) { }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class NoPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;

            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;

            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
