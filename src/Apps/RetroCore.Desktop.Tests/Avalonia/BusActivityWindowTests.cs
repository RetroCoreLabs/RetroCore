//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.IEC;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;

    /// <summary>
    /// The Bus Activity window as a whole: its pages, the memory, the recorders of every bus, and the page that
    /// puts all of them in one order. The page of one bus is in <see cref="BusPageTests"/>.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class BusActivityWindowTests
    {
        private readonly List<string> _commands = new List<string>();
        private SystemBus _bus = null!;
        private StubMachine _machine = null!;
        private RecordingBus _isa = null!;
        private IECBus _iec = null!;
        private IBusTraceSource _memory = null!;
        private EmulationEngine _engine = null!;
        private BusActivityWindow _window = null!;

        /// <summary>A machine with memory, an IEC bus and a third bus that records.</summary>
        [SetUp]
        public void SetUp()
        {
            _commands.Clear();
            _bus = new SystemBus();
            _bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            _machine = new StubMachine(_bus);
            _iec = new IECBus();
            _isa = new RecordingBus();
            _machine.DebugBuses.Register("IEC", BusKind.Iec, _iec);
            _machine.DebugBuses.Register("ISA", BusKind.Isa, _isa);
            _memory = _machine.DebugBuses.Buses[0].Trace!;
            _engine = new EmulationEngine();
            _engine.AttachMachine(_machine);
        }

        /// <summary>Closes the window.</summary>
        [TearDown]
        public void TearDown()
        {
            _window?.Close();
            _engine.DetachMachine();
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
        }

        /// <summary>Each bus has a page, and all of them have one together; a bus that records is in front.</summary>
        [AvaloniaTest]
        public void EveryBus_HasItsPage()
        {
            Open();
            Assert.That(_window.PageIds, Is.EqualTo(new[] { "memory", "iec", "isa", "all" }));
            Assert.That(_window.SelectedId, Is.EqualTo("iec"), "nothing records, so the first bus beside the memory");
            _isa.SetTracing(true);
            BusWindowParts.Refresh(_window);
            Assert.That(_window.SelectedId, Is.EqualTo("isa"), "it records");

            Assert.That(_window.SelectBus("IEC"), Is.True, "by its name");
            BusWindowParts.Refresh(_window);
            Assert.That(_window.SelectedId, Is.EqualTo("iec"), "what the user chose stays");
            Assert.That(_window.SelectBus("scsi"), Is.False);
        }

        /// <summary>Looking changes nothing: no recorder is switched, nothing is put on the memory bus, nothing is recorded.</summary>
        [AvaloniaTest]
        public void OpeningTheWindow_ChangesNothingInTheMachine()
        {
            _isa.SetTracing(true);
            _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            long last = _machine.DebugBuses.Order.Last;
            Open();
            for (int i = 0; i < _window.PageIds.Count; i++)
            {
                _window.SelectBus(_window.PageIds[i]);
                BusWindowParts.Refresh(_window);
                Assert.That(_bus.MemoryStreamer, Is.Null, _window.SelectedId);
            }
            Assert.That(_memory.IsTracing, Is.False);
            Assert.That(_isa.IsTracing, Is.True);
            Assert.That(_isa.SwitchCount, Is.EqualTo(1));
            Assert.That(_isa.Recorder.Count, Is.EqualTo(1));
            Assert.That(_machine.DebugBuses.Order.Last, Is.EqualTo(last));
            Assert.That(_commands, Is.Empty);
        }

        /// <summary>
        /// A write and two reads light their square in the colour of reading, are counted, and are listed in words.
        /// The bus is given back when another page comes to the front, and its recorder goes on.
        /// </summary>
        [AvaloniaTest]
        public void TheMemory_LightsUp_WhileItsPageIsInFront()
        {
            _memory.SetTracing(true);
            object? before = _bus.MemoryStreamer;
            Open();
            _window.SelectBus("memory");
            BusMemoryPage page = (BusMemoryPage)_window.Page!;
            BusActivityMap map = page.Map!;
            int cell = map.CellOf(0x1234);
            Assert.That(page.Heatmap.PixelOfCell(cell), Is.EqualTo(0xFF000000u), "untouched is black");
            Assert.That(_bus.MemoryStreamer, Is.Not.SameAs(before));

            _bus.WriteMemory(0x1234, 0x5A);
            _bus.ReadMemory(0x1234);
            _bus.ReadMemory(0x1234);
            BusWindowParts.Refresh(_window);
            uint pixel = page.Heatmap.PixelOfCell(cell);
            Assert.That((pixel >> 8) & 0xFF, Is.GreaterThan((pixel >> 16) & 0xFF), "two reads beat one write: green");
            Assert.That(page.RecentTexts, Is.EqualTo(new[] { "read 0x00001234 = 0x5A", "read 0x00001234 = 0x5A", "write 0x00001234 = 0x5A" }));
            Assert.That(page.Describe(cell), Is.EqualTo("0x00000000 to 0x0000FFFF:  2 read, 1 write"));
            Assert.That(page.TotalsText, Does.StartWith("3 accesses, read 2, write 1"));
            Assert.That(page.AxisText, Is.EqualTo("Address: 4,294,967,296 places in 65,536 squares, 65,536 in each"));
            Assert.That(_memory.Recorder.Count, Is.EqualTo(3), "the recorder gets them as well");

            page.ShowKind(BusActivityKind.Read, false);
            Assert.That((page.Heatmap.PixelOfCell(cell) >> 16) & 0xFF, Is.GreaterThan((page.Heatmap.PixelOfCell(cell) >> 8) & 0xFF), "without reads the write shows: red");

            _window.SelectBus("iec");
            Assert.That(_bus.MemoryStreamer, Is.SameAs(before), "given back");
            Assert.That(_memory.IsTracing, Is.True);
            _bus.WriteMemory(0x1235, 1);
            Assert.That(_memory.Recorder.Count, Is.EqualTo(4));
        }

        /// <summary>"Clear picture" makes the squares black and counts from zero; the recording stays.</summary>
        [AvaloniaTest]
        public void ClearPicture_KeepsWhatWasRecorded()
        {
            _memory.SetTracing(true);
            Open();
            _window.SelectBus("memory");
            BusMemoryPage page = (BusMemoryPage)_window.Page!;
            _bus.ReadMemory(0x1234);
            BusWindowParts.Refresh(_window);
            int cell = page.Map!.CellOf(0x1234);
            Assert.That(page.Heatmap.PixelOfCell(cell), Is.Not.EqualTo(0xFF000000u));
            BusWindowParts.Click(_window, "Clear picture");
            BusWindowParts.Refresh(_window);
            Assert.That(page.Heatmap.PixelOfCell(cell), Is.EqualTo(0xFF000000u));
            Assert.That(page.TotalsText, Does.StartWith("0 accesses"));
            Assert.That(page.RecentTexts, Is.Empty);
            Assert.That(_memory.Recorder.Count, Is.EqualTo(1));
            Assert.That(_commands, Is.Empty);
        }

        /// <summary>Frozen, the picture and the list of the memory stand still, and nothing old comes in afterwards.</summary>
        [AvaloniaTest]
        public void TheMemory_StandsStill_WhenFrozen()
        {
            _memory.SetTracing(true);
            Open();
            _window.SelectBus("memory");
            BusMemoryPage page = (BusMemoryPage)_window.Page!;
            _bus.ReadMemory(0x10);
            BusWindowParts.Refresh(_window);
            _window.IsFrozen = true;
            _bus.ReadMemory(0x20);
            BusWindowParts.Refresh(_window);
            Assert.That(page.RecentTexts, Has.Count.EqualTo(1));
            _window.IsFrozen = false;
            _bus.ReadMemory(0x30);
            BusWindowParts.Refresh(_window);
            Assert.That(page.RecentTexts, Has.Count.EqualTo(2));
            Assert.That(page.RecentTexts[0], Does.StartWith("read 0x00000030"));
        }

        /// <summary>Closing gives the memory bus back and leaves the recorders as they are: a command may be using them.</summary>
        [AvaloniaTest]
        public void Closing_GivesTheMemoryBack_AndLeavesTheRecorders()
        {
            _memory.SetTracing(true);
            object? before = _bus.MemoryStreamer;
            Open();
            _window.SelectBus("memory");
            Assert.That(_bus.MemoryStreamer, Is.Not.SameAs(before));
            _window.Close();
            Assert.That(_bus.MemoryStreamer, Is.SameAs(before));
            Assert.That(_memory.IsTracing, Is.True);
            Assert.That(_window.StateText, Is.EqualTo("closed"));
        }

        /// <summary>
        /// The recorders on the page of all buses: each under the bus it hangs off, with a box, a filter and counts.
        /// They act on the recorder the commands use, and what a command changes shows at once.
        /// </summary>
        [AvaloniaTest]
        public void TheRecorders_SwitchFilterAndCount_EveryBus()
        {
            BusRecorderTree tree = OpenAll().Tree;
            Assert.That(tree.Texts, Is.EqualTo(new[] { "Memory: off, 0 kept, 0 lost", "  IEC: off, 0 kept, 0 lost", "  ISA: off, 0 kept, 0 lost" }));

            tree.Tick(2, true);
            Assert.That(_isa.IsTracing, Is.True, "the box is the bus's own switch");
            tree.TypeFilter(0, "kind:write");
            Assert.That(tree.ErrorText, Is.Empty);
            Assert.That(_memory.FilterText, Is.EqualTo("kind:write"));

            _memory.SetTracing(true);
            _bus.WriteMemory(0x4000, 0x99);
            _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            BusWindowParts.Refresh(_window);
            Assert.That(tree.Texts[0], Is.EqualTo("Memory: on, 1 kept, 0 lost"));
            Assert.That(tree.Texts[2], Is.EqualTo("  ISA: on, 1 kept, 0 lost"));
            Assert.That(tree.IsTicked(0), Is.True, "a switch made elsewhere shows in the box");
            _isa.SetTracing(false);
            BusWindowParts.Refresh(_window);
            Assert.That(tree.IsTicked(2), Is.False);
            Assert.That(_isa.SwitchCount, Is.EqualTo(2), "the window never switches by itself");
        }

        /// <summary>A store that is full takes no newer records, or drops the oldest: the bottom row says which.</summary>
        [AvaloniaTest]
        public void AFullStore_SaysWhichRecordsAreNotThere()
        {
            _isa.SetTracing(true);
            Open();
            _window.SelectBus("isa");
            for (int i = 0; i < 20; i++) _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            BusWindowParts.Refresh(_window);
            Assert.That(_window.Page!.KeptText(), Is.EqualTo("16 records kept, 4 newer not kept, the store is full"));
            _isa.Recorder.Mode = BusTraceFullMode.KeepNewest;
            _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            BusWindowParts.Refresh(_window);
            Assert.That(_window.Page!.KeptText(), Is.EqualTo("16 records kept, 5 older dropped"));
        }

        /// <summary>A filter the bus refuses stays in its field to be mended, with the reason; one set elsewhere shows.</summary>
        [AvaloniaTest]
        public void ARefusedFilter_StaysInTheField()
        {
            BusRecorderTree tree = OpenAll().Tree;
            tree.TypeFilter(0, "kind:write");
            tree.TypeFilter(0, "kind:wrte addr:400");
            BusWindowParts.Refresh(_window);
            Assert.That(tree.ErrorText, Does.EndWith("Not changed: it goes on recording only kind:write."));
            Assert.That(tree.FilterField(0), Is.EqualTo("kind:wrte addr:400"), "what was typed is still there");
            Assert.That(_memory.FilterText, Is.EqualTo("kind:write"));

            Assert.That(_memory.TrySetFilter("kind:read", out string error), Is.True, error);
            BusWindowParts.Refresh(_window);
            Assert.That(tree.FilterField(0), Is.EqualTo("kind:read"));
        }

        /// <summary>The records of every bus stand in the order they came, the newest first, each with its bus; a mark says where it is.</summary>
        [AvaloniaTest]
        public void AllBuses_PutsTheirRecords_InOneOrder()
        {
            Assert.That(_memory.TrySetFilter("kind:write", out string error), Is.True, error);
            _memory.SetTracing(true);
            _isa.SetTracing(true);
            _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
            _bus.WriteMemory(0x4000, 0x99);
            long mark = _machine.DebugBuses.Order.Next();
            _memory.Recorder.AddMarker(mark, 20, "step two");
            _isa.Recorder.AddMarker(mark, 20, "step two");
            _isa.Recorder.Add(30, 0x3F8, 0x42, BusActivityKind.IoWrite, 1);

            BusStoryArea area = OpenAll().Area;
            area.ShowRecords = true;
            BusWindowParts.Refresh(_window);
            IReadOnlyList<string> rows = area.Records.Texts;
            Assert.That(rows, Has.Count.EqualTo(4), string.Join(" | ", rows));
            Assert.That(rows[0], Does.Contain("isa  #4"));
            Assert.That(rows[1], Does.Contain("mark: #3 step two (on memory, isa)"));
            Assert.That(rows[2], Does.Contain("memory  #2 write 4000h = 99h"));
            Assert.That(rows[3], Does.Contain("isa  #1"));
            Assert.That(area.Records.LineAt(0).BrushKey, Is.EqualTo(area.Records.LineAt(3).BrushKey));
            Assert.That(area.Records.LineAt(0).BrushKey, Is.Not.EqualTo(area.Records.LineAt(2).BrushKey), "each bus has its colour");
            Assert.That(area.Records.LineAt(1).BrushKey, Is.EqualTo("WarningBrush"));
        }

        /// <summary>Without a machine the window says so; a machine that starts later gets its pages.</summary>
        [AvaloniaTest]
        public void WithoutAMachine_ItSaysSo()
        {
            _engine.DetachMachine();
            Open();
            Assert.That(_window.PageIds, Is.Empty);
            Assert.That(_window.NothingText, Does.StartWith("No machine is running."));
            Assert.That(_window.StateText, Is.EqualTo("open, no bus"));

            _engine.AttachMachine(_machine);
            BusWindowParts.Refresh(_window);
            Assert.That(_window.PageIds, Has.Count.EqualTo(4));
            Assert.That(_window.NothingText, Is.Empty);
            _engine.DetachMachine();
            BusWindowParts.Refresh(_window);
            Assert.That(_window.PageIds, Is.Empty);
        }

        /// <summary>What the commands ui.bus.* ask is done, and ui.state can tell it.</summary>
        [AvaloniaTest]
        public void TheCommands_ChangeTheWindow()
        {
            Open();
            _window.Carry(BusActivityAction.Select, "iec");
            _window.Carry(BusActivityAction.ShowTimeline, string.Empty);
            Assert.That(_window.SelectedId, Is.EqualTo(BusActivityWindow.AllKey));
            _window.Carry(BusActivityAction.ShowSelectedBus, string.Empty);
            Assert.That(_window.SelectedId, Is.EqualTo("iec"));
            _window.Carry(BusActivityAction.ShowRecords, string.Empty);
            _window.Carry(BusActivityAction.Freeze, "on");
            Assert.That(_window.StateText, Does.StartWith("open, page: iec").And.Contain(", records, ").And.EndWith(", frozen"));
            _window.Carry(BusActivityAction.Freeze, "off");
            _window.Carry(BusActivityAction.ShowStory, string.Empty);
            Assert.That(_window.StateText, Does.Contain(", story, ").And.Not.Contain("frozen"));
            _window.Carry(BusActivityAction.Select, "scsi");
            Assert.That(_window.ErrorText, Is.EqualTo("This machine has no bus 'scsi'."));
        }

        /// <summary>Every text of the memory page and of the page of all buses can be read, in both themes.</summary>
        [AvaloniaTest]
        public void EveryText_CanBeRead_InBothThemes()
        {
            _memory.SetTracing(true);
            _isa.SetTracing(true);
            Open();
            for (int t = 0; t < 2; t++)
            {
                ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                _window.SelectBus("memory");
                _bus.ReadMemory(0x10);
                BusWindowParts.Refresh(_window);
                BusWindowParts.AssertReadable(_window, "memory " + t, 15);
                _window.SelectBus(BusActivityWindow.AllKey);
                _window.Page!.Lists!.ShowRecords = true;
                _isa.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
                _isa.Recorder.AddMarker(_machine.DebugBuses.Order.Next(), 20, "a mark");
                BusWindowParts.Refresh(_window);
                BusWindowParts.AssertReadable(_window, "all " + t, 20);
            }
        }

        /// <summary>At its smallest size nothing of these two pages runs out of the window.</summary>
        [AvaloniaTest]
        public void AtItsSmallest_NothingIsCutOff()
        {
            _memory.SetTracing(true);
            Open();
            _window.Width = _window.MinWidth;
            _window.Height = _window.MinHeight;
            _window.SelectBus("memory");
            _bus.ReadMemory(0x10);
            BusWindowParts.Refresh(_window);
            BusWindowParts.AssertInside(_window, "memory", 8);
            _window.SelectBus(BusActivityWindow.AllKey);
            BusWindowParts.Refresh(_window);
            BusWindowParts.AssertInside(_window, "all", 7);
        }

        /// <summary>The ground of the window follows the theme.</summary>
        [AvaloniaTest]
        public void TheGround_FollowsTheTheme()
        {
            Open();
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Color dark = ((ISolidColorBrush)_window.Background!).Color;
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
            Assert.That(((ISolidColorBrush)_window.Background!).Color, Is.Not.EqualTo(dark));
        }

        private void Open()
        {
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            BusWindowParts.Refresh(_window);
        }

        private BusAllPage OpenAll()
        {
            Open();
            _window.SelectBus(BusActivityWindow.AllKey);
            BusWindowParts.Refresh(_window);
            return (BusAllPage)_window.Page!;
        }

        private bool Run(string commandLine, out string answer)
        {
            _commands.Add(commandLine);
            answer = "done";
            return true;
        }

        // A bus with a recorder and no transfers, that counts how often it was switched.
        private sealed class RecordingBus : BusActivitySourceBase, IBusTraceSource
        {
            private readonly BusTraceRecorder _recorder = new BusTraceRecorder(16);

            public RecordingBus()
                : base("ISA", "Port", 0x10000, BusActivityKind.IoRead | BusActivityKind.IoWrite)
            {
            }

            public int SwitchCount { get; private set; }

            public bool IsTracing { get; private set; }

            public BusTraceRecorder Recorder => _recorder;

            public string FilterText => string.Empty;

            public string FilterHelp => "everything";

            public void SetTracing(bool on)
            {
                IsTracing = on;
                SwitchCount++;
            }

            public bool TrySetFilter(string? text, out string error)
            {
                error = string.Empty;
                return true;
            }

            public string DescribeRecord(in BusTraceRecord record) => string.Empty;

            protected override void OnAttach()
            {
            }

            protected override void OnDetach()
            {
            }
        }
    }
}
