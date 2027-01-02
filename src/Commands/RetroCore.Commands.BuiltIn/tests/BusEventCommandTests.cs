//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.IEC;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>bus.*</c> commands that follow a running bus, typed through the real dispatcher at a
    /// machine with a real IEC bus.
    /// </summary>
    [TestFixture]
    public sealed class BusEventCommandTests
    {
        private FakeLoaderMachine _machine = null!;
        private IECBus _bus = null!;
        private IecController _computer = null!;
        private CommandDispatcher _dispatcher = null!;
        private RecordingContext _ctx = null!;

        /// <summary>A machine with an IEC bus whose trace is on.</summary>
        [SetUp]
        public void SetUp()
        {
            _machine = new FakeLoaderMachine();
            _bus = new IECBus();
            _computer = new IecController();
            _bus.AddDevice(_computer);
            _machine.DebugBuses.Register("IEC", BusKind.Iec, _bus);
            FakeSession session = new FakeSession { MachineToAttach = _machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            CommandRegistry registry = new CommandRegistry();
            // Saved filters are looked for in a file of the test's own that is never written, not in the user's.
            registry.AddModule(new BusCommandModule(session)
            {
                FilterStore = new BusFilterStore(Path.Combine(Path.GetTempPath(), "retrocore-no-filters-" + Path.GetRandomFileName(), BusFilterStore.FileName)),
            });
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new RecordingContext();
            registry.BindContext(_ctx);
            Run("bus.trace on iec");
            _ctx.Sink.Lines.Clear();
        }

        /// <summary>bus.read gives what came after a record, and the number to read on from.</summary>
        [Test]
        public void Read_GivesWhatCameAfter()
        {
            Load("A", string.Empty);
            Load("B", string.Empty);
            Load("C", string.Empty);

            Run("bus.read iec --after=1 --count=1");

            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#2 ").And.Contain("LOAD \"B\""));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("Read on with --after 2."));

            _ctx.Sink.Lines.Clear();
            Run("bus.read iec --after=3");
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "Nothing new. Read on with --after 3." }));
        }

        /// <summary>bus.read --json is one JSON object.</summary>
        [Test]
        public void Read_Json_Parses()
        {
            Load("A", string.Empty);

            Run("bus.read all --json");

            using JsonDocument document = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            Assert.That(document.RootElement.GetProperty("records")[0].GetProperty("bus").GetString(), Is.EqualTo("iec"));
        }

        /// <summary>bus.lines says who holds a line.</summary>
        [Test]
        public void Lines_SayWhoHoldsThem()
        {
            _computer.SetAtn(true);

            Run("bus.lines iec");

            Assert.That(_ctx.Sink.Lines[0], Is.EqualTo("ATN   low, held by computer"));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("CLK   high"));
        }

        /// <summary>bus.transfers lists them, --errors only the bad ones; bus.transfer shows one.</summary>
        [Test]
        public void Transfers_AreListed_AndOneIsShown()
        {
            Load("A", string.Empty);
            Load("B", "FILE NOT FOUND");
            Load("C", string.Empty);

            Run("bus.transfers iec 2");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("2 ").And.Contain("ERROR, FILE NOT FOUND"));

            _ctx.Sink.Lines.Clear();
            Run("bus.transfers iec --errors");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(1));

            _ctx.Sink.Lines.Clear();
            Run("bus.transfer iec 1");
            Assert.That(_ctx.Sink.Lines[0], Does.Contain("LOAD \"A\" from drive 8: OK"));
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2), "its line and its one step");

            Run("bus.transfer iec 9");
            Assert.That(_ctx.Sink.Errors[0], Does.Contain("there is no transfer '9'; kept are 1 to 3"));
        }

        /// <summary>
        /// bus.transfers --show gives only the transfers a filter in words shows; a minus sign hides; a word
        /// transfers do not have is refused with the words there are.
        /// </summary>
        [Test]
        public void Transfers_AreListedThroughAFilterInWords()
        {
            Load("A", string.Empty);
            Load("B", "FILE NOT FOUND");
            Load("ZEBRA", string.Empty);

            Run("bus.transfers iec --show=result:failed");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("2 ").And.Contain("FILE NOT FOUND"));

            _ctx.Sink.Lines.Clear();
            Run("bus.transfers iec 1 --show=\"device:8 -result:failed\"");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(1), "the newest one that fits, not the newest one");
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("3 ").And.Contain("LOAD \"ZEBRA\""));

            _ctx.Sink.Lines.Clear();
            Run("bus.transfers iec --show=\"-text:\\\"not found\\\" -text:zebra\"");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("1 "));

            _ctx.Sink.Lines.Clear();
            Run("bus.transfers iec --show=device:9");
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "No transfer fits the filter device:9." }));
            Assert.That(_ctx.Sink.Errors, Is.Empty);

            Run("bus.transfers iec --show=kind:bytes");
            Assert.That(_ctx.Sink.Errors[0], Does.StartWith("bus.transfers: ").And.Contain("kind:").And.Contain("device:"));
            Run("bus.transfers iec --show=@nothing");
            Assert.That(_ctx.Sink.Errors[1], Is.EqualTo("bus.transfers: no filter 'nothing' is saved for transfers."));
        }

        /// <summary>A bus without transfers or lines says so.</summary>
        /// <param name="line">The command typed.</param>
        /// <param name="expected">Words the error holds.</param>
        [TestCase("bus.transfers memory", "does not group its records")]
        [TestCase("bus.lines memory", "does not show its lines")]
        [TestCase("bus.stop memory text:x", "trace is off")]
        [TestCase("bus.stop iec nonsense", "This bus knows")]
        [TestCase("bus.stop iec error --json", "Options go before the event")]
        [TestCase("bus.stop.clear 5", "there is no stop 5")]
        [TestCase("bus.read iec --after=x", "is a record number")]
        public void WhatCannotBeDone_IsRefused(string line, string expected)
        {
            Run(line);

            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Errors[0], Does.Contain(expected));
        }

        /// <summary>bus.stop pauses the CPU with the event as the reason, every time until it is taken away.</summary>
        [Test]
        public void Stop_PausesTheCpu_UntilItIsTakenAway()
        {
            Run("bus.stop iec error device:8");
            Load("A", string.Empty);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE), "that one went well");

            Load("B", "FILE NOT FOUND");
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_machine.Cpu.LastStopReason, Does.Contain("error device:8").And.Contain("LOAD \"B\" from drive 8: ERROR, FILE NOT FOUND"));

            _ctx.Sink.Lines.Clear();
            Run("bus.stop.list");
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("The machine stands still. Bus event on iec (error device:8): "));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("1  iec  error device:8  came 1 time"));
            Run("bus.trace off iec");
            _ctx.Sink.Lines.Clear();
            Run("bus.stop.list");
            Assert.That(_ctx.Sink.Lines[1], Does.EndWith("cannot come now: the trace is off"));

            Run("bus.trace on iec");
            Run("bus.stop.clear");
            _machine.DebugBuses.Stops.LetGo();
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Load("C", "FILE NOT FOUND");
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        /// <summary>bus.save writes the form the file name says, and leaves a file that is there alone.</summary>
        [Test]
        public void Save_WritesAFile_AndDoesNotWriteOverOne()
        {
            Load("A", string.Empty);
            string folder = Directory.CreateTempSubdirectory("bus-save-").FullName;
            try
            {
                string file = Path.Combine(folder, "a trace.csv");
                Run("bus.save iec \"" + file.Replace("\\", "\\\\") + "\"");
                Assert.That(_ctx.Sink.Errors, Is.Empty);
                Assert.That(_ctx.Sink.Lines[0], Does.Contain("Saved 1 records to " + file));
                Assert.That(File.ReadAllLines(file)[0], Does.StartWith("record,cycles"));

                Run("bus.save iec --transfers \"" + file.Replace("\\", "\\\\") + "\"");
                Assert.That(_ctx.Sink.Errors[0], Does.Contain("is there already"));
                Assert.That(File.ReadAllLines(file)[0], Does.StartWith("record,cycles"));

                Run("bus.save iec --transfers --replace \"" + file.Replace("\\", "\\\\") + "\"");
                Assert.That(File.ReadAllLines(file)[0], Does.StartWith("number,cycles"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A caller that may be held up waits; the command given with --run runs once the waiting has
        /// begun, so its event is found.
        /// </summary>
        [Test]
        public void Wait_RunsTheCommand_AndGivesTheEventItMade()
        {
            WaitingContext caller = new WaitingContext(_ctx.Sink, line => Load(line, "FILE NOT FOUND"));

            _dispatcher.InvokeText("bus.wait --timeout=60000 --run=GAME iec error", caller);

            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("It came: #1 ").And.Contain("LOAD \"GAME\" from drive 8: ERROR, FILE NOT FOUND"));
        }

        /// <summary>An event that comes from another thread ends the wait.</summary>
        [Test]
        public void Wait_EndsWhenTheMachinesThreadMakesTheEvent()
        {
            Thread? machine = null;
            WaitingContext caller = new WaitingContext(_ctx.Sink, line =>
            {
                machine = new Thread(() => Load(line, string.Empty));
                machine.Start();
            });

            _dispatcher.InvokeText("bus.wait --timeout=60000 --run=GAME --json iec transfer-end", caller);
            machine!.Join();

            using JsonDocument document = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            Assert.That(document.RootElement.GetProperty("found").GetBoolean(), Is.True);
            Assert.That(document.RootElement.GetProperty("record").GetInt64(), Is.EqualTo(1));
        }

        /// <summary>When nothing comes the answer says so, and nothing goes on looking.</summary>
        [Test]
        public void Wait_SaysWhenNothingCame_AndStopsLooking()
        {
            WaitingContext caller = new WaitingContext(_ctx.Sink, _ => { });

            _dispatcher.InvokeText("bus.wait --timeout=1 iec error", caller);

            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("It did not come within 0.001 s: error."));
            IBusTraceSource trace = _machine.DebugBuses.Buses[1].Trace!;
            Assert.That(trace.LineRecorder!.Recorded, Is.Null);
        }

        /// <summary>
        /// Typed in the window, the command returns at once and its answer is written when the event
        /// comes.
        /// </summary>
        [Test]
        public void Wait_TypedInTheWindow_AnswersLater()
        {
            WindowContext window = new WindowContext(_ctx.Sink);

            _dispatcher.InvokeText("bus.wait --timeout=60000 iec error", window);
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "Waiting for error, up to 60 s." }));

            Load("GAME", "FILE NOT FOUND");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[1], Does.StartWith("It came: #1 "));

            Load("GAME", "FILE NOT FOUND");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2), "one answer only");
        }

        /// <summary>On the machine's own thread a wait would hold up what it waits for: refused.</summary>
        [Test]
        public void Wait_OnTheMachinesThread_IsRefused()
        {
            Run("bus.wait iec error");

            Assert.That(_ctx.Sink.Errors[0], Does.Contain("cannot wait here"));
        }

        private void Run(string line) => _dispatcher.InvokeText(line, _ctx);

        private void Load(string name, string error)
        {
            _bus.NoteShortcut(IecShortcut.Load, 8, name, error.Length > 0 ? 0 : 100, error);
        }

        /// <summary>The window's thread: not the machine's, and not to be held up.</summary>
        private class WindowContext : ICommandContext
        {
            public WindowContext(ICommandOutputSink output)
            {
                Output = output;
            }

            public event ContextChanged? HostChanged
            {
                add { }
                remove { }
            }

            public object? Host => null;

            public ICommandOutputSink Output { get; }

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services => null!;

            public bool IsOnMachineThread => false;

            public void InvokeOnMachineThread(MachineThreadAction action) => action();
        }

        /// <summary>A caller with a thread of its own; the test says what a command does.</summary>
        private sealed class WaitingContext : WindowContext, IWaitingCommandContext
        {
            private readonly CommandRunner _run;

            public WaitingContext(ICommandOutputSink output, CommandRunner run)
                : base(output)
            {
                _run = run;
            }

            public delegate void CommandRunner(string line);

            public string RunCommand(string line)
            {
                _run(line);
                return string.Empty;
            }
        }
    }
}
