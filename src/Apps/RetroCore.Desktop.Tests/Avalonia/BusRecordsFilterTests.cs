//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.IEC;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;

    /// <summary>
    /// The filter row above the records in the Bus Activity window: what is shown, what is hidden, the choices a
    /// right-click offers and the saved filters. Saved filters go to a file of the test's own.
    /// </summary>
    [TestFixture]
    public class BusRecordsFilterTests
    {
        private readonly List<string> _commands = new List<string>();
        private SystemBus _bus = null!;
        private StubMachine _machine = null!;
        private IECBus _iec = null!;
        private IecController _computer = null!;
        private IBusTraceSource _memory = null!;
        private EmulationEngine _engine = null!;
        private BusActivityWindow _window = null!;
        private string _folder = null!;

        /// <summary>
        /// A machine with memory and an IEC bus that recorded, in this order: LOAD "A" from device 8, ATN pulled low
        /// (a line change), LOAD "B" from device 9.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _commands.Clear();
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-busfilter-" + Path.GetRandomFileName());
            _bus = new SystemBus();
            _bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            _machine = new StubMachine(_bus);
            _iec = new IECBus();
            _computer = new IecController();
            _iec.AddDevice(_computer);
            _machine.DebugBuses.Register("IEC", BusKind.Iec, _iec);
            _memory = _machine.DebugBuses.Buses[0].Trace!;
            _engine = new EmulationEngine();
            _engine.AttachMachine(_machine);
            _machine.DebugBuses.Buses[1].Trace!.SetTracing(true);
            _iec.NoteShortcut(IecShortcut.Load, 8, "A", 100, string.Empty);
            _computer.SetAtn(true);
            _iec.NoteShortcut(IecShortcut.Load, 9, "B", 100, string.Empty);
        }

        /// <summary>Closes the window and takes the test's folder away.</summary>
        [TearDown]
        public void TearDown()
        {
            _window?.Close();
            _engine.DetachMachine();
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// A term shows only what fits, a term with a minus sign hides, a clicked term joins the filter, and
        /// "show all" brings every record back. Nothing changes in what the bus recorded.
        /// </summary>
        [AvaloniaTest]
        public void TheFilterRow_ShowsOnly_AndHides()
        {
            BusStoryArea area = OpenRecords();
            Assert.That(area.Records.Texts, Has.Count.EqualTo(3), string.Join(" | ", area.Records.Texts));

            area.RecordsFilter.Text = "kind:fastload";
            BusWindowParts.Refresh(_window);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(2), string.Join(" | ", area.Records.Texts));
            Assert.That(area.Records.Texts, Has.All.Contain("LOAD"));

            area.RecordsFilter.Add("-device:9");
            BusWindowParts.Refresh(_window);
            Assert.That(area.RecordsFilter.Text, Is.EqualTo("kind:fastload -device:9"));
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1));
            Assert.That(area.Records.Texts[0], Does.Contain("LOAD \"A\""));
            Assert.That(_window.StateText, Does.Contain("records filter: kind:fastload -device:9"));

            area.RecordsFilter.Text = "-kind:fastload";
            BusWindowParts.Refresh(_window);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1));
            Assert.That(area.Records.Texts[0], Does.Contain("ATN"));

            area.RecordsFilter.Text = "device:30";
            BusWindowParts.Refresh(_window);
            Assert.That(area.Records.Texts, Is.Empty);
            Assert.That(area.Records.EmptyText, Does.Contain("fits the filter above"));

            Button showAll = ButtonOf(area, "Show all");
            showAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            BusWindowParts.Refresh(_window);
            Assert.That(area.RecordsFilter.Text, Is.Empty);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(3));
            Assert.That(_machine.DebugBuses.Buses[1].Trace!.FilterText, Is.Empty, "what is recorded was never touched");
            Assert.That(_commands, Is.Empty);
        }

        /// <summary>
        /// The "Add" menu offers every value of the bus's words, and a right-click on a record offers what that
        /// record holds; hiding one of them takes the record out of the list.
        /// </summary>
        [AvaloniaTest]
        public void TheMenus_OfferTheWordsOfTheBus_AndOfTheRecord()
        {
            BusStoryArea area = OpenRecords();

            Assert.That(area.RecordsFilter.AddChoices, Is.SupersetOf(new[] { "kind:lines", "kind:bytes", "kind:fastload", "line:atn", "dir:in", "command:listen" }));
            Assert.That(area.Records.Texts[0], Does.Contain("LOAD \"B\""), "the newest is first");
            Assert.That(area.TermsOfRecord(0), Is.EqualTo(new[] { "kind:fastload", "device:9" }));
            Assert.That(area.TermsOfRecord(1), Is.SupersetOf(new[] { "kind:lines", "line:atn" }));

            area.RecordsFilter.Add("-" + area.TermsOfRecord(1)[1]);
            BusWindowParts.Refresh(_window);
            Assert.That(area.RecordsFilter.Text, Is.EqualTo("-line:atn"));
            Assert.That(area.Records.Texts, Has.Count.EqualTo(2));
            Assert.That(area.Records.Texts, Has.All.Contain("LOAD"));
        }

        /// <summary>A filter the bus does not know shows everything, says why in the row and in the window's state.</summary>
        [AvaloniaTest]
        public void ARefusedFilter_ShowsEverything_AndSaysWhy()
        {
            BusStoryArea area = OpenRecords();

            area.RecordsFilter.Text = "port:3F8";
            BusWindowParts.Refresh(_window);

            Assert.That(area.Records.Texts, Has.Count.EqualTo(3));
            Assert.That(area.RecordsFilter.ErrorText, Does.Contain("has no 'port:'").And.Contain("kind:"));
            Assert.That(_window.StateText, Does.Contain("FILTER REFUSED: This bus has no 'port:'"));

            area.RecordsFilter.Text = "kind:lines";
            BusWindowParts.Refresh(_window);
            Assert.That(area.RecordsFilter.ErrorText, Is.Empty);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1));
        }

        /// <summary>
        /// A filter is saved under a name for the kind of bus, used again, and deleted; a name that is not one word
        /// is refused in the row.
        /// </summary>
        [AvaloniaTest]
        public void AFilter_IsSaved_UsedAgain_AndDeleted()
        {
            BusStoryArea area = OpenRecords();
            BusFilterBar row = area.RecordsFilter;
            row.Store = new BusFilterStore(Path.Combine(_folder, BusFilterStore.FileName));
            Assert.That(row.SavedNames(), Is.Empty);

            row.Text = "kind:fastload -device:9";
            row.AskName();
            Assert.That(row.IsNaming, Is.True);
            Assert.That(row.SaveAs("two words"), Is.False);
            Assert.That(row.ErrorText, Does.Contain("letters, digits"));
            Assert.That(row.SaveAs("loads"), Is.True);
            Assert.That(row.IsNaming, Is.False);
            Assert.That(row.ErrorText, Is.Empty);
            Assert.That(row.SavedNames(), Is.EqualTo(new[] { "loads" }));
            Assert.That(new BusFilterStore(row.Store.FilePath).TryGet("iec", "loads", out string kept), Is.True, "for the kind of bus, in the file");
            Assert.That(kept, Is.EqualTo("kind:fastload -device:9"));

            row.Text = string.Empty;
            Assert.That(row.UseSaved("loads"), Is.True);
            BusWindowParts.Refresh(_window);
            Assert.That(row.Text, Is.EqualTo("kind:fastload -device:9"));
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1));

            Assert.That(row.DeleteSaved("loads"), Is.True);
            Assert.That(row.SavedNames(), Is.Empty);
            Assert.That(row.UseSaved("loads"), Is.False);
            Assert.That(row.ErrorText, Does.Contain("No filter 'loads'"));
            Assert.That(row.Text, Is.EqualTo("kind:fastload -device:9"), "the filter in use stays");
        }

        /// <summary>"Record only this" makes the filter shown the filter of what the bus records, by the command.</summary>
        [AvaloniaTest]
        public void RecordOnlyThis_SetsTheRecordingFilter_ByTheCommand()
        {
            BusStoryArea area = OpenRecords();
            Button record = ButtonOf(area, "Record only this");
            Assert.That(record.IsEnabled, Is.False, "no filter yet");

            area.RecordsFilter.Text = "kind:fastload";
            BusWindowParts.Refresh(_window);
            record.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.That(_commands, Is.EqualTo(new[] { "bus.filter iec kind:fastload" }));
        }

        /// <summary>
        /// On the page of all buses the filter picks from every bus that knows its words; a filter that only hides
        /// leaves the other buses as they are.
        /// </summary>
        [AvaloniaTest]
        public void AllBuses_AreFilteredTogether()
        {
            Assert.That(_memory.TrySetFilter("kind:write", out string error), Is.True, error);
            _memory.SetTracing(true);
            _bus.WriteMemory(0x4000, 0x99);
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            _window.SelectBus(BusActivityWindow.AllKey);
            BusWindowParts.Refresh(_window);
            Assert.That(_window.SetRecordsFilter(string.Empty), Is.True);
            BusStoryArea area = _window.Page!.Lists!;
            Assert.That(area.ShowRecords, Is.True, "the page went to its records");
            Assert.That(area.Records.Texts, Has.Count.EqualTo(4), string.Join(" | ", area.Records.Texts));

            Assert.That(_window.SetRecordsFilter("-kind:fastload"), Is.True);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(2), string.Join(" | ", area.Records.Texts));
            Assert.That(area.Records.Texts[0], Does.Contain("memory").And.Contain("write 4000h"), "the memory has no fastload to hide");
            Assert.That(area.Records.Texts[1], Does.Contain("ATN"));

            Assert.That(_window.SetRecordsFilter("kind:fastload"), Is.True);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(2));
            Assert.That(area.Records.Texts, Has.All.Contain("LOAD"));

            Assert.That(_window.SetRecordsFilter("kind:write"), Is.True);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1), "only the memory knows kind:write");
            Assert.That(area.TermsOfRecord(0), Does.Contain("kind:write").And.Contain("addr:4000"));

            Assert.That(_window.SetRecordsFilter("nonsense:1"), Is.True);
            Assert.That(area.RecordsFilter.ErrorText, Does.Contain("has no 'nonsense:'"));
            Assert.That(area.Records.Texts, Has.Count.EqualTo(4), "a refused filter shows everything");
        }

        /// <summary>
        /// The page of the memory lists its records under the picture, with the filter row; it has no story, and
        /// says so when a story filter is asked for.
        /// </summary>
        [AvaloniaTest]
        public void TheMemoryPage_ListsItsRecords_ThroughTheFilter()
        {
            _memory.SetTracing(true);
            _bus.WriteMemory(0x4000, 0x99);
            _bus.ReadMemory(0x4000);
            _bus.ReadMemory(0x5000);
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            _window.SelectBus("memory");
            BusWindowParts.Refresh(_window);
            BusStoryArea area = _window.Page!.Lists!;
            Assert.That(area.IsRecordsOnly, Is.True);
            Assert.That(area.ShowRecords, Is.True);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(3), string.Join(" | ", area.Records.Texts));
            Assert.That(area.RecordsFilter.AddChoices, Does.Contain("kind:write").And.Contain("kind:read"));

            Assert.That(_window.SetRecordsFilter("kind:read -addr:5000"), Is.True);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(1), string.Join(" | ", area.Records.Texts));
            Assert.That(area.Records.Texts[0], Does.Contain("read").And.Contain("4000h = 99h"));
            Assert.That(area.TermsOfRecord(0), Does.Contain("kind:read").And.Contain("addr:4000"));
            Assert.That(_window.StateText, Does.Contain("records filter: kind:read -addr:5000"));

            ButtonOf(area, "Record only this").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(_commands, Is.EqualTo(new[] { "bus.filter memory kind:read -addr:5000" }));

            Assert.That(_window.SetStoryFilter("device:8"), Is.False);
            Assert.That(_window.ErrorText, Does.Contain("tells no transfers"));
            area.ShowRecords = false;
            Assert.That(area.ShowRecords, Is.True, "there is no story to go to");

            _window.Width = _window.MinWidth;
            _window.Height = _window.MinHeight;
            BusWindowParts.Refresh(_window);
            BusWindowParts.AssertInside(_window, "memory with records", 8);
            BusWindowParts.AssertReadable(_window, "memory with records", 15);
        }

        /// <summary>
        /// The story has a filter row of its own, in words that are the same on every bus: a term shows only the
        /// transfers that fit, a minus sign hides, a right-click offers what the transfer holds, and the filter
        /// can be saved. The records are not touched by it.
        /// </summary>
        [AvaloniaTest]
        public void TheStory_ShowsOnly_AndHides_Transfers()
        {
            _iec.NoteShortcut(IecShortcut.Load, 8, "GONE", 0, "62, FILE NOT FOUND,00,00");
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            _window.SelectBus("iec");
            BusWindowParts.Refresh(_window);
            BusStoryArea area = _window.Page!.Lists!;
            Assert.That(area.ShowRecords, Is.False);
            int all = area.Story.Texts.Count;
            Assert.That(all, Is.EqualTo(3), string.Join(" | ", area.Story.Texts));
            Assert.That(area.StoryFilter.AddChoices, Is.EqualTo(new[] { "result:ok", "result:failed", "result:note", "result:going" }));
            Assert.That(area.IsStoryFilterOpen, Is.False, "the row is not there until it is asked for");
            Assert.That(area.StoryFilter.IsVisible, Is.False);
            ButtonIn(area, "Filter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            BusWindowParts.Refresh(_window);
            Assert.That(area.StoryFilter.IsVisible, Is.True);
            ButtonIn(area, "Filter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            BusWindowParts.Refresh(_window);
            Assert.That(area.StoryFilter.IsVisible, Is.False);

            Assert.That(_window.SetStoryFilter("device:8"), Is.True);
            Assert.That(area.Story.Texts, Has.Count.EqualTo(2), string.Join(" | ", area.Story.Texts));
            Assert.That(area.Story.Texts, Has.None.Contain("\"B\""));
            Assert.That(_window.StateText, Does.Contain("story filter: device:8"));
            Assert.That(area.StoryFilter.IsVisible, Is.True, "a filter in use is never out of sight");

            area.StoryFilter.Add("-result:ok");
            BusWindowParts.Refresh(_window);
            Assert.That(area.StoryFilter.Text, Is.EqualTo("device:8 -result:ok"));
            Assert.That(area.Story.Texts, Has.Count.EqualTo(1));
            Assert.That(area.Story.Texts[0], Does.Contain("GONE"));
            Assert.That(area.TermsOfStoryLine(0), Does.Contain("device:8").And.Contain("result:failed"));

            Assert.That(_window.SetStoryFilter("text:\"not found\""), Is.True);
            Assert.That(area.Story.Texts, Has.Count.EqualTo(1));
            Assert.That(_window.SetStoryFilter("-text:gone"), Is.True);
            Assert.That(area.Story.Texts, Has.Count.EqualTo(2));

            Assert.That(_window.SetStoryFilter("kind:bytes"), Is.True);
            Assert.That(area.StoryFilter.ErrorText, Does.Contain("has no 'kind:'").And.Contain("device:"));
            Assert.That(_window.StateText, Does.Contain("STORY FILTER REFUSED"));
            Assert.That(area.Story.Texts, Has.Count.EqualTo(all), "a refused filter shows everything");

            area.StoryFilter.Store = new BusFilterStore(Path.Combine(_folder, BusFilterStore.FileName));
            area.StoryFilter.Text = "-result:ok";
            Assert.That(area.StoryFilter.SaveAs("problems"), Is.True);
            Assert.That(area.StoryFilter.SavedNames(), Is.EqualTo(new[] { "problems" }));
            Assert.That(area.RecordsFilter.SavedNames(), Is.Empty, "the filters of the records are kept apart");
            Assert.That(area.RecordsFilter.Text, Is.Empty);

            area.ShowRecords = true;
            BusWindowParts.Refresh(_window);
            Assert.That(area.Records.Texts, Has.Count.EqualTo(4), "the story filter leaves the records alone");
        }

        /// <summary>
        /// The filter row with a refusal in it can be read in both themes, and at the window's smallest size
        /// nothing of it runs out of the window.
        /// </summary>
        [AvaloniaTest]
        public void TheFilterRow_CanBeRead_AndFitsTheSmallestWindow()
        {
            BusStoryArea area = OpenRecords();
            area.RecordsFilter.Text = "port:3F8";
            area.RecordsFilter.AskName();
            for (int t = 0; t < 2; t++)
            {
                ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                BusWindowParts.Refresh(_window);
                BusWindowParts.AssertReadable(_window, "records with a filter " + t, 15);
            }
            _window.Width = _window.MinWidth;
            _window.Height = _window.MinHeight;
            BusWindowParts.Refresh(_window);
            BusWindowParts.AssertInside(_window, "records with a filter", 8);
        }

        private BusStoryArea OpenRecords()
        {
            _window = new BusActivityWindow(_engine, Run);
            _window.Show();
            _window.SelectBus("iec");
            BusWindowParts.Refresh(_window);
            BusStoryArea area = _window.Page!.Lists!;
            area.ShowRecords = true;
            BusWindowParts.Refresh(_window);
            return area;
        }

        private static Button ButtonOf(BusStoryArea area, string words) => ButtonIn(area.RecordsFilter, words);

        private static Button ButtonIn(Control part, string words)
        {
            List<Button> buttons = BusWindowParts.Of<Button>(part);
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].Content as string == words)
                {
                    return buttons[i];
                }
            }
            Assert.Fail("There is no button '" + words + "'.");
            return null!;
        }

        private bool Run(string commandLine, out string answer)
        {
            _commands.Add(commandLine);
            answer = "done";
            return true;
        }
    }
}
