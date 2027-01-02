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
using System.Threading.Tasks;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.IEC;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>bus.*</c> commands of the bus monitor filter, typed through the real dispatcher at a machine with a
    /// real IEC bus. The saved filters go to a file of the test's own, never to the user's settings.
    /// </summary>
    [TestFixture]
    public sealed class BusFilterCommandTests
    {
        private FakeLoaderMachine _machine = null!;
        private IECBus _bus = null!;
        private IecController _computer = null!;
        private CommandDispatcher _dispatcher = null!;
        private RecordingContext _ctx = null!;
        private string _folder = null!;

        /// <summary>
        /// A machine with an IEC bus whose trace is on and that recorded, in this order: LOAD "A" (record 1), ATN
        /// pulled low (record 2, a line change), LOAD "B" (record 3).
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-busfilter-" + Path.GetRandomFileName());
            _machine = new FakeLoaderMachine();
            _bus = new IECBus();
            _computer = new IecController();
            _bus.AddDevice(_computer);
            _machine.DebugBuses.Register("IEC", BusKind.Iec, _bus);
            FakeSession session = new FakeSession { MachineToAttach = _machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            CommandRegistry registry = new CommandRegistry();
            BusCommandModule module = new BusCommandModule(session)
            {
                FilterStore = new BusFilterStore(Path.Combine(_folder, BusFilterStore.FileName)),
            };
            registry.AddModule(module);
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new RecordingContext();
            registry.BindContext(_ctx);
            Run("bus.trace on iec");
            Load("A");
            _computer.SetAtn(true);
            Load("B");
            _ctx.Sink.Lines.Clear();
        }

        /// <summary>Takes the test's folder away.</summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// bus.fields gives the filter the bus records with, set here with a minus sign through the dispatcher, and
        /// every filter word of the bus.
        /// </summary>
        [Test]
        public void Fields_GiveTheFilterAndTheWordsOfTheBus()
        {
            Run("bus.filter iec -line:clk kind:lines,bytes");
            _ctx.Sink.Lines.Clear();

            Run("bus.fields iec");

            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines[0], Is.EqualTo("IEC records only: -line:clk kind:lines,bytes"));
            Assert.That(_ctx.Sink.Lines, Has.Some.StartsWith("  kind:  what was recorded. Takes lines, bytes, fastload, notes"));
            Assert.That(_ctx.Sink.Lines, Has.Some.StartsWith("  device: (also who:)"));
            Assert.That(_ctx.Sink.Lines, Has.Some.StartsWith("  text:"));
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Does.StartWith("No filter is saved"));
        }

        /// <summary>bus.fields --json is one JSON object with the filter, the fields and the saved filters.</summary>
        [Test]
        public void Fields_Json_Parses()
        {
            Run("bus.filter iec -line:clk");
            Run("bus.filter.save iec loads kind:fastload");
            _ctx.Sink.Lines.Clear();

            Run("bus.fields iec --json");

            using JsonDocument document = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            JsonElement root = document.RootElement;
            Assert.That(root.GetProperty("bus").GetString(), Is.EqualTo("iec"));
            Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo("iec"));
            Assert.That(root.GetProperty("tracing").GetBoolean(), Is.True);
            Assert.That(root.GetProperty("filter").GetString(), Is.EqualTo("-line:clk"));
            JsonElement kind = root.GetProperty("fields")[0];
            Assert.That(kind.GetProperty("key").GetString(), Is.EqualTo("kind"));
            Assert.That(kind.GetProperty("form").GetString(), Is.EqualTo("names"));
            Assert.That(kind.GetProperty("values")[0].GetProperty("name").GetString(), Is.EqualTo("lines"));
            JsonElement value = root.GetProperty("fields")[5];
            Assert.That(value.GetProperty("form").GetString(), Is.EqualTo("hex"));
            Assert.That(value.GetProperty("highest").GetString(), Is.EqualTo("FF"));
            Assert.That(root.GetProperty("saved")[0].GetProperty("name").GetString(), Is.EqualTo("loads"));
            Assert.That(root.GetProperty("saved")[0].GetProperty("filter").GetString(), Is.EqualTo("kind:fastload"));
        }

        /// <summary>
        /// --show gives only what the filter shows, on bus.read and on bus.dump, and changes nothing in what is
        /// recorded.
        /// </summary>
        [Test]
        public void Show_GivesOnlyWhatTheFilterShows_AndRecordsAsBefore()
        {
            Run("bus.read iec --show=kind:fastload");
            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(3));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#1 ").And.Contain("LOAD \"A\""));
            Assert.That(_ctx.Sink.Lines[1], Does.StartWith("#3 ").And.Contain("LOAD \"B\""));
            Assert.That(_ctx.Sink.Lines[2], Is.EqualTo("Read on with --after 3."));

            _ctx.Sink.Lines.Clear();
            Run("bus.read iec --show=\"-kind:fastload\"");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#2 ").And.Contain("ATN"));

            _ctx.Sink.Lines.Clear();
            Run("bus.dump iec --show=line:atn");
            Assert.That(_ctx.Sink.Lines[0], Does.EndWith("filter (everything). Showing only: line:atn"));
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[1], Does.StartWith("#2 "));

            _ctx.Sink.Lines.Clear();
            Run("bus.dump all --show=device:9");
            Assert.That(_ctx.Sink.Lines, Has.Some.Contains("Showing only: device:9"));
            Assert.That(_ctx.Sink.Lines, Has.None.StartsWith("#"), "nothing came from device 9");

            _ctx.Sink.Lines.Clear();
            Run("bus.read iec");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(4), "all three records are still there");
            Assert.That(_machine.DebugBuses.Buses[1].Trace!.FilterText, Is.Empty);
        }

        /// <summary>A filter the bus does not know is refused, and the refusal says where its words are listed.</summary>
        [Test]
        public void Show_WithAWordTheBusDoesNotKnow_IsRefused()
        {
            Run("bus.read iec --show=port:3F8");

            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Errors[0], Does.Contain("has no 'port:'").And.Contain("bus.fields iec"));
            Assert.That(_ctx.Sink.Lines, Is.Empty);
        }

        /// <summary>
        /// A filter saved under a name is listed, shows through @name, is made the recording filter by
        /// bus.filter.load, and is gone after bus.filter.delete.
        /// </summary>
        [Test]
        public void SavedFilter_IsListed_Shown_Loaded_AndDeleted()
        {
            Run("bus.filter.save iec loads kind:fastload -device:9");
            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "Saved 'loads' for iec buses: kind:fastload -device:9" }));

            _ctx.Sink.Lines.Clear();
            Run("bus.filter.list");
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "iec  loads  kind:fastload -device:9" }));

            _ctx.Sink.Lines.Clear();
            Run("bus.read iec --show=@loads");
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(3));
            Assert.That(_ctx.Sink.Lines[1], Does.StartWith("#3 "));

            _ctx.Sink.Lines.Clear();
            Run("bus.filter.load iec loads");
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "IEC trace records only: kind:fastload -device:9" }));
            Assert.That(_machine.DebugBuses.Buses[1].Trace!.FilterText, Is.EqualTo("kind:fastload -device:9"));

            // Without terms the filter the bus records with is saved.
            Run("bus.filter.save iec now");
            _ctx.Sink.Lines.Clear();
            Run("bus.filter.list iec --json");
            using (JsonDocument document = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines)))
            {
                JsonElement saved = document.RootElement.GetProperty("saved");
                Assert.That(saved.GetArrayLength(), Is.EqualTo(2));
                Assert.That(saved[1].GetProperty("kind").GetString(), Is.EqualTo("iec"));
                Assert.That(saved[1].GetProperty("name").GetString(), Is.EqualTo("now"));
                Assert.That(saved[1].GetProperty("filter").GetString(), Is.EqualTo("kind:fastload -device:9"));
            }

            _ctx.Sink.Lines.Clear();
            Run("bus.filter.delete iec loads");
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "The saved filter 'loads' for iec buses is gone." }));
            Run("bus.read iec --show=@loads");
            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Errors[0], Does.Contain("no filter 'loads' is saved for iec buses. Saved: now."));
        }

        /// <summary>What cannot be saved is refused in plain words.</summary>
        /// <param name="line">The command.</param>
        /// <param name="expected">Words of the refusal.</param>
        [TestCase("bus.filter.save iec loads", "there is no filter to save")]
        [TestCase("bus.filter.save iec lo+ads kind:bytes", "letters, digits")]
        [TestCase("bus.filter.save iec loads text:\"open", "not closed")]
        [TestCase("bus.filter.load iec nothere", "no filter 'nothere' is saved for iec buses. None is saved yet")]
        [TestCase("bus.filter.delete iec nothere", "no filter 'nothere' is saved")]
        [TestCase("bus.dump all --show=@loads", "name the bus, not all")]
        public void WhatCannotBeSavedOrFound_IsRefused(string line, string expected)
        {
            Run(line);

            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Errors[0], Does.Contain(expected));
        }

        /// <summary>
        /// bus.follow waits while nothing the filter shows has come, is not woken by an event the filter leaves out,
        /// answers when one it shows comes, and leaves nobody listening on the bus.
        /// </summary>
        [Test]
        public void Follow_WaitsForTheNextEventTheFilterShows()
        {
            IBusTraceSource trace = _machine.DebugBuses.Buses[1].Trace!;
            int listeners = trace.Recorder.Recorded!.GetInvocationList().Length;   // the IEC bus listens to its own records
            FollowContext caller = new FollowContext(_ctx.Sink);
            Task follow = Task.Run(() => _dispatcher.InvokeText("bus.follow iec --show=kind:fastload --timeout=60000", caller));
            Assert.That(caller.FirstLook.Wait(30000), Is.True, "the command took its first look at the bus");

            caller.OnTheMachine(() => _computer.SetAtn(false));   // a line change: not shown
            Assert.That(follow.Wait(200), Is.False, "an event the filter leaves out does not end the wait");
            caller.OnTheMachine(() => Load("C"));

            Assert.That(follow.Wait(30000), Is.True, "the LOAD ended the wait");
            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#").And.Contain("LOAD \"C\""));
            string number = _ctx.Sink.Lines[0].Substring(1, _ctx.Sink.Lines[0].IndexOf(' ') - 1);
            Assert.That(long.Parse(number, System.Globalization.CultureInfo.InvariantCulture), Is.GreaterThan(4), "behind the line change that was not shown");
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("Read on with --after " + number + "."));
            Assert.That(trace.Recorder.Recorded!.GetInvocationList(), Has.Length.EqualTo(listeners), "only the bus itself still listens to its records");
            Assert.That(trace.LineRecorder!.Recorded, Is.Null);
        }

        /// <summary>
        /// With --after it gives at once what is there; when the time is up with nothing new it says so and gives
        /// the number to go on from, in JSON too.
        /// </summary>
        [Test]
        public void Follow_GivesWhatIsThere_AndSaysWhenNothingCame()
        {
            FollowContext caller = new FollowContext(_ctx.Sink);

            _dispatcher.InvokeText("bus.follow iec --after=1 --timeout=60000", caller);
            Assert.That(_ctx.Sink.Lines, Has.Count.EqualTo(3));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#2 "));
            Assert.That(_ctx.Sink.Lines[2], Is.EqualTo("Read on with --after 3."));

            _ctx.Sink.Lines.Clear();
            _dispatcher.InvokeText("bus.follow iec --timeout=1", caller);
            Assert.That(_ctx.Sink.Lines, Is.EqualTo(new[] { "Nothing new. Read on with --after 3." }));

            _ctx.Sink.Lines.Clear();
            _dispatcher.InvokeText("bus.follow iec --timeout=1 --json", caller);
            using JsonDocument document = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            Assert.That(document.RootElement.GetProperty("after").GetInt64(), Is.EqualTo(3));
            Assert.That(document.RootElement.GetProperty("records").GetArrayLength(), Is.EqualTo(0));
        }

        /// <summary>
        /// Where a wait would hold up the machine or the window it is refused; without a wait it reads like
        /// bus.read; with the trace off a wait is refused because nothing can come.
        /// </summary>
        [Test]
        public void Follow_IsRefusedWhereItCannotWait()
        {
            Run("bus.follow iec");
            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Errors[0], Does.Contain("cannot wait here"));

            Run("bus.follow iec --timeout=0 --after=2");
            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("#3 "));

            Run("bus.trace off iec");
            _dispatcher.InvokeText("bus.follow iec --timeout=50", new FollowContext(_ctx.Sink));
            Assert.That(_ctx.Sink.Errors, Has.Count.EqualTo(2));
            Assert.That(_ctx.Sink.Errors[1], Does.Contain("trace is off").And.Contain("bus.trace on iec"));
        }

        /// <summary>A filter whose first term has a minus sign is saved as it is written, not read as an option.</summary>
        [Test]
        public void AFilterThatStartsWithAMinusSign_IsSaved()
        {
            Run("bus.filter.save iec no-lines -kind:lines");
            Assert.That(_ctx.Sink.Errors, Is.Empty);
            _ctx.Sink.Lines.Clear();

            Run("bus.filter.list iec");

            Assert.That(string.Join("\n", _ctx.Sink.Lines), Does.Contain("no-lines").And.Contain("-kind:lines"));
        }

        private void Run(string line) => _dispatcher.InvokeText(line, _ctx);

        private void Load(string name)
        {
            _bus.NoteShortcut(IecShortcut.Load, 8, name, 100, string.Empty);
        }

        /// <summary>
        /// A caller with a thread of its own, as the MCP server is. One lock stands for the machine's thread, so
        /// the test can make traffic while the command waits.
        /// </summary>
        private sealed class FollowContext : IWaitingCommandContext
        {
            private readonly object _machine = new object();

            public FollowContext(ICommandOutputSink output)
            {
                Output = output;
            }

            public event ContextChanged? HostChanged
            {
                add { }
                remove { }
            }

            /// <summary>Gets a signal set once the command has looked at the machine for the first time.</summary>
            public ManualResetEventSlim FirstLook { get; } = new ManualResetEventSlim();

            public object? Host => null;

            public ICommandOutputSink Output { get; }

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services => null!;

            public bool IsOnMachineThread => false;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                lock (_machine)
                {
                    action();
                }
                FirstLook.Set();
            }

            /// <summary>Does what the machine does, under the same lock.</summary>
            /// <param name="action">What it does.</param>
            public void OnTheMachine(Action action)
            {
                lock (_machine)
                {
                    action();
                }
            }

            public string RunCommand(string line) => string.Empty;
        }
    }
}
