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
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.Generic8080;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration
{
    /// <summary>
    /// The <c>generic8080.*</c> commands in the host the programs make.
    /// </summary>
    /// <remarks>
    /// The host is an <see cref="EngineHost"/>, made the way retrocore-cli makes it, so the command module of the
    /// generic 8080 machine is built by the scan of the start-up and not by the test. A test that registers the module
    /// itself cannot see whether the module finds the running machine in the real programs.
    /// <para>
    /// The machine is hidden from the list of machines, so <c>machine.start</c> cannot start it; the test hands it
    /// to the machine session of the host instead.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("CliIntegration")]
    public sealed class Generic8080CommandsInTheRealHostTests
    {
        private const string Refusal = "generic8080 machine is not attached";

        // What the dispatcher answers for a command of the generic 8080 while another machine runs. The module is
        // marked as needing a Generic8080Machine, so the command is stopped before the module is asked.
        private const string WrongMachine = "Requires host type Generic8080Machine";

        // Touched so both machine assemblies are loaded before the start-up scans for machines and modules.
        private static readonly Type[] _pinned = { typeof(Generic8080Machine), typeof(Dragon32Machine) };

        private Sink _sink = new Sink();
        private DapDebugSession? _debugger;
        private EngineHost? _host;

        /// <summary>
        /// Makes the host.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Assert.That(_pinned, Has.Length.EqualTo(2));
            _sink = new Sink();
            _debugger = new DapDebugSession();
            _host = new EngineHost(
                new EmulationEngine(_debugger),
                new EngineHostOptions { OutputSink = _sink, Prompter = new ScriptedPrompter() },
                _debugger,
                new ConsoleAutoAttach(),
                null);
        }

        /// <summary>
        /// Ends the host.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _host?.Dispose();
            _host = null;
            _debugger?.Dispose();
            _debugger = null;
        }

        /// <summary>
        /// With the generic 8080 machine running, <c>generic8080.info</c> gives its table of registers and
        /// <c>generic8080.reset</c> says that it reset; neither says that the machine is not attached.
        /// </summary>
        [Test]
        public void WithTheMachineRunning_InfoGivesTheRegisters_AndResetAnswers()
        {
            StartTheGeneric8080();
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(_host!.Boot.Session.Current, Is.InstanceOf<Generic8080Machine>());

            _sink.Clear();
            ICommandResult info = Run("generic8080.info");
            Assert.That(info.Success, Is.True, info.ErrorMessage);
            Assert.That(_sink.All, Does.Not.Contain(Refusal));
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(_sink.Tables, Has.Count.EqualTo(1), "one table of registers");
            Assert.That(_sink.Tables[0].Cell(1, 0), Is.EqualTo("PC"));
            Assert.That(_sink.Tables[0].Cell(7, 0), Is.EqualTo("Flags"));

            _sink.Clear();
            ICommandResult reset = Run("generic8080.reset");
            Assert.That(reset.Success, Is.True, reset.ErrorMessage);
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(_sink.All, Does.Contain("generic8080: reset."));
        }

        /// <summary>
        /// With another machine running the command is refused with the name of the machine it needs.
        /// </summary>
        [Test]
        public void WithADragonRunning_TheCommandRefuses()
        {
            Run("machine.start dragon32");
            Assert.That(_host!.Boot.Session.Current, Is.InstanceOf<Dragon32Machine>(), _sink.All);

            _sink.Clear();
            ICommandResult info = Run("generic8080.info");
            Assert.That(info.Success, Is.False, "the command is refused");
            Assert.That(info.ErrorMessage, Does.Contain(WrongMachine));
            Assert.That(_sink.Tables, Is.Empty, "no table of registers");
        }

        // The generic 8080 machine is marked as hidden, so it is not in the list of machines and machine.start does
        // not know its name. It is started the way code starts it: the session of the host gets an entry that names
        // the class, which is what machine.start hands to the session for a machine that is in the list.
        private void StartTheGeneric8080()
        {
            Type machine = typeof(Generic8080Machine);
            _host!.Boot.Session.Attach(new MachineCatalogueEntry
            {
                Id = "generic8080",
                FolderName = "Generic8080",
                DisplayName = "Generic Intel 8080",
                AssemblyPath = machine.Assembly.Location,
                MachineTypeFullName = machine.FullName!,
            });
        }

        private ICommandResult Run(string line)
        {
            CliBootstrapResult cli = _host!.Boot;
            return cli.Dispatcher.InvokeText(line, cli.Context);
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();

            public string All
            {
                get { return string.Join("\n", Lines) + "\n" + string.Join("\n", Errors); }
            }

            public void Clear()
            {
                Lines.Clear();
                Errors.Clear();
                Tables.Clear();
            }

            public void WriteText(string text)
            {
                if (text != null) Lines.Add(text);
            }

            public void WriteLine(string line)
            {
                Lines.Add(line ?? string.Empty);
            }

            public void WriteError(string message)
            {
                Errors.Add(message ?? string.Empty);
            }

            public void WriteTable(ITableModel table)
            {
                Tables.Add(table);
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
