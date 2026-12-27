//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.IEC;
using RetroCore.CPU.Base;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// Covers the bus activity window against a machine with a real memory bus and an IEC bus
    /// registered for debugging: the picker lists both, memory accesses light the right cell with
    /// the right colour after a pump, the recent list fills, and switching bus swaps the map.
    ///
    /// <para>Everything asserted is what a user would see: the names offered, a cell that is lit,
    /// a list that has rows. A window that paints a black square renders perfectly.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class BusActivityWindowTests
    {
        private sealed class TwoBusMachine : StubMachine
        {
            public readonly IECBus Iec = new IECBus();

            public TwoBusMachine(SystemBus bus) : base(bus)
            {
                DebugBuses.Register("IEC", BusKind.Iec, Iec);
            }
        }

        // A machine with its memory bus and a bus that records, registered the way the PC/AT
        // registers its ISA bus.
        private sealed class RecordingBusMachine : StubMachine
        {
            public RecordingBusMachine(SystemBus bus, RecordingBus recording) : base(bus)
            {
                DebugBuses.Register("ISA", BusKind.Isa, recording);
            }
        }

        // A bus source with an on/off switch that counts how often it was switched.
        private sealed class RecordingBus : BusActivitySourceBase, IBusTraceSource
        {
            private readonly BusTraceRecorder _recorder = new BusTraceRecorder(16);
            private bool _on;

            public RecordingBus() : base("ISA", "Port", 0x10000, BusActivityKind.IoRead | BusActivityKind.IoWrite)
            {
            }

            public int SwitchCount { get; private set; }

            public bool IsTracing => _on;

            public BusTraceRecorder Recorder => _recorder;

            public string FilterText => string.Empty;

            public string FilterHelp => string.Empty;

            public void SetTracing(bool on)
            {
                _on = on;
                SwitchCount++;
            }

            public bool TrySetFilter(string? text, out string error)
            {
                error = string.Empty;
                return true;
            }

            public string DescribeRecord(in BusTraceRecord record) => string.Empty;

            protected override void OnAttach() { }

            protected override void OnDetach() { }
        }

        private static (EmulationEngine engine, SystemBus bus) EngineWithBuses()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new TwoBusMachine(bus));
            return (engine, bus);
        }

        // The colour of a solid brush, to compare brushes that may be different objects.
        private static global::Avalonia.Media.Color ColourOf(global::Avalonia.Media.IBrush? brush)
        {
            return ((global::Avalonia.Media.ISolidColorBrush)brush!).Color;
        }

        private static void Layout(BusActivityWindow window)
        {
            window.Show();
            window.Measure(new global::Avalonia.Size(1100, 720));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1100, 720));
        }

        [AvaloniaTest]
        public void ThePickerOffersEveryRegisteredBus()
        {
            (EmulationEngine engine, SystemBus _) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                IReadOnlyList<string> names = window.SourceNames;
                Assert.That(names.Count, Is.EqualTo(2));
                Assert.That(names[0], Is.EqualTo("Memory"), "MachineBase registers the memory bus itself");
                Assert.That(names[1], Is.EqualTo("IEC"));
                Assert.That(window.CurrentMap, Is.Not.Null, "the first bus is selected as soon as the window opens");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void AMemoryWriteLightsItsCellRedAfterAPump_AndIsListed()
        {
            (EmulationEngine engine, SystemBus bus) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                window.SelectSource(0);
                BusActivityMap map = window.CurrentMap!;
                int cell = map.CellOf(0x1234);
                Assert.That(window.PixelOfCell(cell), Is.EqualTo(0xFF000000u), "untouched cells are black");

                bus.WriteMemory(0x1234, 0x5A);
                bus.ReadMemory(0x1234);
                bus.ReadMemory(0x1234);

                int drained = window.PumpNow();
                Assert.That(drained, Is.EqualTo(3));
                Assert.That(map.HitsAt(cell, BusActivityKind.Write), Is.EqualTo(1U));
                Assert.That(map.HitsAt(cell, BusActivityKind.Read), Is.EqualTo(2U));

                uint pixel = window.PixelOfCell(cell);
                Assert.That(pixel, Is.Not.EqualTo(0xFF000000u), "a touched cell must be painted");
                uint red = (pixel >> 16) & 0xFF;
                uint green = (pixel >> 8) & 0xFF;
                Assert.That(green, Is.GreaterThan(red), "two reads beat one write, so the cell is the read colour (green)");

                Assert.That(window.RecentCount, Is.EqualTo(3), "every drained event is listed");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void SwitchingToTheIecBusGivesAMapWithOneCellPerLine()
        {
            (EmulationEngine engine, SystemBus _) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                window.SelectSource(1);
                Assert.That(window.CurrentMap, Is.Not.Null);
                Assert.That(window.CurrentMap!.Extent, Is.EqualTo(8UL), "one position per IECLine bit");
                Assert.That(window.CurrentMap.CellCount, Is.EqualTo(8));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void ClosingTheWindowHandsTheMemoryStreamerSlotBack()
        {
            (EmulationEngine engine, SystemBus bus) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                Assert.That(bus.MemoryStreamer, Is.Not.Null, "while watching, the source's streamer sits in the bus slot");
            }
            finally
            {
                window.Close();
            }

            Assert.That(bus.MemoryStreamer, Is.Null, "closing must put the slot back the way it was (empty)");
            engine.DetachMachine();
        }

        /// <summary>
        /// The left-hand tree lists every bus under the bus it hangs off, with an on/off box, a
        /// filter field and counts. The box and the field act on the bus's own trace (the one
        /// bus.trace and bus.filter use); a filter the bus refuses is shown and changes nothing;
        /// a switch made elsewhere and new records show on the next tick.
        /// </summary>
        [AvaloniaTest]
        public void TheBusTree_SwitchesFiltersAndCounts_EveryBus()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            RecordingBus recording = new RecordingBus();
            RecordingBusMachine machine = new RecordingBusMachine(bus, recording);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                IBusTraceSource memory = machine.DebugBuses.Buses[0].Trace!;
                window.TickNow();

                IReadOnlyList<string> rows = window.BusTreeRows;
                Assert.That(rows.Count, Is.EqualTo(2), string.Join(" | ", rows));
                Assert.That(rows[0], Is.EqualTo("Memory: off, 0 kept, 0 lost"));
                Assert.That(rows[1], Is.EqualTo("  ISA: off, 0 kept, 0 lost"), "the ISA bus hangs off the memory bus");

                window.SetBusTreeTracing(1, true);
                Assert.That(recording.IsTracing, Is.True, "the box is the bus's own switch");

                Assert.That(window.SetBusTreeFilter(0, "kind:write"), Is.Empty);
                Assert.That(memory.FilterText, Is.EqualTo("kind:write"));
                string refused = window.SetBusTreeFilter(0, "colour:blue");
                Assert.That(refused, Does.Contain("This bus knows"));
                Assert.That(memory.FilterText, Is.EqualTo("kind:write"), "a refused filter changes nothing");

                memory.SetTracing(true);   // as bus.trace on memory would
                bus.WriteMemory(0x4000, 0x99);
                recording.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
                window.TickNow();
                rows = window.BusTreeRows;
                Assert.That(rows[0], Is.EqualTo("Memory: on, 1 kept, 0 lost"));
                Assert.That(rows[1], Is.EqualTo("  ISA: on, 1 kept, 0 lost"));
                Assert.That(window.BusTreeChecked(0), Is.True, "a switch made elsewhere shows in the box");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// The Timeline tab merges every bus that records by record number: an ISA record, a real
        /// write on the memory bus, a marker on both, then an ISA record, come out in that order,
        /// each line naming its bus; the two buses are drawn in different colours and the marker
        /// in the warning colour.
        /// </summary>
        [AvaloniaTest]
        public void TheTimelineMergesEveryBus_ByRecordNumber()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            RecordingBus recording = new RecordingBus();
            RecordingBusMachine machine = new RecordingBusMachine(bus, recording);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                IBusTraceSource memory = machine.DebugBuses.Buses[0].Trace!;
                Assert.That(memory.TrySetFilter("kind:write", out string error), Is.True, error);
                memory.SetTracing(true);
                recording.SetTracing(true);

                recording.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
                bus.WriteMemory(0x4000, 0x99);
                long mark = machine.DebugBuses.Order.Next();
                memory.Recorder.AddMarker(mark, 20, "step two");
                recording.Recorder.AddMarker(mark, 20, "step two");
                recording.Recorder.Add(30, 0x3F8, 0x42, BusActivityKind.IoWrite, 1);
                memory.SetTracing(false);

                window.ShowTimelineNow();

                IReadOnlyList<string> rows = window.TimelineRows;
                Assert.That(rows.Count, Is.EqualTo(4), string.Join(" | ", rows));
                Assert.That(rows[0], Does.StartWith("#1  t=10  isa"));
                Assert.That(rows[1], Does.StartWith("#2  t=").And.EndWith("  memory  write 4000h = 99h"));
                Assert.That(rows[2], Is.EqualTo("#3  t=20  mark: step two (on memory, isa)"));
                Assert.That(rows[3], Does.StartWith("#4  t=30  isa"));
                Assert.That(ColourOf(window.TimelineRowBrush(0)), Is.Not.EqualTo(ColourOf(window.TimelineRowBrush(1))), "each bus has its own colour");
                Assert.That(ColourOf(window.TimelineRowBrush(0)), Is.EqualTo(ColourOf(window.TimelineRowBrush(3))));
                Assert.That(ColourOf(window.TimelineRowBrush(2)), Is.EqualTo(ColourOf(RetroCore.Desktop.Themes.ThemeBrushes.Warning)));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// A bus with a recorder gets a Record box, and it is the bus's own switch: ticking it
        /// switches the very object the bus.* commands use, and a switch made elsewhere (the CLI,
        /// the MCP) shows in the box on the next tick. A bus without a recorder has no box.
        /// </summary>
        [AvaloniaTest]
        public void TheRecordBoxIsTheBusesOwnSwitch()
        {
            SystemBus bus = new SystemBus();
            RecordingBus recording = new RecordingBus();
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new RecordingBusMachine(bus, recording));
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                window.SelectSource(0);
                Assert.That(window.RecordVisible, Is.False, "the memory bus has no recorder, so no Record box");

                window.SelectSource(1);
                Assert.That(window.RecordVisible, Is.True);
                Assert.That(window.RecordChecked, Is.False);

                window.SetRecord(true);
                Assert.That(recording.IsTracing, Is.True, "ticking Record switches the bus's own trace on");

                recording.SetTracing(false);   // as bus.trace off would
                window.TickNow();
                Assert.That(window.RecordChecked, Is.False, "a switch made elsewhere shows in the box");

                recording.SetTracing(true);
                window.TickNow();
                Assert.That(window.RecordChecked, Is.True);
                Assert.That(recording.SwitchCount, Is.EqualTo(3), "the window's own sync never switches the bus again");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }

            Assert.That(recording.IsTracing, Is.True, "closing the window leaves the trace as it was: the CLI may be using it");
        }

        [AvaloniaTest]
        public void WithNoMachineTheWindowSaysSoRatherThanThrowing()
        {
            EmulationEngine engine = new EmulationEngine();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.SourceNames.Count, Is.EqualTo(0));
                Assert.That(window.CurrentMap, Is.Null);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A filter the bus refuses stays in its field so it can be mended, and the text under the
        /// tree says what goes on being recorded. A filter set elsewhere afterwards shows in the field.
        /// </summary>
        [AvaloniaTest]
        public void ARefusedFilter_StaysInTheField()
        {
            (EmulationEngine engine, SystemBus _) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                window.TickNow();
                Assert.That(window.SetBusTreeFilter(0, "kind:write"), Is.Empty);

                string refused = window.SetBusTreeFilter(0, "kind:wrte addr:400");
                window.TickNow();
                Assert.That(refused, Does.EndWith("Not changed: it goes on recording only kind:write."));
                Assert.That(window.BusTreeFilterField(0), Is.EqualTo("kind:wrte addr:400"), "what was typed is still there");

                IBusTraceSource memory = engine.CurrentMachine!.DebugBuses.Buses[0].Trace!;
                Assert.That(memory.TrySetFilter("kind:read", out string error), Is.True, error);   // as bus.filter would
                window.TickNow();
                Assert.That(window.BusTreeFilterField(0), Is.EqualTo("kind:read"));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// The Timeline's rows can be read in the light and the dark theme: 4.5 to 1 against the list,
        /// the WCAG 2.1 AA limit for text. They were in the bus's own colour, 4.22 and 3.77 to 1.
        /// </summary>
        [AvaloniaTest]
        public void TheTimelineRows_CanBeRead_InBothThemes()
        {
            AssertTimelineReadable(BuiltInThemes.Light);
            AssertTimelineReadable(BuiltInThemes.Dark);
        }

        private static void AssertTimelineReadable(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            RecordingBus recording = new RecordingBus();
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new RecordingBusMachine(new SystemBus(), recording));
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                recording.SetTracing(true);
                recording.Recorder.Add(10, 0x3F8, 0x41, BusActivityKind.IoWrite, 1);
                recording.Recorder.AddMarker(engine.CurrentMachine!.DebugBuses.Order.Next(), 20, "a mark");
                window.ShowTimelineNow();
                window.UpdateLayout();
                Color ground = ColourOf(ThemeBrushes.PanelBackground);
                int seen = 0;
                List<TextBlock> texts = PartsOf<TextBlock>(window);
                for (int i = 0; i < texts.Count; i++)
                {
                    if (texts[i].Text == null || !texts[i].Text!.StartsWith('#')) continue;
                    seen++;
                    Assert.That(UiContrast.Of(ColourOf(texts[i].Foreground), ground), Is.GreaterThanOrEqualTo(4.5), theme.DisplayName + ": " + texts[i].Text);
                }
                Assert.That(seen, Is.EqualTo(2), "both rows are on the screen");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// The names of the kinds can be read in the light and the dark theme: 4.5 to 1 against the
        /// window, the WCAG 2.1 AA limit for text. "control" was cyan on white, 1.62 to 1.
        /// </summary>
        [AvaloniaTest]
        public void TheKindNames_CanBeRead_InBothThemes()
        {
            AssertKindNamesReadable(BuiltInThemes.Light);
            AssertKindNamesReadable(BuiltInThemes.Dark);
        }

        private static void AssertKindNamesReadable(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            (EmulationEngine engine, SystemBus _) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                window.SelectSource(1);
                window.UpdateLayout();
                Color ground = ColourOf(window.Background);
                int seen = 0;
                List<TextBlock> texts = PartsOf<TextBlock>(window);
                for (int i = 0; i < texts.Count; i++)
                {
                    if (texts[i].Text != "control") continue;
                    seen++;
                    double contrast = UiContrast.Of(ColourOf(texts[i].Foreground), ground);
                    Assert.That(contrast, Is.GreaterThanOrEqualTo(4.5), theme.DisplayName + ": 'control' in " + ColourOf(texts[i].Foreground));
                }
                Assert.That(seen, Is.EqualTo(2), "the check box and the legend");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// At its smallest size, 760 by 480, the window shows every control of the top bar and the
        /// whole status text.
        /// </summary>
        [AvaloniaTest]
        public void AtItsSmallestSize_TheTopBarAndItsText_AreInsideTheWindow()
        {
            (EmulationEngine engine, SystemBus _) = EngineWithBuses();
            BusActivityWindow window = new BusActivityWindow(engine) { Width = 760, Height = 480 };
            try
            {
                window.Show();
                window.TickNow();
                window.UpdateLayout();

                List<CheckBox> boxes = PartsOf<CheckBox>(window);
                Assert.That(boxes.Count, Is.GreaterThan(4));
                for (int i = 0; i < boxes.Count; i++)
                {
                    AssertInside(window, boxes[i]);
                }
                List<TextBlock> texts = PartsOf<TextBlock>(window);
                TextBlock? status = null;
                for (int i = 0; i < texts.Count && status == null; i++)
                {
                    if (texts[i].Text == "Watching Memory") status = texts[i];
                }
                Assert.That(status, Is.Not.Null, "the top bar says which bus is watched");
                AssertInside(window, status!);
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        // Every control of one type the window holds.
        private static List<T> PartsOf<T>(BusActivityWindow window) where T : Control
        {
            List<T> parts = new List<T>();
            using (IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator())
            {
                while (all.MoveNext())
                {
                    if (all.Current is T part) parts.Add(part);
                }
            }
            return parts;
        }

        private static void AssertInside(BusActivityWindow window, Control part)
        {
            Point? corner = part.TranslatePoint(new Point(part.Bounds.Width, part.Bounds.Height), window);
            Assert.That(corner, Is.Not.Null);
            string what = part is TextBlock text ? "'" + text.Text + "'" : "a check box";
            Assert.That(corner!.Value.X, Is.LessThanOrEqualTo(window.Width), what + " ends inside the window");
        }

        [AvaloniaTest]
        public void TheWindowBackgroundFollowsTheTheme()
        {
            Color dark = BackgroundUnder(BuiltInThemes.Dark);
            Color light = BackgroundUnder(BuiltInThemes.Light);
            Assert.That(dark, Is.Not.EqualTo(light));
        }

        private static Color BackgroundUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            EmulationEngine engine = new EmulationEngine();
            BusActivityWindow window = new BusActivityWindow(engine);
            try
            {
                Layout(window);
                ISolidColorBrush? brush = window.Background as ISolidColorBrush;
                Assert.That(brush, Is.Not.Null);
                return brush!.Color;
            }
            finally
            {
                window.Close();
            }
        }
    }
}
