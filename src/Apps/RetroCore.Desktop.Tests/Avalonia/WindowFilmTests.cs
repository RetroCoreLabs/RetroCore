//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;

using Dock.Model.Core;

using RetroCore.Abstractions.Chips;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Themes;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Makes the films of the Chip Inspector, the Bus Activity window and the debugger that the README and the tour show.
    /// </summary>
    /// <remarks>
    /// The windows are the program's own, over real, running machines. The run settings are <c>WindowFilms</c>, the folder
    /// for the films, and <c>BusMedia</c>, a folder with a COPY of a SunOS disk of a SPARCstation as <c>sun4m.img</c>; the
    /// machine writes to it. The finished films are in <c>docs/images/readme</c>.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class WindowFilmTests
    {
        private const string RootPrefix = "RetroCoreWindowFilms";
        private const int WindowHeight = 676;

        // The debugger's buttons and the signal lines of a bus need a window 1200 wide, so those two are drawn at four
        // fifths of their size. They are drawn so, not made smaller afterwards: the text stays sharp.
        private const double Small = 0.8;

        private delegate Task Scenes(RetroCoreHost host, string folder);

        // ── Chip Inspector ──

        /// <summary>The CIA of a Commodore 64, the PIA of a Dragon 32 and the VGA of a PC/AT.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes a film; needs the ROM files of the machines.")]
        public async Task ChipInspector()
        {
            WindowFilm film = new WindowFilm(WindowHeight);
            await Run("c64", typeof(RetroCore.Machines.C64.C64Machine), async (host, folder) =>
            {
                Command(host, "machine.start c64");
                await PumpFor(4000);
                ChipInspectorWindow window = await Inspect(host, "CIA");
                await film.Scene(window, "Chip Inspector", "Commodore 64: its chips, and the registers of a CIA", 3000);
                GoTo(window, "TALO", 0);
                await film.Scene(window, "Chip Inspector", "Timer A of the CIA counts while you look", 3600);
                GoTo(window, "CRA", 1);
                await film.Scene(window, "Chip Inspector", "Click a register: what each bit of it means", 3600);
                window.Close();
            });
            await Run("dragon32", typeof(RetroCore.Machines.Dragon.Dragon32Machine), async (host, folder) =>
            {
                Command(host, "machine.start dragon32");
                await PumpFor(4000);
                ChipInspectorWindow window = await Inspect(host, "6821");
                await film.Scene(window, "Chip Inspector", "Dragon 32: the MC6821 that reads its keyboard", 2600);
                GoTo(window, "ControlB", 1);
                await film.Scene(window, "Chip Inspector", "Dragon 32: one of its control registers, bit by bit", 3000);
                window.Close();
            });
            await Run("pcat486", typeof(RetroCore.Machines.PCAT.PcAt486Machine), async (host, folder) =>
            {
                Command(host, "machine.start pcat486");
                await PumpFor(12000);
                ChipInspectorWindow window = await Inspect(host, "VGA");
                await film.Scene(window, "Chip Inspector", "PC/AT: the VGA card, its video mode and its registers", 3000, 2);
                GoTo(window, "CrtcEndHorizontalRetrace", 1);
                await film.Scene(window, "Chip Inspector", "PC/AT: several values in one VGA register", 3000, 2);
                window.Close();
                film.Save(Path.Combine(folder, "chips.gif"));
            });
        }

        private static async Task<ChipInspectorWindow> Inspect(RetroCoreHost host, string chip)
        {
            ChipInspectorWindow window = new ChipInspectorWindow(host.Engine) { Width = WindowFilm.Width, Height = WindowHeight };
            window.Show();
            await Until(() => window.ListedChips.Count > 0, "the chips are listed");
            int found = -1;
            for (int i = 0; i < window.ListedChips.Count && found < 0; i++)
            {
                object listed = window.ListedChips[i];
                if (listed.GetType().Name.Contains(chip, StringComparison.OrdinalIgnoreCase)
                    || ChipRegisterInspection.DisplayName(listed).Contains(chip, StringComparison.OrdinalIgnoreCase)) found = i;
            }
            Assert.That(found, Is.GreaterThanOrEqualTo(0), "no chip named " + chip);
            window.SelectChip(found);
            await Until(() => window.Table.Rows.Length > 0 && window.Table.Rows[0].IsKnown, "the registers are read");
            return window;
        }

        // Puts a register at the top of the table, or some rows under it, with its bits open when that is asked.
        private static void GoTo(ChipInspectorWindow window, string register, int rowsAbove)
        {
            ChipRegisterRow[] rows = window.Table.Rows;
            int found = -1;
            for (int i = 0; i < rows.Length && found < 0; i++)
            {
                if (rows[i].Name == register) found = i;
            }
            if (found < 0)
            {
                string names = string.Empty;
                for (int i = 0; i < rows.Length; i++) names += " " + rows[i].Name;
                Assert.Fail("no register " + register + " among" + names);
            }
            if (rowsAbove > 0) window.ShowBits(found, true);
            window.UpdateLayout();
            ScrollViewer scroll = window.Table.Scroll;
            Point? place = rows[Math.Max(0, found - rowsAbove)].Root.TranslatePoint(new Point(0, 0), scroll);
            Assert.That(place, Is.Not.Null);
            scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + place!.Value.Y));
        }

        // ── Bus Activity ──

        /// <summary>A Commodore 64 loads from its drive, and a SPARCstation 5 reads its SCSI disk.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes a film; needs ROM files and the copy of a disk.")]
        public async Task BusActivity()
        {
            string sunDisk = Path.Combine(TestContext.Parameters.Get("BusMedia", TestContext.CurrentContext.WorkDirectory), "sun4m.img");
            Assert.That(File.Exists(sunDisk), Is.True, "no copy of a disk at " + sunDisk);
            WindowFilm film = new WindowFilm(WindowHeight);
            await Run("c64", typeof(RetroCore.Machines.C64.C64Machine), async (host, folder) =>
            {
                Command(host, "machine.start c64");
                await PumpFor(4000);
                string disk = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDataRoot(), "demo.d64");
                MakeDisk(disk);
                Command(host, "machine.mount drive \"" + disk + "\" --unit 0 --keep=false");
                Command(host, "machine.iec.mode bitlevel");
                Command(host, "bus.trace on iec");
                BusActivityWindow window = OpenBus(host, "iec", out BusPage page);
                await PumpFor(400);
                Command(host, "kb.queue LOAD\"NOTHING\",8\\r");
                await Until(() => page.Area.Story.Count > 0, "the LOAD is seen");
                await film.Scene(window, "Bus Activity", "Commodore 64: LOAD of a file that is not on the disk", 2600);
                // The KERNAL gives up without a word on the cable; the trace ends the LOAD a thousandth of a second after the drive stays silent.
                Command(host, "kb.queue LOAD\"DEMO\",8\\r");
                await Until(() => window.StatusText.Contains("1 problem", StringComparison.Ordinal), "the LOAD failed");
                page.Area.NextProblem();
                await PumpFor(400);
                await film.Scene(window, "Bus Activity", "Nothing came, and it tells you why: file not found", 3600);
                page.Area.CloseDetail();
                await Until(() => page.Area.Story.Count > 1 && page.Drawing.BytesText.Length > 0, "the second LOAD is seen");
                await PumpFor(600);
                await film.Scene(window, "Bus Activity", "A LOAD that works: see the bytes go over the cable", 4000);
                // The LOAD is too long for all its line changes to be kept. Those of a directory are.
                await Until(() => page.NowText.Length > 0 && !Running(page), "the LOAD ends");
                await PumpFor(500);
                Command(host, "kb.queue LOAD\"$\",8\\r");
                await Until(() => FindLine(page, "Directory") == 0 && !Running(page), "the directory is read");
                page.Area.Choose("iec", page.Area.Story.LineAt(0).Id);
                page.Area.Detail.Part = BusDetailPart.Lines;
                await PumpFor(600);
                await film.Scene(window, "Bus Activity", "The signals of a directory, and who pulls each line low", 3400, 2);
                window.Close();
            });
            await Run("sun4m-ss5", typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine), async (host, folder) =>
            {
                Command(host, "machine.create sun4m-ss5");
                Command(host, "machine.mount scsi0 \"" + sunDisk + "\" --unit 3 --type disk --keep=false");
                Command(host, "machine.speed full");
                Command(host, "machine.run");
                // A new machine's settings memory makes its PROM try the network; L1-A (F11 is L1) stops that.
                await MachineSeconds(host, 45);
                Command(host, "kb.keys F11 A");
                await MachineSeconds(host, 5);
                Command(host, "bus.trace on scsi --mode newest");
                BusActivityWindow window = OpenBus(host, "scsi", out BusPage page);
                Command(host, "kb.queue boot disk\\r");
                await Until(() => FindLine(page, "read") >= 0, "the disk is read", 300);
                await film.Scene(window, "Bus Activity", "SPARCstation 5: SunOS starts from its SCSI disk", 4000);
                page.Area.Choose("scsi", page.Area.Story.LineAt(FindLine(page, "read")).Id);
                page.Area.Detail.Part = BusDetailPart.Steps;
                await PumpFor(800);
                await film.Scene(window, "Bus Activity", "One read of the disk, step by step", 3600, 2);
                window.Close();
                film.Save(Path.Combine(folder, "bus.gif"));
            });
        }

        /// <summary>
        /// The filter of the Bus Activity window on a Commodore 64 that reads a directory and loads: the records
        /// shown through a filter, the menus that make one, the story without what went well, and the memory.
        /// Writes the film bus-filter.gif and the still pictures of the guide "Filtering the bus monitor".
        /// </summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes a film and pictures; needs the ROM files of the Commodore 64.")]
        public async Task BusFilter()
        {
            WindowFilm film = new WindowFilm(WindowHeight);
            await Run("c64", typeof(RetroCore.Machines.C64.C64Machine), async (host, folder) =>
            {
                string stills = Path.Combine(folder, "bus-filter");
                Directory.CreateDirectory(stills);
                Command(host, "machine.start c64");
                await PumpFor(4000);
                string disk = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDataRoot(), "demo.d64");
                MakeDisk(disk);
                Command(host, "machine.mount drive \"" + disk + "\" --unit 0 --keep=false");
                Command(host, "machine.iec.mode bitlevel");
                Command(host, "bus.trace on iec");
                BusActivityWindow window = OpenBus(host, "iec", out BusPage page);
                BusStoryArea area = page.Area;
                await PumpFor(400);
                Command(host, "kb.queue LOAD\"NOTHING\",8\r");
                await Until(() => window.StatusText.Contains("1 problem", StringComparison.Ordinal), "the LOAD failed");
                Command(host, "kb.queue LOAD\"$\",8\r");
                await Until(() => FindLine(page, "Directory") == 0 && !Running(page), "the directory is read");
                await PumpFor(500);

                // The records: everything, then through a filter.
                area.ShowRecords = true;
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "Records: every line change and every byte. Too much to read", 3000, 2);
                WindowFilm.Still(window, Path.Combine(stills, "records-all.png"));
                area.RecordsFilter.OpenAddMenu();
                await PumpFor(500);
                await film.Scene(window, "Bus filter", "Add: every word of this bus, to show only or to hide", 2600, 2);
                WindowFilm.Still(window, Path.Combine(stills, "add-menu.png"));
                area.RecordsFilter.CloseMenu();
                area.RecordsFilter.Add("kind:bytes");
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "kind:bytes shows only the bytes that went over the cable", 3200, 2);
                WindowFilm.Still(window, Path.Combine(stills, "records-bytes.png"));
                area.OpenRecordMenu(0);
                await PumpFor(500);
                await film.Scene(window, "Bus filter", "Right-click a record: show only, or hide, what it holds", 3000, 2);
                WindowFilm.Still(window, Path.Combine(stills, "right-click.png"));
                area.CloseLineMenu();
                area.RecordsFilter.Add("dir:in");
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "kind:bytes dir:in: only what the drive sent", 3000, 2);
                area.RecordsFilter.Text = "-kind:lines -command:listen,unlisten";
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "A minus sign hides: no line changes, no LISTEN and UNLISTEN", 3200, 2);
                WindowFilm.Still(window, Path.Combine(stills, "records-hide.png"));
                Assert.That(area.RecordsFilter.SaveAs("no-lines"), Is.True, area.RecordsFilter.ErrorText);
                area.RecordsFilter.OpenSavedMenu();
                await PumpFor(500);
                await film.Scene(window, "Bus filter", "Saved: keep a filter under a name, for every machine with this bus", 2800, 2);
                WindowFilm.Still(window, Path.Combine(stills, "saved-menu.png"));
                area.RecordsFilter.CloseMenu();
                area.RecordsFilter.Text = "port:3F8";
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "A word this bus does not have: it says which words there are", 3000, 2);
                WindowFilm.Still(window, Path.Combine(stills, "refused.png"));
                area.RecordsFilter.Text = string.Empty;

                // The story: one line for each piece of work.
                area.ShowRecords = false;
                Command(host, "kb.queue LOAD\"DEMO\",8\r");
                await Until(() => FindLine(page, "DEMO") == 0 && !Running(page), "the program is loaded", 120);
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "The story: one line for each LOAD. It has a filter too", 2800, 2);
                area.StoryFilter.Text = "-result:ok";
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "-result:ok hides what went well: the problem is left", 3200, 2);
                WindowFilm.Still(window, Path.Combine(stills, "story-problems.png"));
                area.StoryFilter.Text = string.Empty;

                // The memory: its records under the picture.
                Command(host, "bus.trace on memory --mode newest");
                Assert.That(window.SelectBus("memory"), Is.True, "a page for the memory");
                await PumpFor(1500);
                await film.Scene(window, "Bus filter", "The memory: every access, under the picture", 2600, 2);
                // The KERNAL counts its clock in the bytes A0 to A2 (hex) sixty times a second, so there is always something to see.
                Assert.That(window.SetRecordsFilter("kind:write addr:A0-A2"), Is.True);
                await Until(() => window.Page!.Lists!.Records.Count > 3, "writes to the clock are listed");
                await PumpFor(600);
                await film.Scene(window, "Bus filter", "kind:write addr:A0-A2: who writes to these three bytes, and what", 3400, 2);
                WindowFilm.Still(window, Path.Combine(stills, "memory.png"));
                Command(host, "bus.trace off memory");
                window.Close();
                film.Save(Path.Combine(folder, "bus-filter.gif"));
            });
        }

        private static BusActivityWindow OpenBus(RetroCoreHost host, string bus, out BusPage page)
        {
            BusActivityWindow window = new BusActivityWindow(host.Engine, host.TryRunCommand) { Width = WindowFilm.Width / Small, Height = WindowHeight / Small };
            window.Show();
            window.SetRenderScaling(Small);
            Assert.That(window.SelectBus(bus), Is.True, "a page for " + bus);
            page = (BusPage)window.Page!;
            return window;
        }

        private static bool Running(BusPage page) => page.Area.Story.LineAt(0).Took == "going on";

        private static int FindLine(BusPage page, string words)
        {
            for (int i = 0; i < page.Area.Story.Count; i++)
            {
                if (page.Area.Story.LineAt(i).Text.Contains(words, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        // A disk of our own with one program on it, long enough to be watched while it loads.
        private static void MakeDisk(string path)
        {
            byte[] bytes = new byte[174848];
            CbmDiskImage disk = new CbmDiskImage(bytes);
            Assert.That(disk.Format("RETROCORE", "RC"), Is.True);
            byte[] program = new byte[6200];
            for (int i = 0; i < program.Length; i++) program[i] = (byte)(i * 7 + (i >> 8));
            // It loads at 0801 (hex), where BASIC looks for lines after a LOAD: the two zeros say that there are none.
            program[0] = 0x01;
            program[1] = 0x08;
            program[2] = 0x00;
            program[3] = 0x00;
            Assert.That(disk.WriteFile("DEMO", program), Is.True);
            File.WriteAllBytes(path, bytes);
        }

        // ── Debugger ──

        private const string Text = "HELLO, RETROCORE";

        /// <summary>A program of our own in a Commodore 64 is stopped, stepped, watched and let go on.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Makes a film; needs the ROM files of the Commodore 64.")]
        public async Task DebuggerWindowOnAC64()
        {
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dock = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            ViewLocator views = new ViewLocator();
            ResourceInclude[] brushes = { Brushes("DebugSemanticBrushes"), Brushes("SuiteBrushes") };
            Application app = Application.Current!;
            // The places they have in App.axaml.
            app.Styles.Insert(1, dock);
            app.DataTemplates.Add(views);
            for (int i = 0; i < brushes.Length; i++) app.Resources.MergedDictionaries.Insert(i, brushes[i]);
            try
            {
                await Run("c64", typeof(RetroCore.Machines.C64.C64Machine), FilmDebugger);
            }
            finally
            {
                for (int i = 0; i < brushes.Length; i++) app.Resources.MergedDictionaries.Remove(brushes[i]);
                app.DataTemplates.Remove(views);
                app.Styles.Remove(dock);
            }
        }

        private static ResourceInclude Brushes(string name)
        {
            return new ResourceInclude(new Uri("avares://RetroCore/")) { Source = new Uri("avares://RetroCore/Debugger/Themes/" + name + ".axaml") };
        }

        private static async Task FilmDebugger(RetroCoreHost host, string folder)
        {
            const string Title = "Built-in debugger";
            Command(host, "machine.start c64");
            await PumpFor(4000);
            byte[] program = Program(out uint put, out uint afterStore);
            string file = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDataRoot(), "hello.prg");
            File.WriteAllBytes(file, program);
            Command(host, "machine.load \"" + file + "\"");
            Command(host, "kb.queue SYS 49152\\r");
            await PumpFor(2500);

            WindowFilm film = new WindowFilm(WindowHeight) { Screen = host.Engine.Frames, InsetSize = new PixelSize(336, 216), InsetLeft = 290, InsetTop = 92 };
            DebuggerWindow window = new DebuggerWindow(host.Engine) { Width = WindowFilm.Width / Small, Height = WindowHeight / Small };
            window.Show();
            window.SetRenderScaling(Small);
            DebuggerWindowViewModel debugger = (DebuggerWindowViewModel)window.DataContext!;
            DapSession session = debugger.Session;
            session.MemoryAddressText = "0x0610";
            Front(debugger, "Memory.Full");
            await PumpFor(600);
            await film.Scene(window, Title, "A small program runs in a Commodore 64", 2600);

            // In the middle of the text, so that the letters to come are seen.
            await Until(() => Written(session) < 7, "the text begins anew");
            await Until(() => Written(session) > 8, "nine letters are written");
            debugger.BreakCommand.Execute(null);
            await Until(() => session.IsStopped, "Break stops it");
            await film.Scene(window, Title, "Break: the machine stands still", 2000);

            session.ToggleBreakpoint(put);
            await film.Scene(window, Title, "A breakpoint (red) where it writes a letter", 2400);

            debugger.ContinueCommand.Execute(null);
            await StopsAt(session, put);
            await film.Scene(window, Title, "Continue: it runs on and stops there", 2400);

            debugger.StepInCommand.Execute(null);
            await PumpFor(50);
            await film.Scene(window, Title, "Step In: the letter is now in register A", 2200);
            debugger.StepInCommand.Execute(null);
            await StopsAt(session, afterStore);
            await film.Scene(window, Title, "Step In: and now in memory, at the bottom", 2600);
            debugger.StepOutCommand.Execute(null);
            await Until(() => session.IsStopped, "Step Out ends");
            await film.Scene(window, Title, "Step Out: back in the loop, and the call stack is shorter", 2600);

            Front(debugger, "Watch");
            session.AddWatch("X");
            session.AddWatch("A");
            session.AddWatch("*0xD020");
            debugger.ContinueCommand.Execute(null);
            await StopsAt(session, put);
            await film.Scene(window, Title, "Watch the registers and the addresses you care about", 2600);

            // Dragged beside the memory, where its lines and its counts have the room they need.
            IDockable trace = Find(debugger.Layout!, "CpuTrace")!;
            IDockable memory = Find(debugger.Layout!, "Memory.Full")!;
            debugger.Layout!.Factory!.MoveDockable((IDock)trace.Owner!, (IDock)memory.Owner!, trace, memory);
            Front(debugger, "CpuTrace");
            session.EnableTrace();
            Command(host, "trace.on");
            debugger.ContinueCommand.Execute(null);
            await Until(() => session.IsRunning, "it runs", 5, false);
            await StopsAt(session, put);
            await PumpFor(300);
            ScrollToEnd(window);
            await film.Scene(window, Title, "Command trace.on: the last instructions that ran", 2800);

            Front(debugger, "Memory.Full");
            session.ToggleBreakpoint(put);
            Command(host, "break.set 0x" + put.ToString("X4") + " --if \"X == 4\"");
            debugger.ContinueCommand.Execute(null);
            await StopsAt(session, put);
            await film.Scene(window, Title, "Command break.set with a condition: stop when X is 4", 2800);

            Command(host, "break.clear");
            debugger.ContinueCommand.Execute(null);
            await PumpFor(200);
            await film.Scene(window, Title, "Without the breakpoint it runs on", 3000);
            window.Close();
            film.Save(Path.Combine(folder, "debugger.gif"));
        }

        // How many letters of the text are on the screen. The seventh is a space.
        private static int Written(DapSession session) => session.MemoryRows[0].Ascii.TrimEnd().Length;

        private static Task StopsAt(DapSession session, uint address)
        {
            return Until(() => session.IsStopped && session.Location.EndsWith(address.ToString("X4"), StringComparison.Ordinal), "stops at " + address.ToString("X4"));
        }

        // Writes the text letter by letter, for ever. With the two address bytes of a C64 program file in front.
        private static byte[] Program(out uint put, out uint afterStore)
        {
            byte[] code =
            {
                0x00, 0xC0,
                0x78,                   // C000       SEI             no interrupts between the steps
                0xA9, 0x17,             // C001       LDA #$17        capital and small letters
                0x8D, 0x18, 0xD0,       // C003       STA $D018
                0xA9, 0x00,             // C006       LDA #$00        black
                0x8D, 0x21, 0xD0,       // C008       STA $D021
                0xA9, 0x01,             // C00B       LDA #$01        white letters
                0x8D, 0x86, 0x02,       // C00D       STA $0286
                0x20, 0x44, 0xE5,       // C010 again JSR $E544       clears the screen
                0xA2, 0x00,             // C013       LDX #$00
                0x20, 0x2D, 0xC0,       // C015 loop  JSR put
                0xA0, 0x06,             // C018       LDY #$06
                0x20, 0x37, 0xC0,       // C01A       JSR wait
                0xE8,                   // C01D       INX
                0xE0, 0x10,             // C01E       CPX #$10
                0xD0, 0xF3,             // C020       BNE loop
                0xA0, 0x40,             // C022       LDY #$40
                0x20, 0x37, 0xC0,       // C024       JSR wait
                0x4C, 0x10, 0xC0,       // C027       JMP again
                0xEA, 0xEA, 0xEA,       // C02A       NOP
                0xBD, 0x47, 0xC0,       // C02D put   LDA text,X
                0x9D, 0x10, 0x06,       // C030       STA $0610,X
                0xEE, 0x20, 0xD0,       // C033       INC $D020       the next border colour
                0x60,                   // C036       RTS
                0xAD, 0x12, 0xD0,       // C037 wait  LDA $D012       Y pictures long
                0xC9, 0xFA,             // C03A       CMP #$FA
                0xD0, 0xF9,             // C03C       BNE wait
                0xCD, 0x12, 0xD0,       // C03E same  CMP $D012
                0xF0, 0xFB,             // C041       BEQ same
                0x88,                   // C043       DEY
                0xD0, 0xF1,             // C044       BNE wait
                0x60,                   // C046       RTS
                                        // C047 text
            };
            put = 0xC02D;
            afterStore = 0xC033;
            byte[] program = new byte[code.Length + Text.Length];
            code.CopyTo(program, 0);
            for (int i = 0; i < Text.Length; i++) program[code.Length + i] = (byte)Text[i];
            return program;
        }

        // Brings a panel of the debugger to the front of the panels it shares a place with.
        private static void Front(DebuggerWindowViewModel debugger, string id)
        {
            IDockable? panel = Find(debugger.Layout!, id);
            Assert.That(panel, Is.Not.Null, "no panel " + id);
            ((IDock)panel!.Owner!).ActiveDockable = panel;
        }

        // The newest instruction is the last line of the trace.
        private static void ScrollToEnd(Window window)
        {
            CpuTraceToolView? trace = window.FindDescendantOfType<CpuTraceToolView>();
            Assert.That(trace, Is.Not.Null, "the trace is in front");
            ScrollViewer scroll = trace!.FindDescendantOfType<ScrollViewer>()!;
            scroll.ScrollToEnd();
            window.UpdateLayout();
            scroll.ScrollToEnd();
        }

        private static IDockable? Find(IDockable from, string id)
        {
            if (from.Id == id) return from;
            IList<IDockable>? inside = (from as IDock)?.VisibleDockables;
            for (int i = 0; inside != null && i < inside.Count; i++)
            {
                IDockable? found = Find(inside[i], id);
                if (found != null) return found;
            }
            return null;
        }

        // ── Shared ──

        private delegate bool Condition();

        private static async Task Until(Condition met, string what, int seconds = 30, bool mustCome = true)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!met())
            {
                if (watch.Elapsed.TotalSeconds > seconds)
                {
                    Assert.That(mustCome, Is.False, "waited " + seconds + " s: " + what);
                    return;
                }
                await Task.Delay(5);
            }
        }

        private static async Task Run(string machineId, Type machineType, Scenes scenes)
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.CreateWithRoms(RootPrefix, machineType);
            string folder = TestContext.Parameters.Get("WindowFilms", Path.Combine(TestContext.CurrentContext.WorkDirectory, "films"));
            Directory.CreateDirectory(folder);
            RetroCoreHost.SuppressBackgroundServices = true;
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                await scenes(host, folder);
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, machineId + " did not start");
            }
            finally
            {
                host.Shutdown();
            }
        }

        private static void Command(RetroCoreHost host, string line)
        {
            bool worked = host.TryRunCommand(line, out string answer);
            TestContext.Out.WriteLine("> " + line + Environment.NewLine + answer);
            Assert.That(worked, Is.True, line + ": " + answer);
        }

        // Until the machine's own clock has gone on so far, however long that takes here.
        private static async Task MachineSeconds(RetroCoreHost host, int seconds)
        {
            BusDebugRegistry buses = host.Engine.CurrentMachine!.DebugBuses;
            ulong until = buses.Clock!() + (ulong)(host.Engine.CurrentMachine!.CpuClockHz * seconds);
            Stopwatch watch = Stopwatch.StartNew();
            while (buses.Clock!() < until && watch.Elapsed.TotalSeconds < 900) await PumpFor(10);
        }

        private static async Task PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // Waiting this way lets the window's own timer run.
                await Task.Delay(10);
            }
        }
    }
}
