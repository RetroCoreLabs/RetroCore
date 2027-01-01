//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;
using RetroCore.Buses.IEC.Tests;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;

    /// <summary>
    /// The page of one bus in the Bus Activity window against an IEC bus with real traffic on it: a computer and
    /// a drive that talk line change by line change.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class BusPageTests
    {
        private readonly List<string> _commands = new List<string>();
        private string _answer = "done";
        private bool _works = true;
        private IecMachine _machine = null!;
        private EmulationEngine _engine = null!;
        private IecTraffic _traffic = null!;
        private IBusTraceSource _trace = null!;
        private BusActivityWindow _window = null!;
        private BusPage _page = null!;

        /// <summary>A machine with an IEC bus.</summary>
        [SetUp]
        public void SetUp()
        {
            _commands.Clear();
            _answer = "done";
            _works = true;
            _machine = new IecMachine();
            _engine = new EmulationEngine();
            _engine.AttachMachine(_machine);
            _traffic = new IecTraffic(_machine.Iec, 8);
            _trace = _machine.DebugBuses.Buses[_machine.DebugBuses.Buses.Count - 1].Trace!;
        }

        /// <summary>Closes the window.</summary>
        [TearDown]
        public void TearDown()
        {
            _window?.Close();
            _engine.DetachMachine();
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
        }

        /// <summary>A LOAD is one line, one sentence above it, and has its steps, bytes, records and lines.</summary>
        [AvaloniaTest]
        public void ALoad_IsToldInWords_WithItsStepsBytesRecordsAndLines()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            Refresh();
            Assert.That(_page.Area.Story.Count, Is.EqualTo(1));
            Assert.That(_page.Area.Story.LineAt(0).Text, Is.EqualTo("LOAD \"GAME\" from drive 8"));
            Assert.That(_page.NowText, Is.EqualTo("LOAD \"GAME\" from drive 8"));
            Assert.That(_page.NowMoreText, Does.StartWith("4 bytes"));
            Assert.That(_page.Area.IsDetailOpen, Is.False, "nothing is chosen");

            _page.Area.Story.Choose(0);
            Refresh();
            BusDetailPanel detail = _page.Area.Detail;
            Assert.That(_page.Area.IsDetailOpen, Is.True);
            Assert.That(detail.Title, Is.EqualTo("LOAD \"GAME\" from drive 8"));
            Assert.That(string.Join("|", detail.StepTexts), Does.Contain("sends 4 bytes"));
            detail.Part = BusDetailPart.Lines;
            Refresh();
            BusLinePicture picture = detail.LinesPanel.Picture!;
            Assert.That(picture.Spans, Is.Not.Empty);
            Assert.That(picture.Bytes[0].Name, Is.EqualTo("LISTEN 8"));
            detail.Part = BusDetailPart.Bytes;
            Refresh();
            Assert.That(string.Join("|", detail.BytesPanel.Lines), Does.Contain("4 bytes from the device:").And.Contain("01 08 41 42"));
            detail.BytesPanel.ShowCommands = true;
            Refresh();
            Assert.That(string.Join("|", detail.BytesPanel.Lines), Does.Contain("28  LISTEN 8").And.Contain("5F  UNTALK"));
            detail.Part = BusDetailPart.Records;
            Refresh();
            Assert.That(detail.RecordTexts[0], Does.Contain("LISTEN device 8"));
        }

        /// <summary>The newest line stays at the top while lines come, and while the last one grows.</summary>
        [AvaloniaTest]
        public void TheNewest_StaysAtTheTop()
        {
            Open(true);
            for (int i = 1; i <= 40; i++)
            {
                _traffic.Load("FILE" + i.ToString(CultureInfo.InvariantCulture), new byte[] { 1 });
                Refresh();
                Assert.That(_page.Area.Story.Place, Is.Zero);
                Assert.That(_page.Area.Story.LineAt(0).Text, Does.Contain("FILE" + i.ToString(CultureInfo.InvariantCulture) + "\""));
            }
            Assert.That(_page.Area.Story.Newer, Is.Zero);
        }

        /// <summary>
        /// Somebody who reads further down keeps the place and the chosen line while new transfers come: they wait
        /// behind "2 newer" until asked for.
        /// </summary>
        [AvaloniaTest]
        public void WhoReadsFurtherDown_KeepsThePlaceAndTheChoice()
        {
            Open(true);
            for (int i = 0; i < 60; i++) _traffic.Load("F" + i.ToString(CultureInfo.InvariantCulture), new byte[] { 1 });
            Refresh();
            BusLineList story = _page.Area.Story;
            story.Choose(45);
            Refresh();
            double place = story.Place;
            string chosen = story.ChosenLine!.ToString();
            Assert.That(place, Is.GreaterThan(100), "it is out of sight of the top");

            _traffic.Load("NEW1", new byte[] { 1 });
            _traffic.Load("NEW2", new byte[] { 1 });
            Refresh();
            Refresh();
            Assert.That(story.Place, Is.EqualTo(place));
            Assert.That(story.ChosenLine!.ToString(), Is.EqualTo(chosen));
            Assert.That(story.Newer, Is.EqualTo(2));
            Assert.That(story.Count, Is.EqualTo(60));
            Assert.That(_page.Area.Detail.Title, Does.Contain("F14"));

            BusWindowParts.Click(_window, "2 newer");
            Refresh();
            Assert.That(story.Place, Is.Zero);
            Assert.That(story.Count, Is.EqualTo(62));
            Assert.That(story.LineAt(0).Text, Does.Contain("NEW2"));
            Assert.That(_page.Area.Detail.Title, Does.Contain("F14"), "what was chosen is still open");
        }

        /// <summary>A transfer far down the list that is chosen elsewhere is brought into sight, also when its details take part of the height.</summary>
        [AvaloniaTest]
        public void ATransferChosenElsewhere_IsInSight([Values(1200, 800)] double width)
        {
            Open(true);
            _window.Width = width;
            for (int i = 0; i < 60; i++) _traffic.Load("F" + i.ToString(CultureInfo.InvariantCulture), new byte[] { 1 });
            Refresh();
            _page.Area.Choose("iec", 30);
            Refresh();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            global::Avalonia.Controls.ListBox list = BusWindowParts.Of<global::Avalonia.Controls.ListBox>(_page.Area.Story)[0];
            global::Avalonia.Controls.Control? line = list.ContainerFromIndex(list.SelectedIndex);
            Assert.That(_page.Area.Story.ChosenLine!.Text, Does.Contain("F29\""));
            Assert.That(line, Is.Not.Null, "the line is drawn");
            double top = global::Avalonia.VisualExtensions.TranslatePoint(line!, default, list)!.Value.Y;
            Assert.That(top, Is.GreaterThanOrEqualTo(0));
            Assert.That(top + line!.Bounds.Height, Is.LessThanOrEqualTo(list.Bounds.Height));
        }

        /// <summary>A chosen transfer stays chosen while others come; "follow the newest" goes along with each.</summary>
        [AvaloniaTest]
        public void AChosenTransfer_StaysChosen_UnlessTheNewestIsFollowed()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("TWO", new byte[] { 2 });
            _page.Area.Choose("iec", 1);
            _traffic.Load("THREE", new byte[] { 3 });
            Refresh();
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(1));

            _page.Area.Choose("iec", 0);
            Refresh();
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(3));
            Assert.That(_window.IecStateText, Does.Contain("chosen: 3 (follows the newest)"));
            _traffic.Load("FOUR", new byte[] { 4 });
            Refresh();
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(4));
        }

        /// <summary>The device, what went wrong and the words in the line choose what is listed, and nothing fitting is said.</summary>
        [AvaloniaTest]
        public void TheFilters_ShowWhatIsAskedFor()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("NONE", new byte[0]);
            _machine.Iec.NoteShortcut(IecShortcut.Load, 9, "NINE", 14, string.Empty);
            Refresh();
            Assert.That(Ids(), Is.EqualTo("3 2 1"));
            _window.SetFilter(new BusTransferFilter(8, BusTransferFilter.Every, false), string.Empty);
            Refresh();
            Assert.That(Ids(), Is.EqualTo("2 1"));
            _window.SetFilter(new BusTransferFilter(BusTransferFilter.Every, BusTransferFilter.Every, true), string.Empty);
            Refresh();
            Assert.That(Ids(), Is.EqualTo("2"));
            _window.SetFilter(new BusTransferFilter(9, 5, false), string.Empty);
            Refresh();
            Assert.That(Ids(), Is.Empty);
            Assert.That(_page.Area.Story.EmptyText, Is.Not.Empty.And.Not.Contain("Nothing has gone"));
            _window.SetFilter(BusTransferFilter.None, "nine");
            Refresh();
            Assert.That(Ids(), Is.EqualTo("3"));
            _window.SetFilter(BusTransferFilter.None, string.Empty);
            Refresh();
            Assert.That(Ids(), Is.EqualTo("3 2 1"));
        }

        /// <summary>A LOAD that failed is red in the list, its cause stands in the detail, and F8 finds it.</summary>
        [AvaloniaTest]
        public void WhatWentWrong_StandsOut_AndIsFound()
        {
            Open(true);
            _traffic.Load("NONE", new byte[0]);
            _traffic.Load("ONE", new byte[] { 1 });
            Refresh();
            Assert.That(_page.Area.Story.LineAt(0).Kind, Is.EqualTo(BusListLineKind.Plain));
            Assert.That(_page.Area.Story.LineAt(1).Kind, Is.EqualTo(BusListLineKind.Problem));
            Assert.That(_window.StatusText, Is.EqualTo("Recording, 2 transfers, 1 problem"));
            _window.KeyPress(Key.F8, RawInputModifiers.None, PhysicalKey.F8, null);
            Refresh();
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(1));
            Assert.That(_page.Area.Detail.CauseText, Does.Contain("file not found"));
            _window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Refresh();
            Assert.That(_page.Area.IsDetailOpen, Is.False);
        }

        /// <summary>The drawing names the drive and its disk, shows the newest bytes, and a click shows one device alone.</summary>
        [AvaloniaTest]
        public void TheDrawing_ShowsWhatIsOnTheBus()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            Refresh();
            Assert.That(_page.Drawing.Texts[1], Does.StartWith("Drive 8: Commodore 1541"));
            Assert.That(_page.Drawing.BytesText, Is.EqualTo("01084142"));

            List<global::Avalonia.Controls.Button> cards = BusWindowParts.Of<global::Avalonia.Controls.Button>(_page.Drawing);
            cards[1].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Refresh();
            Assert.That(_page.Area.Filter.Device, Is.EqualTo(8));
            cards[1].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Refresh();
            Assert.That(_page.Area.Filter.Device, Is.EqualTo(BusTransferFilter.Every));
        }

        /// <summary>
        /// The time line shows the whole recording; zoomed to one transfer it stays there while others come, and
        /// "Now" goes along again. A click on a box opens that transfer.
        /// </summary>
        [AvaloniaTest]
        public void TheTimeLine_ZoomsStaysAndOpensATransfer()
        {
            Open(true);
            for (int i = 0; i < 5; i++) _traffic.Load("F" + i.ToString(CultureInfo.InvariantCulture), new byte[] { 1, 2, 3 });
            Refresh();
            BusTimeLine time = _page.TimeLine;
            Assert.That(time.ShowsWhole, Is.True);
            Assert.That(time.LaneCount, Is.EqualTo(1));

            Point place = global::Avalonia.VisualExtensions.TranslatePoint(time, time.PlaceOf(3), _window)!.Value;
            _window.MouseDown(place, MouseButton.Left);
            _window.MouseUp(place, MouseButton.Left);
            Refresh();
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(3));

            BusWindowParts.Click(_window, "Transfer");
            string view = time.ViewText;
            Assert.That(time.IsLive, Is.False);
            _traffic.Load("LATER", new byte[] { 1 });
            Refresh();
            Assert.That(time.ViewText, Is.EqualTo(view), "it does not run away");
            BusWindowParts.Click(_window, "Now");
            Assert.That(time.IsLive, Is.True);
            Refresh();
            Assert.That(time.ViewText, Is.Not.EqualTo(view));
            BusWindowParts.Click(_window, "Whole");
            Assert.That(time.ShowsWhole, Is.True);
        }

        /// <summary>Frozen, the page stands still and the recording goes on; afterwards all of it is there.</summary>
        [AvaloniaTest]
        public void Frozen_ThePageStandsStill_AndTheRecordingGoesOn()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            Refresh();
            _window.IsFrozen = true;
            _traffic.Load("TWO", new byte[] { 2 });
            Refresh();
            Assert.That(_page.Area.Story.Count, Is.EqualTo(1));
            Assert.That(_page.NowText, Does.Contain("ONE"));
            Assert.That(((IBusTransferSource)_trace).Transfers, Has.Count.EqualTo(2));
            _window.IsFrozen = false;
            Refresh();
            Assert.That(_page.Area.Story.Count, Is.EqualTo(2));
            Assert.That(_page.NowText, Does.Contain("TWO"));
        }

        /// <summary>A file that skipped the bus has no lines, and the page says why.</summary>
        [AvaloniaTest]
        public void AShortcut_SaysWhyThereAreNoLines()
        {
            Open(true);
            _machine.Iec.NoteShortcut(IecShortcut.Load, 8, "GAME", 6002, string.Empty);
            _page.Area.Detail.Part = BusDetailPart.Lines;
            _page.Area.Choose("iec", 1);
            Refresh();
            Assert.That(_page.Area.Detail.LinesPanel.Picture, Is.Null);
            Assert.That(_page.Area.Detail.LinesPanel.Note, Does.StartWith("No line change of this transfer is kept. It went this way: shortcut"));
        }

        /// <summary>Lines whose every change was dropped from the full store are not drawn as if they had been quiet.</summary>
        [AvaloniaTest]
        public void LinesThatAreGone_AreNotDrawnAsQuiet()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("BIG", new byte[6000]);
            Assert.That(_trace.LineRecorder!.Get(0).Number, Is.GreaterThan(((IBusTransferSource)_trace).Transfers[0].LastRecord), "the store ran over");
            _page.Area.Detail.Part = BusDetailPart.Lines;
            _page.Area.Choose("iec", 1);
            Refresh();
            Assert.That(_page.Area.Detail.LinesPanel.Picture, Is.Null);
            Assert.That(_page.Area.Detail.LinesPanel.Note, Is.EqualTo("The line changes of this transfer are gone: the store was full and the oldest were dropped."));
        }

        /// <summary>The buttons run the commands of the same meaning, and an error stands in the red strip.</summary>
        [AvaloniaTest]
        public void TheButtons_RunCommands_AndAnErrorStandsOut()
        {
            Open(false);
            Assert.That(_page.Area.Story.EmptyText, Is.EqualTo("Recording is off. Press Record, and what goes over the bus shows here."));
            Assert.That(_page.NowText, Is.EqualTo("Recording is off"));
            BusWindowParts.Click(_window, "Record");
            Assert.That(_commands, Is.EqualTo(new[] { "bus.trace on iec --mode newest" }));

            _trace.SetTracing(true);
            Refresh();
            _works = false;
            _answer = "bus.trace: it did not work.";
            BusWindowParts.Click(_window, "Recording");
            Assert.That(_commands[1], Is.EqualTo("bus.trace off iec"));
            Assert.That(_window.ErrorText, Is.EqualTo("bus.trace: it did not work."));
            Assert.That(_window.StateText, Does.Contain("ERROR: bus.trace: it did not work."));

            _works = true;
            BusWindowParts.Click(_window, "Clear");
            Assert.That(_commands, Has.Count.EqualTo(2), "it asks first");
            Dialogs.Open[0].Press("Clear");
            Dispatcher.UIThread.RunJobs();
            Assert.That(_commands[2], Is.EqualTo("bus.clear iec"));
            Assert.That(_window.ErrorText, Is.Empty, "the error is over");
        }

        /// <summary>A machine stopped by a bus event says why, shows what went over the bus, and Go on lets it run.</summary>
        [AvaloniaTest]
        public void AStoppedMachine_SaysWhy()
        {
            Open(true);
            Assert.That(_machine.DebugBuses.Stops.TryAdd(_machine, _machine.DebugBuses.Buses[_machine.DebugBuses.Buses.Count - 1], "command:open", out _, out string error), Is.True, error);
            _traffic.Command(0x28, 0xF0);
            Refresh();
            Assert.That(_window.StoppedText, Does.StartWith("The machine stands still: Bus event on iec (command:open): "));
            _window.SelectBus("memory");
            BusWindowParts.Click(_window, "Show the newest transfer");
            Refresh();
            Assert.That(_window.SelectedId, Is.EqualTo("iec"));
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(1));
            BusWindowParts.Click(_window, "Go on");
            Assert.That(_commands, Is.EqualTo(new[] { "machine.run" }));
        }

        /// <summary>What was recorded and then cleared is gone from the page too, also while a transfer is open.</summary>
        [AvaloniaTest]
        public void AfterClear_ThePageIsEmpty()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _page.Area.Choose("iec", 1);
            Refresh();
            _trace.Recorder.Clear();
            Refresh();
            Assert.That(_page.Area.Story.Count, Is.Zero);
            Assert.That(_page.Area.Detail.TransferId, Is.Zero);
            Assert.That(_page.NowText, Is.EqualTo("Nothing has gone over the bus yet"));
        }

        /// <summary>Looking at every part of the page while the bus works leaves the recording and the lines alone.</summary>
        [AvaloniaTest]
        public void Looking_ChangesNothing()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 1, 2, 3 });
            int kept = _trace.Recorder.Count;
            int lines = _trace.LineRecorder!.Count;
            long last = _machine.DebugBuses.Order.Last;
            _page.Area.Choose("iec", 1);
            for (int i = 0; i < 4; i++)
            {
                _page.Area.Detail.Part = (BusDetailPart)i;
                _page.Area.ShowRecords = i > 1;
                _page.Zoom(i > 1);
                Refresh();
            }
            Assert.That(_trace.Recorder.Count, Is.EqualTo(kept));
            Assert.That(_trace.LineRecorder!.Count, Is.EqualTo(lines));
            Assert.That(_machine.DebugBuses.Order.Last, Is.EqualTo(last));
            Assert.That(_trace.IsTracing, Is.True);
            Assert.That(_commands, Is.Empty);
        }

        /// <summary>In a narrow window the names of the colours are not drawn over the text beside them.</summary>
        /// <param name="width">The width of the window.</param>
        [AvaloniaTest]
        public void TheNamesOfTheColours_AreNotDrawnOverTheTextBesideThem([Values(1200, 800, 640)] double width)
        {
            Open(true);
            _window.Width = width;
            // Enough line changes for the drawing to come in parts, so the text "changes 1 to ..." is there.
            _traffic.Load("LONG", new byte[200]);
            Refresh();
            _page.Area.Story.Choose(0);
            Refresh();
            BusDetailPanel detail = _page.Area.Detail;
            detail.Part = BusDetailPart.Lines;
            Refresh();
            BusLinesPanel lines = detail.LinesPanel;
            Assert.That(lines.PartText.IsVisible, Is.True, "the drawing comes in parts");
            Assert.That(lines.Legend.Children.Count, Is.GreaterThanOrEqualTo(3));

            double left = lines.PartText.TranslatePoint(new Point(0, 0), lines)!.Value.X;
            for (int i = 0; i < lines.Legend.Children.Count; i++)
            {
                global::Avalonia.Controls.Control name = lines.Legend.Children[i];
                double right = name.TranslatePoint(new Point(name.Bounds.Width, 0), lines)!.Value.X;
                Assert.That(right, Is.LessThanOrEqualTo(left + 0.5), "name " + i + " ends before the text at its right");
            }
        }

        /// <summary>What ui.iec.* asks is done on this page.</summary>
        [AvaloniaTest]
        public void TheIecCommands_ActOnThisPage()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("TWO", new byte[] { 2 });
            _window.Carry(RetroCore.Hosting.Machines.Shell.IecBusAction.Choose, 1);
            _window.Carry(RetroCore.Hosting.Machines.Shell.IecBusAction.ShowCommands, 0);
            Refresh();
            Assert.That(_window.IecStateText, Does.StartWith("open, Recording, 2 transfers, 0 problems, story, 2 lines, chosen: 1, detail: bytes, device: all, channel: all, bytes: commands"));
            _window.Carry(RetroCore.Hosting.Machines.Shell.BusActivityAction.Detail, "lines");
            _window.Carry(RetroCore.Hosting.Machines.Shell.BusActivityAction.Transfer, "2");
            Refresh();
            Assert.That(_page.Area.Detail.LinesPanel.Picture, Is.Not.Null);
            Assert.That(_page.Area.Detail.TransferId, Is.EqualTo(2));
            double wide = _page.Area.Detail.LinesPanel.View.WholeWidth;
            _window.Carry(RetroCore.Hosting.Machines.Shell.IecBusAction.ZoomIn, 0);
            Assert.That(_page.Area.Detail.LinesPanel.View.WholeWidth, Is.GreaterThan(wide));
        }

        /// <summary>Every text can be read, in both themes, also after a switch while the window is open.</summary>
        [AvaloniaTest]
        public void EveryText_CanBeRead_InBothThemes()
        {
            Open(true);
            _traffic.Load("NONE", new byte[0]);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            _works = false;
            BusWindowParts.Click(_window, "Mark\u2026");
            _window.Do("x");
            for (int t = 0; t < 2; t++)
            {
                ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                for (int i = 1; i <= 2; i++)
                {
                    _page.Area.Choose("iec", i);
                    for (int part = 0; part < 4; part++)
                    {
                        _page.Area.Detail.Part = (BusDetailPart)part;
                        Refresh();
                        BusWindowParts.AssertReadable(_window, (t == 0 ? "dark " : "light ") + i + " " + (BusDetailPart)part, 30);
                    }
                }
            }
        }

        /// <summary>At its smallest size nothing runs out of the window, with the details open and closed.</summary>
        [AvaloniaTest]
        public void AtItsSmallest_NothingIsCutOff()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            _traffic.Load("NONE", new byte[0]);
            _window.Width = _window.MinWidth;
            _window.Height = _window.MinHeight;
            Refresh();
            Assert.That(_page.Folded, Is.True, "the story needs the room");
            BusWindowParts.AssertInside(_window, "story", 12);
            Assert.That(_page.Area.Story.Bounds.Height, Is.GreaterThanOrEqualTo(100), "the story has room");
            _page.Area.Choose("iec", 1);
            for (int part = 0; part < 4; part++)
            {
                _page.Area.Detail.Part = (BusDetailPart)part;
                Refresh();
                BusWindowParts.AssertInside(_window, ((BusDetailPart)part).ToString(), 12);
            }
        }

        /// <summary>Many devices in a low window are one line high each, so the story keeps its room.</summary>
        [AvaloniaTest]
        public void ManyDevicesInALowWindow_LeaveRoomForTheStory()
        {
            List<BusMemberCard> cards = new List<BusMemberCard> { new BusMemberCard(-1, BusMemberKind.Computer, "Computer") };
            for (int i = 1; i <= 7; i++) cards.Add(new BusMemberCard(i, BusMemberKind.Card, "Slot " + i.ToString(CultureInfo.InvariantCulture)));
            BusDrawing drawing = new BusDrawing(new BusMemberColours());
            drawing.Show(BusKind.Isa, cards, new List<BusLineState>(), -1);
            drawing.Measure(new Size(750, double.PositiveInfinity));
            double high = drawing.DesiredSize.Height;
            drawing.IsLow = true;
            drawing.Measure(new Size(750, double.PositiveInfinity));
            Assert.That(high, Is.EqualTo(252), "three rows of 64 with 8 between, below the cable");
            Assert.That(drawing.DesiredSize.Height, Is.EqualTo(144), "three rows of 28");

            drawing.Show(BusKind.Isa, cards.GetRange(0, 3), new List<BusLineState>(), -1);
            drawing.Measure(new Size(750, double.PositiveInfinity));
            Assert.That(drawing.DesiredSize.Height, Is.EqualTo(108), "one row keeps its height");
        }

        private void Open(bool tracing)
        {
            _trace.SetTracing(tracing);
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            _window.SelectIec();
            _page = (BusPage)_window.Page!;
            Refresh();
        }

        private void Refresh() => BusWindowParts.Refresh(_window);

        private string Ids()
        {
            string ids = string.Empty;
            for (int i = 0; i < _page.Area.Story.Count; i++) ids += (i > 0 ? " " : string.Empty) + _page.Area.Story.LineAt(i).Id.ToString(CultureInfo.InvariantCulture);
            return ids;
        }

        private bool Run(string commandLine, out string answer)
        {
            _commands.Add(commandLine);
            answer = _answer;
            return _works;
        }

        // A clock that counts on, so the changes lie apart in the picture.
        private sealed class IecMachine : StubMachine, IIecBusMachine
        {
            public readonly IECBus Iec = new IECBus();
            private ulong _now;

            public IecMachine()
                : base(new SystemBus())
            {
                DebugBuses.Clock = () => _now += 20;
                DebugBuses.Register("IEC", BusKind.Iec, Iec);
            }

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds { get; } = new[]
            {
                new IecDeviceKindInfo("1541", "Commodore 1541", IecDeviceCategory.Drive, 8, 11, new[] { ".d64" }, false),
            };

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices { get; } = new[] { new IecDeviceSlotInfo(8, "1541", "Commodore 1541") };

            public bool AttachIecDevice(int deviceNumber, string kindId) => false;

            public bool DetachIecDevice(int deviceNumber) => false;
        }
    }
}
