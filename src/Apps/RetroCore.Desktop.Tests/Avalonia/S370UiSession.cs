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
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Terminal;
using RetroCore.Chips.Terminal.Terminals;
using NUnit.Framework;
using RetroCore.Machines.S370;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>A condition a test waits for.</summary>
    /// <returns>True when the condition holds.</returns>
    internal delegate bool S370UiCondition();

    /// <summary>The body of one S/360 or S/370 window test.</summary>
    /// <param name="ui">The open window and its report.</param>
    internal delegate void S370UiBody(S370UiSession ui);

    /// <summary>
    /// One S/360 or S/370 window test: a temporary RetroCore root, the main window as
    /// <c>retrocore --machine &lt;id&gt;</c> opens it, a Markdown report in
    /// <c>RetroCoreTestReports\S370\Reports</c> in the computer's temporary folder and pictures in
    /// <c>Screenshots</c> beside it.
    /// </summary>
    /// <remarks>
    /// <para>Everything a test checks is what a person sees: text read off the console screen, lit
    /// pixels in the screen area of a capture, windows that are open with their controls, lamps
    /// as the panel draws them.</para>
    /// <para>No [SetUp]/[TearDown]: under [AvaloniaTest] TearDown did not run before Avalonia 12 (see
    /// <see cref="TempRetroCoreRoot"/>), so everything is opened and closed inside
    /// <see cref="Run"/>.</para>
    /// </remarks>
    internal sealed class S370UiSession
    {
        /// <summary>Where a guest program starts: the instruction address the tests set.</summary>
        public const int ProgramStart = 0x200;

        /// <summary>The machine folder under <c>Machines</c>.</summary>
        private const string MachineFolder = "S370";

        /// <summary>The window.</summary>
        private readonly MainWindow _window;

        // The window of the session running now, whose timers PumpUntil ticks.
        private static MainWindow? _current;

        /// <summary>The report of this test.</summary>
        private readonly OsTestReport _report;

        /// <summary>Text the 3215 sent, collected from the machine's console stream.</summary>
        private readonly StringBuilder _printed = new StringBuilder();

        /// <summary>Makes the session for an open window.</summary>
        /// <param name="window">The window.</param>
        /// <param name="report">The report.</param>
        private S370UiSession(MainWindow window, OsTestReport report)
        {
            _window = window;
            _report = report;
        }

        /// <summary>Gets the main window.</summary>
        public MainWindow Window => _window;

        /// <summary>Gets the report.</summary>
        public OsTestReport Report => _report;

        /// <summary>Gets the attached machine (only valid after <see cref="WaitForMachine"/>).</summary>
        public S370MachineBase Machine => (S370MachineBase)_window.HostForTests.Engine.CurrentMachine!;

        /// <summary>Gets the window's view model (the toolbar and menu commands).</summary>
        public ViewModels.MainWindowViewModel ViewModel => (ViewModels.MainWindowViewModel)_window.DataContext!;

        /// <summary>
        /// Opens the window for a machine (null: no machine, as a plain start), runs the body,
        /// writes the report and closes everything, pass or fail.
        /// </summary>
        /// <param name="machineId">The --machine id, or null.</param>
        /// <param name="testName">The test's name: names the report and the picture folder.</param>
        /// <param name="body">The test.</param>
        public static void Run(string? machineId, string testName, S370UiBody body)
        {
            // Outside the temporary root, which is deleted at the end: the report and the pictures stay
            // to be read, and nothing is written in the user's data folder.
            string home = OsTestReport.FolderFor(MachineFolder);
            Directory.CreateDirectory(home);
            OsTestReport report = new OsTestReport(home, MachineFolder, testName, "S370UiTests");
            report.Option("Machine", machineId ?? "(none; the script starts it)");
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-ui");

            // App.axaml loads the dock theme and the ViewLocator; the shared test app does not, and
            // without them the main window's dock, and so the machine screen, draws nothing
            // (DockBackInTests, S370StartupTests).
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            // The window turns the DAP listener on by default and SuppressBackgroundServices does not
            // cover it, so a test would bind the real DAP port - and fail start-up half way ("Only
            // one usage of each socket address") while the real app holds that port. Off for the
            // test (not saved), put back after. BUGS.md row "UI tests bind the real DAP port".
            Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
            bool dapBefore = prefs.DapEnabled;
            prefs.DapEnabled = false;
            MainWindow window = machineId == null ? new MainWindow((string?)null) : new MainWindow(machineId);
            S370UiSession ui = new S370UiSession(window, report);
            _current = window;
            try
            {
                window.Show();
                body(ui);
                report.Finish(true, "Every check passed.");
            }
            catch (Exception ex)
            {
                report.Finish(false, ex.Message);
                throw;
            }
            finally
            {
                _current = null;
                CloseOwned(window);
                // Closing the window disposes the machine and closes its files: the temporary root
                // could not be deleted otherwise.
                window.Close();
                prefs.DapEnabled = dapBefore;
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
                report.Write();
                TestContext.Out.WriteLine("REPORT -> " + report.ReportPath);
            }
        }

        /// <summary>
        /// Pumps the UI (render timer and jobs) until the condition holds or the deadline passes.
        /// </summary>
        /// <param name="condition">The condition.</param>
        /// <param name="milliseconds">The deadline.</param>
        /// <returns>True when the condition held in time.</returns>
        public static bool PumpUntil(S370UiCondition condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // The headless clock never fires a DispatcherTimer (MacFinderScreenshotTests), and
                // the screen, the strip lamps and the drawn panel are all drawn from one: without
                // this the test saw the first picture and lamp state for ever. One tick of each,
                // the same code those timers run.
                _current?.TickTimersForTests();

                // The headless platform has no render timer of its own (MacFinderScreenshotTests).
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                Dispatcher.UIThread.RunJobs();
                if (condition()) return true;

                // A poll interval between checks of the real signal, not a wait before an assert.
                Thread.Sleep(20);
            }

            Dispatcher.UIThread.RunJobs();
            return condition();
        }

        /// <summary>
        /// Waits until the host runs the machine: its machine time goes on. Not RunState: that is
        /// Running only inside one Run call, and a slice of a stopped CPU is over at once.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="milliseconds">The deadline.</param>
        /// <returns>True when machine time went on in time.</returns>
        public static bool WaitRuns(S370MachineBase machine, int milliseconds)
        {
            long before = machine.DeviceScheduler!.CurrentTick;
            return PumpUntil(() => machine.DeviceScheduler!.CurrentTick > before, milliseconds);
        }

        /// <summary>Count pixels brighter than mid-grey inside a rectangle of a capture.</summary>
        /// <param name="image">The capture.</param>
        /// <param name="area">The rectangle, in pixels.</param>
        /// <returns>The lit pixels.</returns>
        public static int LitPixels(Bitmap image, global::Avalonia.PixelRect area)
        {
            byte[] px = Pixels(image, out int stride);
            int lit = 0;
            int bottom = Math.Min(area.Bottom, image.PixelSize.Height);
            int right = Math.Min(area.Right, image.PixelSize.Width);
            for (int y = Math.Max(0, area.Y); y < bottom; y++)
            {
                for (int x = Math.Max(0, area.X); x < right; x++)
                {
                    int o = (y * stride) + (x * 4);
                    if (px[o] + px[o + 1] + px[o + 2] > 3 * 128) lit++;
                }
            }

            return lit;
        }

        /// <summary>
        /// Count pixels that differ clearly from the window's background (the top-left pixel):
        /// drawn content of any colour, light theme or dark.
        /// </summary>
        /// <param name="image">The capture.</param>
        /// <returns>The pixels that are not background.</returns>
        public static int DrawnPixels(Bitmap image)
        {
            byte[] px = Pixels(image, out int stride);
            int b0 = px[0], g0 = px[1], r0 = px[2];
            int drawn = 0;
            for (int y = 0; y < image.PixelSize.Height; y++)
            {
                for (int x = 0; x < image.PixelSize.Width; x++)
                {
                    int o = (y * stride) + (x * 4);
                    int d = Math.Abs(px[o] - b0) + Math.Abs(px[o + 1] - g0) + Math.Abs(px[o + 2] - r0);
                    if (d > 90) drawn++;
                }
            }

            return drawn;
        }

        /// <summary>Waits until the console screen of the attached machine shows a text.</summary>
        /// <param name="text">The text.</param>
        /// <param name="milliseconds">The deadline.</param>
        /// <returns>True when the text is on the screen in time.</returns>
        public bool WaitScreenContains(string text, int milliseconds)
        {
            return PumpUntil(() => ScreenText().Contains(text, StringComparison.Ordinal), milliseconds);
        }

        /// <summary>Waits for --machine to attach an S/360 or S/370.</summary>
        public void WaitForMachine()
        {
            Assert.That(PumpUntil(() => _window.HostForTests.Engine.CurrentMachine is S370MachineBase, 15000), Is.True, "--machine attaches the machine");
            Machine.PrimaryConsole.OnByteOutput += OnPrinted;
            Machine.PrimaryConsole.OnBytesOutput += OnPrintedMany;
        }

        /// <summary>Gets what the 3215 sent since <see cref="WaitForMachine"/>.</summary>
        /// <returns>The printed text.</returns>
        public string Printed()
        {
            lock (_printed) return _printed.ToString();
        }

        /// <summary>
        /// Gets the terminal tab of the console at 009 (the machine's first console): the S/360 and
        /// S/370 show their drawn operator panel in the Display tab, and their consoles in terminal
        /// tabs of their own. Null while the tab is not there.
        /// </summary>
        /// <returns>The tab, or null.</returns>
        public ViewModels.TerminalTabViewModel? ConsoleTab()
        {
            IReadOnlyList<ViewModels.TerminalTabViewModel> tabs = ViewModel.Docking.TerminalTabs;
            int index = ConsoleTerminalIndex();
            if (index < 0) return null;
            RetroCore.Abstractions.Machines.Console.IMachineConsole port = _window.HostForTests.Terminals.Port(index);
            for (int i = 0; i < tabs.Count; i++)
            {
                if (ReferenceEquals(tabs[i].Port, port)) return tabs[i];
            }

            return null;
        }

        /// <summary>
        /// Brings the console tab to the front, as a click on its title does, and waits until its
        /// screen is laid out.
        /// </summary>
        public void ShowConsoleTab()
        {
            ViewModels.TerminalTabViewModel? tab = null;
            Assert.That(PumpUntil(() => (tab = ConsoleTab()) != null, 10000), Is.True, "the console at 009 has its own terminal tab; tabs: " + TabTitles());
            ViewModel.Docking.SetActiveDockable(tab!);
            Assert.That(PumpUntil(() => tab!.Surface.IsVisible && tab.Surface.Bounds.Width > 0, 5000), Is.True, "the console tab's screen shows once the tab is in front");
        }

        /// <summary>Brings the Display tab (the drawn operator panel) back to the front.</summary>
        public void ShowDisplayTab()
        {
            ViewModel.Docking.SetActiveDockable(ViewModel.DisplayPanel);
            PumpUntil(() => ViewModel.DisplayPanel.Panel.IsVisible && ViewModel.DisplayPanel.Panel.Bounds.Width > 0, 5000);
        }

        /// <summary>Gets the titles of the terminal tabs, for a failure message.</summary>
        /// <returns>The titles, comma separated.</returns>
        public string TabTitles()
        {
            IReadOnlyList<ViewModels.TerminalTabViewModel> tabs = ViewModel.Docking.TerminalTabs;
            StringBuilder s = new StringBuilder();
            for (int i = 0; i < tabs.Count; i++) s.Append(i == 0 ? string.Empty : ", ").Append(tabs[i].Title);
            return s.Length == 0 ? "(none)" : s.ToString();
        }

        /// <summary>
        /// Reads the text of the console tab: the lines its terminal holds, top to bottom, one per
        /// line. Empty while the machine has no console tab.
        /// </summary>
        /// <returns>The screen text.</returns>
        public string ScreenText()
        {
            StringBuilder text = new StringBuilder();
            Hosting.RetroCoreHost host = _window.HostForTests;
            host.Engine.Invoke(() =>
            {
                int index = ConsoleTerminalIndex();
                if (index < 0) return;
                TerminalAnsi t = host.Terminals.Display(index).Terminal;
                for (int y = 0; y < t.ScreenHeight; y++) text.Append(t.GetViewLine(y)).Append('\n');
            });
            return text.ToString();
        }

        /// <summary>
        /// Captures the main window with the console tab in front, saves it as a PNG in the
        /// report's picture folder and counts the lit pixels inside the console tab's screen.
        /// </summary>
        /// <param name="name">The file name without extension.</param>
        /// <param name="caption">What the picture shows.</param>
        /// <returns>The lit pixels in the screen area.</returns>
        public int CaptureScreen(string name, string caption)
        {
            ShowConsoleTab();
            Bitmap? image = HeadlessWindowExtensions.CaptureRenderedFrame(_window);
            Assert.That(image, Is.Not.Null, "the window renders a frame");
            int lit = LitInConsoleTab(image!);
            string path = SavePicture(image!, name);
            _report.Picture(path, caption + " (" + lit + " lit pixels on the console tab's screen)");
            return lit;
        }

        /// <summary>
        /// Captures the main window with the Display tab in front (the drawn operator panel), saves
        /// it and counts the drawn pixels inside the panel.
        /// </summary>
        /// <param name="name">The file name without extension.</param>
        /// <param name="caption">What the picture shows.</param>
        /// <returns>The drawn (non-black, non-background) pixels in the panel area.</returns>
        public int CaptureDisplayTab(string name, string caption)
        {
            ShowDisplayTab();
            Controls.OperatorPanelView view = ViewModel.DisplayPanel.Panel;
            view.TickForTests();
            Bitmap? image = HeadlessWindowExtensions.CaptureRenderedFrame(_window);
            Assert.That(image, Is.Not.Null, "the window renders a frame");
            global::Avalonia.Point origin = global::Avalonia.VisualExtensions.TranslatePoint(view, new global::Avalonia.Point(0, 0), _window) ?? default;
            global::Avalonia.PixelRect area = new global::Avalonia.PixelRect((int)origin.X, (int)origin.Y, (int)view.Bounds.Width, (int)view.Bounds.Height);
            int lit = area.Width <= 0 || area.Height <= 0 ? 0 : LitPixels(image!, area);
            string path = SavePicture(image!, name);
            _report.Picture(path, caption + " (" + lit + " lit pixels in the Display tab's panel)");
            return lit;
        }

        /// <summary>Whether the drawn panel is the front tab of the dock its Display tab is in, and is on screen.</summary>
        /// <returns>True when it is in front.</returns>
        public bool PanelInFront()
        {
            ViewModels.DisplayPanelViewModel display = ViewModel.DisplayPanel;
            return display.IsShowingPanel && display.Owner is Dock.Model.Core.IDock dock
                && ReferenceEquals(dock.ActiveDockable, display) && display.Panel.IsEffectivelyVisible && display.Panel.Bounds.Width > 0;
        }

        /// <summary>Captures the main window as it is (no tab brought forward) and saves it in the report.</summary>
        /// <param name="name">The file name without extension.</param>
        /// <param name="caption">What the picture shows.</param>
        public void CaptureWindow(string name, string caption)
        {
            Bitmap? image = HeadlessWindowExtensions.CaptureRenderedFrame(_window);
            Assert.That(image, Is.Not.Null, "the window renders a frame");
            _report.Picture(SavePicture(image!, name), caption);
        }

        /// <summary>Saves a capture into the report's picture folder.</summary>
        /// <param name="image">The capture.</param>
        /// <param name="name">The file name without extension.</param>
        /// <returns>The full path.</returns>
        public string SavePicture(Bitmap image, string name)
        {
            string path = Path.Combine(_report.EnsureScreenshotFolder(), name + ".png");
            image.Save(path);
            TestContext.Out.WriteLine("SCREENSHOT -> " + path);
            return path;
        }

        /// <summary>Waits until the console tab's screen has more than a number of lit pixels; saves the picture.</summary>
        /// <param name="name">The picture name.</param>
        /// <param name="caption">What it shows.</param>
        /// <param name="minimum">The lit pixels needed.</param>
        /// <param name="milliseconds">The deadline.</param>
        /// <returns>The lit pixels measured last.</returns>
        public int WaitLitScreen(string name, string caption, int minimum, int milliseconds)
        {
            ShowConsoleTab();
            int lit = 0;
            PumpUntil(() =>
            {
                Bitmap? image = HeadlessWindowExtensions.CaptureRenderedFrame(_window);
                lit = image == null ? 0 : LitInConsoleTab(image);
                return lit > minimum;
            }, milliseconds);
            int saved = CaptureScreen(name, caption);
            return Math.Max(lit, saved);
        }

        /// <summary>Counts the lit pixels inside the console tab's screen in a capture of the window.</summary>
        /// <param name="image">The capture.</param>
        /// <returns>The lit pixels; 0 when the tab is not laid out.</returns>
        private int LitInConsoleTab(Bitmap image)
        {
            ViewModels.TerminalTabViewModel? tab = ConsoleTab();
            if (tab == null) return 0;
            Controls.FrameSurfaceControl surface = tab.Surface;
            global::Avalonia.Point origin = global::Avalonia.VisualExtensions.TranslatePoint(surface, new global::Avalonia.Point(0, 0), _window) ?? default;
            global::Avalonia.PixelRect screen = new global::Avalonia.PixelRect((int)origin.X, (int)origin.Y, (int)surface.Bounds.Width, (int)surface.Bounds.Height);
            return screen.Width <= 0 || screen.Height <= 0 ? 0 : LitPixels(image, screen);
        }

        /// <summary>
        /// Finds the host terminal that shows the machine's first console (the 3215 at 009).
        /// </summary>
        /// <returns>Its index in the host's terminals, or -1.</returns>
        /// <remarks>
        /// The host's terminals sit on the history-buffered console ports, which have the same
        /// names as the machine's own ports; the first console's name picks it out.
        /// </remarks>
        private int ConsoleTerminalIndex()
        {
            if (_window.HostForTests.Engine.CurrentMachine is not S370MachineBase m || m.Consoles.Count == 0) return -1;
            string? name = m.Consoles[0].Name;
            RetroCore.Hosting.Machines.Console.ConsoleTerminals terminals = _window.HostForTests.Terminals;
            for (int i = 0; i < terminals.Count; i++)
            {
                if (string.Equals(terminals.Port(i).Name, name, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>
        /// Puts a program into main storage from address 0x48 up (the PSWs below are left alone),
        /// points the CPU at <see cref="ProgramStart"/> and presses START, under the machine lock.
        /// </summary>
        /// <param name="image">The storage image, from address 0.</param>
        public void PutProgram(byte[] image)
        {
            S370MachineBase m = Machine;
            _window.HostForTests.Engine.Invoke(() =>
            {
                for (int k = 0x48; k < image.Length; k++) m.MainStorage[k] = image[k];
                m.S370.Registers.PC = ProgramStart;

                // Power-on leaves the CPU in the stopped state (GA22-7000-4 page 52, "Summary of
                // Reset Action", Power On Reset: CPU state S, "At the completion of this sequence,
                // the CPU is in the stopped state"): START, as the operator does.
                m.PressStartKey();
            });
        }

        /// <summary>
        /// The HELLO program: SIO 009 with one write CCW (write with carrier return, HELLO), then
        /// LPSW of a disabled wait PSW, so the CPU enters the wait state and stays there.
        /// </summary>
        /// <returns>The storage image from address 0.</returns>
        /// <remarks>
        /// SIO and LPSW: GA22-7000-4 "Start I/O" and "Load PSW"; CAW at 72 (0x48); the BC-mode PSW
        /// wait bit is bit 14 (byte 1, 0x02). Write with ACR is command 0x09 (GA24-3557-3 page 15);
        /// CCW flag 0x20 is SLI. The same on the System/360 (A22-6821-7).
        /// </remarks>
        public static byte[] HelloThenWait()
        {
            byte[] p = new byte[0x320];
            p[0x48 + 2] = 0x03;                                                       // CAW: CCW at 0x300
            byte[] code = { 0x9C, 0x00, 0x00, 0x09, 0x82, 0x00, 0x03, 0x18 };       // SIO 009 ; LPSW 0x318
            code.CopyTo(p, ProgramStart);
            byte[] ccw = { 0x09, 0x00, 0x03, 0x10, 0x20, 0x00, 0x00, 0x05 };        // write+CR, 5 bytes at 0x310, SLI
            ccw.CopyTo(p, 0x300);
            byte[] hello = { 0xC8, 0xC5, 0xD3, 0xD3, 0xD6 };                        // HELLO in EBCDIC
            hello.CopyTo(p, 0x310);
            byte[] wait = { 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x02, 0x08 };       // disabled wait PSW
            wait.CopyTo(p, 0x318);
            return p;
        }

        /// <summary>
        /// The echo program: SIO 009 with a CCW chain - write HELLO, read a line typed by the
        /// operator, write "GOT:" and the line - then a branch to itself.
        /// </summary>
        /// <returns>The storage image from address 0.</returns>
        /// <remarks>
        /// CCW flag 0x40 is command chaining, 0x20 SLI (the typed line is shorter than the count,
        /// and SLI lets the chain go on, GA22-7000-4 "Incorrect Length"). Read is 0x0A
        /// (GA24-3557-3 page 15). The read buffer is filled with EBCDIC blanks.
        /// </remarks>
        public static byte[] EchoProgram()
        {
            byte[] p = new byte[0x360];
            p[0x48 + 2] = 0x03;                                                       // CAW: CCW at 0x300
            byte[] code = { 0x9C, 0x00, 0x00, 0x09, 0x47, 0xF0, 0x02, 0x04 };       // SIO 009 ; BC 15,*
            code.CopyTo(p, ProgramStart);
            byte[] ccws =
            {
                0x09, 0x00, 0x03, 0x40, 0x60, 0x00, 0x00, 0x05,                      // write+CR HELLO, chain, SLI
                0x0A, 0x00, 0x03, 0x4C, 0x60, 0x00, 0x00, 0x10,                      // read 16 to 0x34C, chain, SLI
                0x09, 0x00, 0x03, 0x48, 0x20, 0x00, 0x00, 0x14,                      // write+CR 20 from 0x348, SLI
            };
            ccws.CopyTo(p, 0x300);
            byte[] hello = { 0xC8, 0xC5, 0xD3, 0xD3, 0xD6 };                        // HELLO
            hello.CopyTo(p, 0x340);
            byte[] got = { 0xC7, 0xD6, 0xE3, 0x7A };                                // GOT:
            got.CopyTo(p, 0x348);
            for (int i = 0x34C; i < 0x35C; i++) p[i] = 0x40;                       // EBCDIC blanks
            return p;
        }

        /// <summary>Finds the open owned window of a type.</summary>
        /// <typeparam name="T">The window type.</typeparam>
        /// <returns>The window, or null.</returns>
        public T? Owned<T>()
            where T : Window
        {
            IReadOnlyList<Window> owned = _window.OwnedWindows;
            for (int i = 0; i < owned.Count; i++)
            {
                if (owned[i] is T hit) return hit;
            }

            return null;
        }

        /// <summary>Collects every text a window shows: text blocks, text boxes and string contents.</summary>
        /// <param name="root">The window.</param>
        /// <returns>The texts, one per line.</returns>
        public static string AllText(global::Avalonia.LogicalTree.ILogical root)
        {
            StringBuilder sb = new StringBuilder();
            List<TextBlock> blocks = new List<TextBlock>();
            LogicalTreeSearch.Collect(root, blocks);
            for (int i = 0; i < blocks.Count; i++) sb.Append(blocks[i].Text).Append('\n');
            List<TextBox> boxes = new List<TextBox>();
            LogicalTreeSearch.Collect(root, boxes);
            for (int i = 0; i < boxes.Count; i++) sb.Append(boxes[i].Text).Append('\n');
            List<ContentControl> contents = new List<ContentControl>();
            LogicalTreeSearch.Collect(root, contents);
            for (int i = 0; i < contents.Count; i++)
            {
                if (contents[i].Content is string s) sb.Append(s).Append('\n');
            }

            return sb.ToString();
        }

        /// <summary>Copies a capture's pixels (BGRA).</summary>
        /// <param name="image">The capture.</param>
        /// <param name="stride">Bytes per row.</param>
        /// <returns>The pixels.</returns>
        private static byte[] Pixels(Bitmap image, out int stride)
        {
            stride = image.PixelSize.Width * 4;
            byte[] px = new byte[stride * image.PixelSize.Height];
            unsafe
            {
                fixed (byte* p = px)
                {
                    image.CopyPixels(new global::Avalonia.PixelRect(0, 0, image.PixelSize.Width, image.PixelSize.Height), (IntPtr)p, px.Length, stride);
                }
            }

            return px;
        }

        /// <summary>Closes every window the main window owns.</summary>
        /// <param name="window">The main window.</param>
        private static void CloseOwned(Window window)
        {
            IReadOnlyList<Window> owned = window.OwnedWindows;
            Window[] copy = new Window[owned.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = owned[i];
            for (int i = 0; i < copy.Length; i++) copy[i].Close();
        }

        /// <summary>One printed byte from the 3215.</summary>
        /// <param name="b">The byte.</param>
        private void OnPrinted(byte b)
        {
            lock (_printed) _printed.Append((char)b);
        }

        /// <summary>Printed bytes from the 3215.</summary>
        /// <param name="data">The bytes.</param>
        private void OnPrintedMany(ReadOnlySpan<byte> data)
        {
            lock (_printed)
            {
                for (int k = 0; k < data.Length; k++) _printed.Append((char)data[k]);
            }
        }
    }
}
