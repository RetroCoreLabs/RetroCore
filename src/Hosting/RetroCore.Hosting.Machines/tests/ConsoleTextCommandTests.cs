//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Commands.Abstractions;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// <c>console.wait</c>, <c>console.tail</c> and <c>console.log</c> through the command stack every
    /// host builds, on the two-console test machine of <see cref="ConsoleAutoReplyCommandTests"/>.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleTextCommandTests
    {
        private string _folder = string.Empty;
        private Sink _sink = new Sink();
        private CliBootstrapResult _cli = null!;
        private ConsoleAutoReplyCommandTests.AutoReplyTestMachine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-consoletext-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _sink = new Sink();
            _cli = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = _sink, Prompter = new Prompter() });
            _cli.Session.Attach(_cli.Catalogue.FindById(ConsoleAutoReplyCommandTests.AutoReplyTestMachine.MachineId)!);
            _machine = (ConsoleAutoReplyCommandTests.AutoReplyTestMachine)_cli.Session.Current!;
            _machine.InitializeActivity();
        }

        [TearDown]
        public void TearDown()
        {
            if (_cli.Session.IsAttached) _cli.Session.Detach();
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>The text comes in two pieces, in other letters' case, after the waiting has begun.</summary>
        [Test]
        public void Wait_SeesATextThatComesInPieces_WhateverItsCase()
        {
            Caller caller = new Caller(_cli.Context, line => { Print("SINTRAN\r\nEnt"); Print("er "); return string.Empty; });
            Invoke("console.wait --timeout 1 --run \"go\" ENTER", caller);

            Assert.That(caller.Ran, Is.EqualTo("go"));
            Assert.That(_sink.Text, Is.EqualTo("It came: ENTER"));
            Assert.That(_sink.Errors, Is.Empty);
        }

        /// <summary>A text that begins again inside itself is found: "aab" in "aaab".</summary>
        [Test]
        public void Wait_FindsATextThatBeginsTwice()
        {
            Print("aaab");
            Invoke("console.wait --timeout 1 aab", new Caller(_cli.Context, null));
            Assert.That(_sink.Text, Is.EqualTo("It came: aab"));
        }

        /// <summary>What was printed before counts, and with --new it does not; the answer then shows what was printed.</summary>
        [Test]
        public void Wait_CountsWhatWasPrintedBefore_UnlessNew()
        {
            Print("login: ");
            Invoke("console.wait --timeout 1 login:", new Caller(_cli.Context, null));
            Assert.That(_sink.Text, Is.EqualTo("It came: login:"));

            _sink.Clear();
            Invoke("console.wait --timeout 1 --new login:", new Caller(_cli.Context, null));
            Assert.That(_sink.Errors, Is.EqualTo(new[] { "console.wait: it did not come within 0.001 s: login:" }));
            Assert.That(_sink.Text, Is.EqualTo("The console's last text: login: "));
        }

        /// <summary>Only the named console is watched.</summary>
        [Test]
        public void Wait_WatchesTheNamedConsole()
        {
            Print("READY");
            Invoke("console.wait --console con1 --timeout 1 READY", new Caller(_cli.Context, null));
            Assert.That(_sink.Errors, Has.Count.EqualTo(1), "READY came on the other console");
            Assert.That(_sink.Text, Does.Contain("printed nothing"));
        }

        /// <summary>Typed in the window, the command is done at once and the answer comes with the text.</summary>
        [Test]
        public void Wait_InTheWindow_AnswersWhenTheTextComes()
        {
            Invoke("console.wait --timeout 600000 \"READY >\"", new Window(_cli.Context));
            Assert.That(_sink.Text, Is.EqualTo("Waiting for READY >, up to 600 s."));

            _sink.Clear();
            Print("READY >");
            Assert.That(_sink.Text, Is.EqualTo("It came: READY >"));
            Print("READY >");
            Assert.That(_sink.Lines, Has.Count.EqualTo(1), "it answers once");
        }

        /// <summary>On the machine's own thread the text could never come, so it is refused.</summary>
        [Test]
        public void Wait_OnTheMachinesThread_IsRefused()
        {
            Invoke("console.wait READY", new Window(_cli.Context) { OnMachineThread = true });
            Assert.That(_sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_sink.Errors[0], Does.Contain("console.auto-reply").And.Contain("console_wait"));
        }

        /// <summary>The last characters, of the main console and of a named one.</summary>
        [Test]
        public void Tail_ShowsTheLastCharacters()
        {
            Print("0123456789");
            Invoke("console.tail 4", _cli.Context);
            Assert.That(_sink.Text, Is.EqualTo("6789"));

            _sink.Clear();
            Invoke("console.tail --console con1", _cli.Context);
            Assert.That(_sink.Text, Is.EqualTo("Console 'con1' has printed nothing yet."));

            Invoke("console.tail --console nosuch", _cli.Context);
            Invoke("console.tail many", _cli.Context);
            Assert.That(_sink.Errors, Has.Count.EqualTo(2));
            Assert.That(_sink.Errors[0], Does.Contain("no console named 'nosuch'"));
            Assert.That(_sink.Errors[1], Does.Contain("not 'many'"));
        }

        /// <summary>Every printed line is in the file with a time in front; after off nothing more is.</summary>
        [Test]
        public void Log_CopiesEachLineWithTheTime_UntilOff()
        {
            string file = Path.Combine(_folder, "console log.txt");
            Invoke("console.log " + file, _cli.Context);
            Print("first\r\nsec");
            Print("ond\r\n");
            Invoke("console.log", _cli.Context);
            Assert.That(_sink.Lines[1], Is.EqualTo("Console 'con0' is copied to " + file));
            Invoke("console.log off", _cli.Context);
            Print("third\r\n");
            Assert.That(_sink.Errors, Is.Empty);

            string[] lines = File.ReadAllLines(file);
            Assert.That(lines, Has.Length.EqualTo(4));
            const string stamp = @"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\] ";
            Assert.That(lines[0], Does.Match(stamp + "---- console log started: con0 ----$"));
            Assert.That(lines[1], Does.Match(stamp + "first$"));
            Assert.That(lines[2], Does.Match(stamp + "second$"));
            Assert.That(lines[3], Does.Match(stamp + "---- console log stopped ----$"));
        }

        /// <summary>
        /// <c>--console-log</c>: the log is on when the machine is made, for each machine in turn,
        /// and what the first one printed is still there after the second.
        /// </summary>
        [Test]
        public void StartOption_LogsEveryMachineFromItsStart()
        {
            string file = Path.Combine(_folder, "from the start.txt");
            using DapDebugSession debugger = new DapDebugSession();
            using EngineHost host = new EngineHost(
                new EmulationEngine(debugger),
                new EngineHostOptions
                {
                    OutputSink = _sink,
                    Prompter = new Prompter(),
                    ConsoleLogFile = StartOptions.Parse(new[] { "--console-log", file }).ConsoleLog,
                },
                debugger,
                new ConsoleAutoAttach(),
                null);
            CliBootstrapResult cli = host.Boot;
            for (int i = 1; i <= 2; i++)
            {
                cli.Session.Attach(cli.Catalogue.FindById(ConsoleAutoReplyCommandTests.AutoReplyTestMachine.MachineId)!);
                ConsoleAutoReplyCommandTests.AutoReplyTestMachine machine = (ConsoleAutoReplyCommandTests.AutoReplyTestMachine)cli.Session.Current!;
                machine.Con0.EmitBytesToHost(Encoding.ASCII.GetBytes("boot " + i + "\r\n"));
                cli.Session.Detach();
            }

            Assert.That(_sink.Errors, Is.Empty);
            string text = File.ReadAllText(file);
            Assert.That(text, Does.Match("(?s)started: con0.*boot 1.*stopped.*started: con0.*boot 2.*stopped"));
        }

        /// <summary>Taking the machine away closes the file.</summary>
        [Test]
        public void Log_EndsWithTheMachine()
        {
            string file = Path.Combine(_folder, "log.txt");
            Invoke("console.log " + file, _cli.Context);
            Print("no line end");
            _cli.Session.Detach();

            string[] lines = File.ReadAllLines(file);
            Assert.That(lines, Has.Length.EqualTo(3));
            Assert.That(lines[1], Does.EndWith("no line end"));
            File.Delete(file);
        }

        /// <summary>Without a machine every command says so.</summary>
        [Test]
        public void WithoutAMachine_EveryCommandSaysSo()
        {
            _cli.Session.Detach();
            Invoke("console.wait X", new Window(_cli.Context));
            Invoke("console.tail", _cli.Context);
            Invoke("console.log " + Path.Combine(_folder, "x.txt"), _cli.Context);
            Assert.That(_sink.Errors, Has.Count.EqualTo(3));
            for (int i = 0; i < 3; i++) Assert.That(_sink.Errors[i], Does.Contain("no machine attached"));
        }

        private void Print(string text) => _machine.Con0.EmitBytesToHost(Encoding.ASCII.GetBytes(text));

        private void Invoke(string line, ICommandContext ctx) => _cli.Dispatcher.InvokeText(line, ctx);

        internal sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public string Text => string.Join("\n", Lines);

            public void Clear()
            {
                Lines.Clear();
                Errors.Clear();
            }

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        internal sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        /// <summary>A command typed in a window: not on the machine's thread.</summary>
        private class Window : ICommandContext
        {
            private readonly ICommandContext _inner;

            public Window(ICommandContext inner)
            {
                _inner = inner;
            }

            public event ContextChanged? HostChanged
            {
                add { }
                remove { }
            }

            public bool OnMachineThread { get; set; }

            public object? Host => _inner.Host;

            public ICommandOutputSink Output => _inner.Output;

            public IDictionary<string, object?> State => _inner.State;

            public IServiceProvider Services => _inner.Services;

            public bool IsOnMachineThread => OnMachineThread;

            public void InvokeOnMachineThread(MachineThreadAction action) => action();
        }

        /// <summary>A caller with a thread of its own, as the MCP tool is.</summary>
        private sealed class Caller : Window, IWaitingCommandContext
        {
            private readonly Runner? _run;

            public Caller(ICommandContext inner, Runner? run)
                : base(inner)
            {
                _run = run;
            }

            public delegate string Runner(string line);

            public string Ran { get; private set; } = string.Empty;

            public string RunCommand(string line)
            {
                Ran = line;
                return _run!(line);
            }
        }
    }
}
