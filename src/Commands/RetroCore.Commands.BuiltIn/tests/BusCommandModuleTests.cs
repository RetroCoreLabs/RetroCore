//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>bus.*</c> commands, typed through the real dispatcher at a machine that registers
    /// its memory bus (no recorder) and a bus with a recorder. The commands must act on the bus's
    /// own trace object, so a switch or filter set here is what every other user of that bus sees.
    /// </summary>
    [TestFixture]
    public sealed class BusCommandModuleTests
    {
        /// <summary>
        /// bus.list shows every registered bus by id, with the trace state of the one that records
        /// and "no recorder yet" for the one that does not.
        /// </summary>
        [Test]
        public void List_ShowsEveryBus_AndTheTraceState()
        {
            Harness h = Setup();
            h.Trace.SetTracing(true);
            h.Trace.Recorder.Add(0, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);

            h.Run("bus.list");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1));
            ITableModel t = h.Ctx.Sink.Tables[0];
            Assert.That(t.RowCount, Is.EqualTo(3));
            Assert.That(t.Cell(0, 0), Is.EqualTo("memory"));
            Assert.That(t.Cell(0, 3), Is.EqualTo("off"), "the memory bus has its own trace, off until asked");
            Assert.That(t.Cell(1, 0), Is.EqualTo("isa"));
            Assert.That(t.Cell(1, 3), Is.EqualTo("on"));
            Assert.That(t.Cell(1, 4), Is.EqualTo("1"), "records kept");
            Assert.That(t.Cell(2, 0), Is.EqualTo("econet"));
            Assert.That(t.Cell(2, 3), Is.EqualTo("no recorder yet"));
        }

        /// <summary>
        /// bus.list shows the buses as a tree: a bus registered with a parent is listed under it,
        /// one step further in, even when the parent was registered after it; a bus with no
        /// parent given hangs off the memory bus.
        /// </summary>
        [Test]
        public void List_ShowsTheBuses_AsATree()
        {
            FakeLoaderMachine machine = new FakeLoaderMachine();
            machine.DebugBuses.Register("IDE", BusKind.Ata, new object(), "ISA");   // before its parent
            machine.DebugBuses.Register("Econet", BusKind.Econet, new object());
            machine.DebugBuses.Register("ISA", BusKind.Isa, new FakeTraceSource());
            FakeSession session = new FakeSession { MachineToAttach = machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new BusCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            dispatcher.InvokeText("bus.list", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            ITableModel t = ctx.Sink.Tables[0];
            Assert.That(t.RowCount, Is.EqualTo(4));
            string[] ids = { t.Cell(0, 0), t.Cell(1, 0), t.Cell(2, 0), t.Cell(3, 0) };
            Assert.That(ids, Is.EqualTo(new[] { "memory", "econet", "isa", "ide" }));
            string[] names = { t.Cell(0, 1), t.Cell(1, 1), t.Cell(2, 1), t.Cell(3, 1) };
            Assert.That(names, Is.EqualTo(new[] { "Memory", "  Econet", "  ISA", "    IDE" }));
        }

        /// <summary>
        /// bus.trace on and off drive the bus's own switch; on takes the size and the full mode.
        /// </summary>
        [Test]
        public void Trace_OnAndOff_DriveTheBusesOwnSwitch()
        {
            Harness h = Setup();

            h.Run("bus.trace on isa --ring=16 --mode=newest");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Trace.IsTracing, Is.True);
            Assert.That(h.Trace.Recorder.Capacity, Is.EqualTo(16));
            Assert.That(h.Trace.Recorder.Mode, Is.EqualTo(BusTraceFullMode.KeepNewest));

            h.Run("bus.trace off ISA");
            Assert.That(h.Trace.IsTracing, Is.False, "the registered name works as well as the id");
        }

        /// <summary>
        /// A wrong first word, a bad size, a bad mode, an unknown bus, and a bus with no recorder
        /// are each refused in plain words, and the switch is left alone.
        /// </summary>
        /// <param name="line">
        /// The command typed.
        /// </param>
        /// <param name="expected">
        /// Words the error must contain.
        /// </param>
        [TestCase("bus.trace start isa", "must be on or off")]
        [TestCase("bus.trace on isa --ring=0", "--ring is a number of records")]
        [TestCase("bus.trace on isa --mode=oldest", "--mode is first or newest")]
        [TestCase("bus.trace on scsi", "no bus called 'scsi'. Its buses: memory, isa, econet")]
        [TestCase("bus.trace on econet", "The Econet bus has no recorder yet")]
        [TestCase("bus.trace off isa --ring=4", "takes no --ring or --mode")]
        public void Trace_RefusesWhatItCannotDo(string line, string expected)
        {
            Harness h = Setup();

            h.Run(line);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain(expected));
            Assert.That(h.Trace.IsTracing, Is.False);
            Assert.That(h.Trace.Recorder.Capacity, Is.EqualTo(BusTraceRecorder.DefaultCapacity));
        }

        /// <summary>
        /// bus.filter hands the rest of the line to the bus as its filter; no terms clears it; a
        /// term the bus refuses is reported with the terms it knows, and the old filter stays.
        /// </summary>
        [Test]
        public void Filter_SetsClearsAndRefuses()
        {
            Harness h = Setup();

            h.Run("bus.filter isa kind:io port:3F8-3FF");
            Assert.That(h.Trace.FilterText, Is.EqualTo("kind:io port:3F8-3FF"));

            h.Run("bus.filter isa addr:1");
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("only knows kind: and port:").And.Contain(FakeTraceSource.Help));
            Assert.That(h.Trace.FilterText, Is.EqualTo("kind:io port:3F8-3FF"), "a refused filter changes nothing");

            h.Run("bus.filter isa");
            Assert.That(h.Trace.FilterText, Is.Empty);
        }

        /// <summary>
        /// bus.dump prints the kept records oldest first with number, time and the bus's own
        /// words; a count limits them and --last takes them from the end; a full keep-first store
        /// says how many more were lost.
        /// </summary>
        [Test]
        public void Dump_PrintsRecordsInWords()
        {
            Harness h = Setup();
            h.Trace.Recorder.Resize(3);
            for (uint i = 1; i <= 4; i++)
            {
                h.Trace.Recorder.Add(100 * i, 0x2F8, i, BusActivityKind.IoWrite, 3);
            }

            h.Run("bus.dump isa");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Lines[0], Does.Contain("3 records kept, 1 lost"));
            Assert.That(h.Ctx.Sink.Lines[1], Is.EqualTo("#1  t=100  member 3 wrote 1 at 2F8"));
            Assert.That(h.Ctx.Sink.Lines[3], Is.EqualTo("#3  t=300  member 3 wrote 3 at 2F8"));
            Assert.That(h.Ctx.Sink.Lines[4], Does.Contain("1 more events were lost"));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump isa 1 --last");
            Assert.That(h.Ctx.Sink.Lines[1], Does.Contain("Showing the last 1 of 3"));
            Assert.That(h.Ctx.Sink.Lines[2], Is.EqualTo("#3  t=300  member 3 wrote 3 at 2F8"));
        }

        /// <summary>
        /// bus.dump all merges every bus by the machine's one order number: an ISA record, a real
        /// write on the machine's memory bus, then an ISA record again come out numbered 1, 2, 3
        /// in that order, each with its bus id; --last takes the newest of the merged list.
        /// </summary>
        [Test]
        public void DumpAll_MergesEveryBus_ByTheMachinesOrderNumber()
        {
            Harness h = Setup();
            RetroCore.SystemBus.SystemBus bus = (RetroCore.SystemBus.SystemBus)h.Machine.Bus;
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            h.Run("bus.filter memory kind:write");
            h.Run("bus.trace on memory");
            h.Trace.SetTracing(true);

            h.Trace.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            bus.WriteMemory(0x4000, 0x99);
            h.Trace.Recorder.Add(30, 0x3F8, 0x42, BusActivityKind.IoWrite, 1);

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump all");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            System.Collections.Generic.List<string> records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(3), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#1  t=10  isa  member 1 wrote 65 at 3F8"));
            Assert.That(records[1], Does.StartWith("#2  t=").And.EndWith("  memory  write 4000h = 99h"));
            Assert.That(records[2], Is.EqualTo("#3  t=30  isa  member 1 wrote 66 at 3F8"));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump all 1 --last");
            records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#3  t=30  isa  member 1 wrote 66 at 3F8"));
        }

        /// <summary>
        /// The CPU trace takes its numbers from the same counter, so bus.dump all puts the traced
        /// instructions between the bus records in the order they happened, as bus "cpu".
        /// </summary>
        [Test]
        public void DumpAll_PutsTheCpuTrace_BetweenTheBusRecords()
        {
            Harness h = Setup();
            FakeLoaderMachine machine = (FakeLoaderMachine)h.Machine;
            h.Trace.SetTracing(true);

            h.Trace.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            machine.TraceOneInstruction(0x0100, 0xAA);
            h.Trace.Recorder.Add(30, 0x3F8, 0x42, BusActivityKind.IoWrite, 1);
            machine.TraceOneInstruction(0x0101, 0xBB);

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump all");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            System.Collections.Generic.List<string> records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(4), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#1  t=10  isa  member 1 wrote 65 at 3F8"));
            Assert.That(records[1], Does.StartWith("#2  t=").And.EndWith("  cpu  PC=0100 OP=AA"));
            Assert.That(records[2], Is.EqualTo("#3  t=30  isa  member 1 wrote 66 at 3F8"));
            Assert.That(records[3], Does.StartWith("#4  t=").And.EndWith("  cpu  PC=0101 OP=BB"));
        }

        /// <summary>
        /// --since starts at a record number, for one bus and for the merged list; --raw prints
        /// the stored fields instead of words; --raw with --decoded, and a --since that is not a
        /// number, are refused.
        /// </summary>
        [Test]
        public void Dump_Since_AndRaw()
        {
            Harness h = Setup();
            h.Trace.SetTracing(true);
            for (uint i = 1; i <= 4; i++)
            {
                h.Trace.Recorder.Add(10 * i, 0x3F8, i, BusActivityKind.IoWrite, 2);
            }

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump isa --since=3");
            System.Collections.Generic.List<string> records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(2), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#3  t=30  member 2 wrote 3 at 3F8"));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump all --since=4 --raw");
            records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#4  t=40  isa  kind=IoWrite addr=3F8h value=4h member=2"));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump isa --since=9");
            Assert.That(RecordLines(h), Is.Empty);
            Assert.That(h.Ctx.Sink.Lines[h.Ctx.Sink.Lines.Count - 1], Is.EqualTo("(no record from #9 on)"));

            h.Run("bus.dump isa --raw --decoded");
            h.Run("bus.dump isa --since=three");
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(2));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("cannot both be given"));
            Assert.That(h.Ctx.Sink.Errors[1], Does.Contain("--since is a record number"));
        }

        /// <summary>
        /// bus.mark puts one marker, with one order number, on every bus that is on and on no bus
        /// that is off; a dump of the bus shows it between the records around it, and a merged
        /// dump of two buses shows it once.
        /// </summary>
        [Test]
        public void Mark_PutsOneMarker_OnEveryBusThatIsOn()
        {
            Harness h = Setup();
            h.Trace.SetTracing(true);
            h.Trace.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);

            h.Run("bus.mark step two starts");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            h.Trace.Recorder.Add(30, 0x3F8, 0x42, BusActivityKind.IoWrite, 1);

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump isa");
            System.Collections.Generic.List<string> records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(3), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[0], Is.EqualTo("#1  t=10  member 1 wrote 65 at 3F8"));
            Assert.That(records[1], Does.StartWith("#2  t=").And.EndWith("  mark: step two starts"));
            Assert.That(records[2], Is.EqualTo("#3  t=30  member 1 wrote 66 at 3F8"));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump memory");
            Assert.That(RecordLines(h), Is.Empty, "the memory trace was off, so it got no marker");

            h.Run("bus.trace on memory");
            h.Run("bus.mark second");
            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump all");
            records = RecordLines(h);
            Assert.That(records.Count, Is.EqualTo(4), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(records[3], Does.StartWith("#4  t=").And.EndWith("  mark: second (on memory, isa)"));
        }

        /// <summary>
        /// bus.mark with no bus switched on, or with no text, is refused in plain words.
        /// </summary>
        /// <param name="line">
        /// The command typed.
        /// </param>
        /// <param name="expected">
        /// Words the error must contain.
        /// </param>
        [TestCase("bus.mark step one", "No bus trace is on")]
        [TestCase("bus.mark", "bus.mark needs the text")]
        public void Mark_RefusesWhatItCannotDo(string line, string expected)
        {
            Harness h = Setup();

            h.Run(line);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Lines));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain(expected));
        }

        /// <summary>
        /// bus.dump of an empty trace that is off says how to switch it on.
        /// </summary>
        [Test]
        public void Dump_Empty_SaysHowToSwitchOn()
        {
            Harness h = Setup();

            h.Run("bus.dump isa");

            Assert.That(h.Ctx.Sink.Lines[1], Does.Contain("bus.trace on isa"));
        }

        /// <summary>
        /// bus.clear forgets one bus's records, or every recording bus's with no bus named, and
        /// leaves the switch as it was.
        /// </summary>
        [Test]
        public void Clear_ForgetsTheRecords_AndLeavesTheSwitch()
        {
            Harness h = Setup();
            h.Trace.SetTracing(true);
            h.Trace.Recorder.Add(0, 1, 1, BusActivityKind.IoRead, 1);

            h.Run("bus.clear isa");
            Assert.That(h.Trace.Recorder.Count, Is.EqualTo(0));
            Assert.That(h.Trace.IsTracing, Is.True);

            h.Trace.Recorder.Add(0, 1, 1, BusActivityKind.IoRead, 1);
            h.Run("bus.clear");
            Assert.That(h.Trace.Recorder.Count, Is.EqualTo(0));
            Assert.That(h.Ctx.Sink.Lines[h.Ctx.Sink.Lines.Count - 1], Is.EqualTo("Cleared 2 bus traces."), "the ISA bus and the memory bus");
        }

        /// <summary>
        /// With no machine attached, every command says so.
        /// </summary>
        /// <param name="line">
        /// The command typed.
        /// </param>
        [TestCase("bus.list")]
        [TestCase("bus.trace on isa")]
        [TestCase("bus.filter isa kind:io")]
        [TestCase("bus.dump isa")]
        [TestCase("bus.clear")]
        [TestCase("bus.dump all")]
        [TestCase("bus.mark step one")]
        [TestCase("bus.read iec")]
        [TestCase("bus.stop iec error")]
        [TestCase("bus.stop.list")]
        [TestCase("bus.stop.clear")]
        [TestCase("bus.lines iec")]
        [TestCase("bus.transfers iec")]
        [TestCase("bus.transfer iec")]
        [TestCase("bus.save iec never-written.txt")]
        public void NoMachine_EveryCommandSaysSo(string line)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new BusCommandModule(new FakeSession()));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            dispatcher.InvokeText(line, ctx);

            Assert.That(ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        /// <summary>
        /// The memory bus through the commands, with real accesses on the machine's real system
        /// bus: bus.filter and bus.trace on reach its own trace, and bus.dump prints exactly the
        /// writes inside the filter, with address and value. Off again, the bus's streamer slot
        /// is empty, so tracing off costs the bus nothing.
        /// </summary>
        [Test]
        public void MemoryBus_RealAccesses_AreRecordedAndDumped()
        {
            Harness h = Setup();
            RetroCore.SystemBus.SystemBus bus = (RetroCore.SystemBus.SystemBus)h.Machine.Bus;
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");

            h.Run("bus.filter memory addr:4000-40FF kind:write");
            h.Run("bus.trace on memory");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            bus.WriteMemory(0x3FFF, 0x01);   // outside the filter
            bus.WriteMemory(0x4000, 0x99);
            bus.ReadMemory(0x4000);          // a read: outside the filter
            bus.WriteMemory(0x40FF, 0x42);
            h.Run("bus.trace off memory");
            bus.WriteMemory(0x4001, 0x55);   // after off: not recorded

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump memory");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Lines[0], Does.Contain("2 records kept, 0 lost").And.Contain("addr:4000-40FF kind:write"));
            Assert.That(h.Ctx.Sink.Lines[1], Does.EndWith("write 4000h = 99h"));
            Assert.That(h.Ctx.Sink.Lines[2], Does.EndWith("write 40FFh = 42h"));
            Assert.That(h.Ctx.Sink.Lines.Count, Is.EqualTo(3));
            Assert.That(bus.MemoryStreamer, Is.Null, "off: the trace has left the bus");
        }

        // The printed record lines of the last command: those that start with '#'.
        private static System.Collections.Generic.List<string> RecordLines(Harness h)
        {
            System.Collections.Generic.List<string> records = new System.Collections.Generic.List<string>();
            for (int i = 0; i < h.Ctx.Sink.Lines.Count; i++)
            {
                if (h.Ctx.Sink.Lines[i].StartsWith('#'))
                {
                    records.Add(h.Ctx.Sink.Lines[i]);
                }
            }
            return records;
        }

        /// <summary>
        /// A bus with a store of its own for line changes: size, mode, counts, dump and clear take in
        /// both stores, and the dump puts their records in order by number.
        /// </summary>
        [Test]
        public void ABusWithTwoStores_IsHandledAsOne()
        {
            Harness h = Setup();
            h.Trace.Lines = new BusTraceRecorder { Order = h.Machine.DebugBuses.Order };

            h.Run("bus.trace on isa --ring=8 --mode=newest");
            h.Trace.Recorder.Add(0, 1, 0, BusActivityKind.Data, 0);
            h.Trace.Lines.Add(0, 2, 0, BusActivityKind.Control, 0);
            h.Trace.Recorder.Add(0, 3, 0, BusActivityKind.Data, 0);
            Assert.That(h.Trace.Lines.Capacity, Is.EqualTo(8));
            Assert.That(h.Trace.Lines.Mode, Is.EqualTo(BusTraceFullMode.KeepNewest));

            h.Ctx.Sink.Lines.Clear();
            h.Run("bus.dump isa");
            Assert.That(h.Ctx.Sink.Lines[0], Does.Contain("3 records kept"));
            Assert.That(RecordLines(h), Is.EqualTo(new[]
            {
                "#1  t=0  member 0 wrote 0 at 1",
                "#2  t=0  member 0 wrote 0 at 2",
                "#3  t=0  member 0 wrote 0 at 3",
            }));

            h.Run("bus.clear isa");
            Assert.That(h.Trace.Recorder.Count + h.Trace.Lines.Count, Is.Zero);
        }

        // A machine with its memory bus and a recording bus registered as "ISA", attached, behind
        // a dispatcher holding only the bus.* commands.
        private static Harness Setup()
        {
            FakeLoaderMachine machine = new FakeLoaderMachine();
            FakeTraceSource trace = new FakeTraceSource();
            machine.DebugBuses.Register("ISA", BusKind.Isa, trace);
            machine.DebugBuses.Register("Econet", BusKind.Econet, new object());   // a bus with no recorder
            FakeSession session = new FakeSession { MachineToAttach = machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new BusCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return new Harness(dispatcher, ctx, trace, machine);
        }

        // The dispatcher, its context and the recording bus.
        private sealed class Harness
        {
            public Harness(CommandDispatcher dispatcher, RecordingContext ctx, FakeTraceSource trace, MachineBase machine)
            {
                Dispatcher = dispatcher;
                Ctx = ctx;
                Trace = trace;
                Machine = machine;
            }

            public MachineBase Machine { get; }

            public CommandDispatcher Dispatcher { get; }

            public RecordingContext Ctx { get; }

            public FakeTraceSource Trace { get; }

            public void Run(string line) => Dispatcher.InvokeText(line, Ctx);
        }

        // A bus with a real store and a small filter of its own: kind: and port: only.
        private sealed class FakeTraceSource : IBusTraceSource
        {
            public const string Help = "kind:<words> port:<hex>";

            private readonly BusTraceRecorder _recorder = new BusTraceRecorder();
            private string _filter = string.Empty;
            private bool _on;

            public string Name => "ISA";

            public bool IsTracing => _on;

            public BusTraceRecorder Recorder => _recorder;

            public BusTraceRecorder? Lines { get; set; }

            BusTraceRecorder? IBusTraceSource.LineRecorder => Lines;

            public string FilterText => _filter;

            public string FilterHelp => Help;

            public void SetTracing(bool on) => _on = on;

            public bool TrySetFilter(string? text, out string error)
            {
                System.Collections.Generic.List<BusTraceFilterTerm> terms = new System.Collections.Generic.List<BusTraceFilterTerm>();
                if (!BusTraceFilterText.TryParse(text, terms, out error))
                {
                    return false;
                }
                for (int i = 0; i < terms.Count; i++)
                {
                    if (terms[i].Key != "kind" && terms[i].Key != "port")
                    {
                        error = "This bus only knows kind: and port:.";
                        return false;
                    }
                }
                _filter = text == null ? string.Empty : text.Trim();
                return true;
            }

            public string DescribeRecord(in BusTraceRecord record)
            {
                return "member " + record.Member + " wrote " + record.Value + " at " + record.Address.ToString("X");
            }
        }
    }
}
