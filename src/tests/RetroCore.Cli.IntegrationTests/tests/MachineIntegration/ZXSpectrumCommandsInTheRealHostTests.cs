//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.ZXSpectrum;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration
{
    /// <summary>
    /// The <c>zxspectrum.*</c> commands in the host the programs make.
    /// </summary>
    /// <remarks>
    /// The host is an <see cref="EngineHost"/>, made the way retrocore-cli makes it, so the command module of the
    /// Spectrum is built by the scan of the start-up and not by the test. A test that registers the module itself
    /// cannot see whether the module finds the running machine in the real programs.
    /// </remarks>
    [TestFixture]
    [Category("CliIntegration")]
    public sealed class ZXSpectrumCommandsInTheRealHostTests
    {
        private const string Refusal = "no ZX Spectrum is running";

        // What the dispatcher answers for a command of the Spectrum while another machine runs. The module is marked
        // as needing a ZXSpectrumMachine, so the command is stopped before the module is asked.
        private const string WrongMachine = "Requires host type ZXSpectrumMachine";

        // Touched so both machine assemblies are loaded before the start-up scans for machines and modules.
        private static readonly Type[] _pinned = { typeof(ZXSpectrumMachine), typeof(Dragon32Machine) };

        private string _folder = string.Empty;
        private Sink _sink = new Sink();
        private DapDebugSession? _debugger;
        private EngineHost? _host;

        /// <summary>
        /// Makes the host and an empty folder for the saved file.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Assert.That(_pinned, Has.Length.EqualTo(2));
            _folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "zx-real-host-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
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
        /// Ends the host and removes the folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _host?.Dispose();
            _host = null;
            _debugger?.Dispose();
            _debugger = null;
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// With a Spectrum running, <c>zxspectrum.save</c> writes the file and <c>zxspectrum.tape status</c> answers for
        /// the deck; neither says that no Spectrum runs.
        /// </summary>
        [Test]
        public void WithASpectrumRunning_SaveWritesTheFile_AndTheTapeAnswers()
        {
            Run("machine.start zxspectrum");
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(_host!.Boot.Session.Current, Is.InstanceOf<ZXSpectrumMachine>());

            string file = Path.Combine(_folder, "game.z80");
            _sink.Clear();
            ICommandResult save = Run("zxspectrum.save \"" + file + "\"");
            Assert.That(save.Success, Is.True, save.ErrorMessage);
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(File.Exists(file), Is.True, "the saved game was written: " + _sink.All);
            Assert.That(new FileInfo(file).Length, Is.GreaterThan(0), "the file has the game in it");

            _sink.Clear();
            ICommandResult tape = Run("zxspectrum.tape status");
            Assert.That(tape.Success, Is.True, tape.ErrorMessage);
            Assert.That(_sink.Errors, Is.Empty);
            Assert.That(_sink.All, Does.Contain("zxspectrum:"));
            Assert.That(_sink.All, Does.Contain("tape"));
            Assert.That(_sink.All, Does.Not.Contain(Refusal));
        }

        /// <summary>
        /// With another machine running the two commands are refused with the name of the machine they need, and no
        /// file is written.
        /// </summary>
        [Test]
        public void WithADragonRunning_BothCommandsRefuse()
        {
            Run("machine.start dragon32");
            Assert.That(_host!.Boot.Session.Current, Is.InstanceOf<Dragon32Machine>(), _sink.All);

            string file = Path.Combine(_folder, "not-written.z80");
            _sink.Clear();
            ICommandResult save = Run("zxspectrum.save \"" + file + "\"");
            Assert.That(save.Success, Is.False, "the command is refused");
            Assert.That(save.ErrorMessage, Does.Contain(WrongMachine));
            Assert.That(File.Exists(file), Is.False);

            ICommandResult tape = Run("zxspectrum.tape status");
            Assert.That(tape.Success, Is.False, "the command is refused");
            Assert.That(tape.ErrorMessage, Does.Contain(WrongMachine));
            Assert.That(_sink.Lines, Is.Empty, "no answer about a deck");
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

            public string All
            {
                get { return string.Join("\n", Lines) + "\n" + string.Join("\n", Errors); }
            }

            public void Clear()
            {
                Lines.Clear();
                Errors.Clear();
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
