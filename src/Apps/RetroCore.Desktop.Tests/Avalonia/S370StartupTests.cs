//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The window app started as <c>retrocore --machine s370-generic</c>: what state the machine is
    /// in, that no Operator panel strip shows, and where the 3215 console (009) is drawn.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class S370StartupTests
    {
        // The main windows a test has open, whose screens PumpUntil polls.
        private static readonly System.Collections.Generic.List<MainWindow> _shown = new System.Collections.Generic.List<MainWindow>();

        private static bool PumpUntil(Func<bool> condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // The headless clock never fires the screens' 60 Hz DispatcherTimers
                // (MacFinderScreenshotTests), so every open main window's timers (its screen, its
                // terminal tabs, the drawn panel) are ticked here, the same code those timers run.
                for (int w = 0; w < _shown.Count; w++) _shown[w].TickTimersForTests();

                // The headless platform has no render timer of its own (MacFinderScreenshotTests).
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                Dispatcher.UIThread.RunJobs();
                if (condition()) return true;
                Thread.Sleep(20);
            }

            Dispatcher.UIThread.RunJobs();
            return condition();
        }

        /// <summary>Count pixels brighter than mid-grey inside a rectangle of a capture.</summary>
        /// <param name="image">The capture.</param>
        /// <param name="area">The rectangle, in pixels.</param>
        /// <returns>The lit pixels.</returns>
        private static int LitPixels(Bitmap image, global::Avalonia.PixelRect area)
        {
            int stride = image.PixelSize.Width * 4;
            byte[] px = new byte[stride * image.PixelSize.Height];
            unsafe
            {
                fixed (byte* p = px)
                {
                    image.CopyPixels(new global::Avalonia.PixelRect(0, 0, image.PixelSize.Width, image.PixelSize.Height), (IntPtr)p, px.Length, stride);
                }
            }

            int lit = 0;
            for (int y = area.Y; y < area.Bottom; y++)
            {
                for (int x = area.X; x < area.Right; x++)
                {
                    int o = (y * stride) + (x * 4);
                    if (px[o] + px[o + 1] + px[o + 2] > 3 * 128) lit++;
                }
            }

            return lit;
        }

        /// <summary>
        /// --machine s370-generic attaches the S/370; no toolbar strip; the main screen shows the
        /// console of the 3215 at 009 (the stand-in display of a machine with no screen of its own).
        /// Saves the main window as a PNG.
        /// </summary>
        [AvaloniaTest]
        public void Machine_option_starts_the_s370_with_panel_and_console()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-startup");
            // The shared test app leaves out the dock theme (App.axaml loads it); without it the main
            // window's dock, and so the machine screen, draws nothing (see DockBackInTests).
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);

            // ...and App.axaml's ViewLocator, which turns the dock's panel view models into views.
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            MainWindow window = new MainWindow("s370-generic"); _shown.Add(window);
            try
            {
                window.Show();
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine is S370MachineBase, 10000), Is.True, "--machine attaches the S/370");
                S370MachineBase m = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "--machine starts it: nothing to click");

                Controls.OperatorPanelStrip strip = window.OperatorPanelForTests;
                Assert.That(strip.IsVisible, Is.False, "no Operator panel strip: the Display tab has the keys and lamps");
                // Ronny's layout (2026-12-02): the drawn operator panel is the main display; the
                // console at 009 is in a terminal tab of its own.
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).DisplayPanel.IsShowingPanel, Is.True, "the Display tab shows the drawn operator panel");
                Assert.That(PumpUntil(() => ConsoleTab(window) != null, 5000), Is.True, "the console at 009 has its own tab");

                // The console's first screen (the attach banner) must be drawn without the machine
                // printing anything: before the fix the window wiped it right after attaching and
                // the screen stayed black (Ronny's report, 2026-12-02).
                Control disp = ConsoleScreen(window);
                // Capture until the banner is on the screen or the deadline passes (a fixed wait
                // raced the first picture on a slow first run).
                Bitmap? image = null;
                int lit = 0;
                PumpUntil(() =>
                {
                    image = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                    global::Avalonia.Point origin = global::Avalonia.VisualExtensions.TranslatePoint(disp, new global::Avalonia.Point(0, 0), window) ?? default;
                    global::Avalonia.PixelRect screen = new global::Avalonia.PixelRect((int)origin.X, (int)origin.Y, (int)disp.Bounds.Width, (int)disp.Bounds.Height);
                    lit = image == null || screen.Width <= 0 ? 0 : LitPixels(image, screen);
                    return lit > 500;
                }, 10000);
                string dir = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "s370-main-window.png");
                image!.Save(path);
                TestContext.Out.WriteLine("SCREENSHOT main window -> " + path);
                TestContext.Out.WriteLine("lit pixels on the screen at start-up: " + lit);
                Assert.That(lit, Is.GreaterThan(500), "the console banner is drawn on the main screen at start-up");

                // A program writes HELLO to the 3215 at 009 (SIO, one write CCW, GA22-7000-4 "Start I/O"),
                // and the text must be drawn on the main screen.
                byte[] program = new byte[0x320];
                program[6] = 0x02;                                                     // PSW: instruction address 0x200
                program[0x48 + 2] = 0x03;                                              // CAW: CCW at 0x300
                byte[] code = { 0x9C, 0x00, 0x00, 0x09, 0x47, 0xF0, 0x02, 0x04 };    // SIO 009 ; BC 15,*
                code.CopyTo(program, 0x200);
                byte[] ccw = { 0x09, 0x00, 0x03, 0x10, 0x20, 0x00, 0x00, 0x05 };     // write + carrier return, 5 bytes from 0x310, SLI
                ccw.CopyTo(program, 0x300);
                byte[] hello = { 0xC8, 0xC5, 0xD3, 0xD3, 0xD6 };                     // HELLO in EBCDIC
                hello.CopyTo(program, 0x310);
                System.Text.StringBuilder seen = new System.Text.StringBuilder();
                m.PrimaryConsole.OnByteOutput += b => { lock (seen) seen.Append((char)b); };
                m.PrimaryConsole.OnBytesOutput += d => { lock (seen) { for (int k = 0; k < d.Length; k++) seen.Append((char)d[k]); } };
                // Put the program into storage and point the CPU at it, under the machine
                // lock. (Loading a storage image instead leaves the machine stopped, and a stopped
                // machine hands no new pictures to the screen, which is not what this test is about.)
                window.HostForTests.Engine.Invoke(() =>
                {
                    for (int k = 0x48; k < program.Length; k++) m.MainStorage[k] = program[k];
                    m.S370.Registers.PC = 0x200;

                    // Power-on leaves the CPU stopped (GA22-7000-4 pages 50-52): START, as the
                    // operator does.
                    m.PressStartKey();
                });
                string Seen() { lock (seen) return seen.ToString(); }
                Assert.That(PumpUntil(() => Seen().Contains("HELLO"), 5000), Is.True, "the 3215 sent HELLO");
                int bannerLit = lit;
                Bitmap? after = null;
                bool drawn = PumpUntil(() =>
                {
                    after = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                    global::Avalonia.Point origin = global::Avalonia.VisualExtensions.TranslatePoint(disp, new global::Avalonia.Point(0, 0), window) ?? default;
                    global::Avalonia.PixelRect screen = new global::Avalonia.PixelRect((int)origin.X, (int)origin.Y, (int)disp.Bounds.Width, (int)disp.Bounds.Height);
                    lit = after == null ? 0 : LitPixels(after, screen);
                    // HELLO's five characters measure 97 lit pixels on this screen (2026-12-02).
                    return lit > bannerLit + 50;
                }, 10000);
                string path2 = System.IO.Path.Combine(dir, "s370-main-window-console-hello.png");
                after!.Save(path2);
                TestContext.Out.WriteLine("SCREENSHOT console text -> " + path2 + " (lit " + lit + ", banner alone " + bannerLit + ")");
                Assert.That(drawn, Is.True, "HELLO is drawn on the main screen");
            }
            finally
            {
                _shown.Remove(window);
                window.Close();
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
            }
        }

        /// <summary>Control: the same start with the C64, which has a screen of its own (diagnostic).</summary>
        [AvaloniaTest]
        [Explicit]
        public void Control_c64_draws()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("c64-startup");
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            MainWindow window = new MainWindow("c64"); _shown.Add(window);
            try
            {
                window.Show();
                PumpUntil(() => false, 4000);
                Bitmap? image = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                string dir = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "c64-main-window.png");
                image!.Save(path);
                TestContext.Out.WriteLine("SCREENSHOT c64 -> " + path);
            }
            finally
            {
                _shown.Remove(window);
                window.Close();
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
            }
        }

        /// <summary>
        /// Ronny's TK5 run (2026-12-02): the window app runs his tk5-boot.cli (machine.start with the
        /// TK5 volumes, console.auto-reply for IEA101A/IEA305A, panel.press load) on COPIES of the
        /// volumes in a temporary root, and MVS's first console message must reach the 3215 and the
        /// main screen. Long (copies about 250 MB, runs MVS), so explicit.
        /// </summary>
        [AvaloniaTest]
        [Explicit]
        public void Tk5_script_boots_and_the_console_shows_mvs()
        {
            // The volumes come from the downloaded TK5 package (never a copy a running RetroCore may
            // hold open) and are only read.
            string s370 = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroCore", "Machines", "S370");
            string source = System.IO.Path.Combine(s370, "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            Assert.That(System.IO.Directory.Exists(source), Is.True, "the TK5 volumes are not at " + source);
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-tk5");
            string media = System.IO.Path.Combine(temp.Path, "Machines", "S370", "Media", "tk5-run");
            System.IO.Directory.CreateDirectory(media);
            string[] files = System.IO.Directory.GetFiles(source);
            for (int i = 0; i < files.Length; i++) System.IO.File.Copy(files[i], System.IO.Path.Combine(media, System.IO.Path.GetFileName(files[i])));

            // Written here, never Ronny's own tk5-boot.cli: his names his real volumes by full path
            // (2026-12-02), and a test must never open those.
            System.IO.File.WriteAllText(System.IO.Path.Combine(media, "tk5-boot.cli"), Tk5Script);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(media, "hardcopy.log"), Array.Empty<byte>());

            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            MainWindow window = new MainWindow(); _shown.Add(window);
            try
            {
                window.Show();
                PumpUntil(() => false, 300);
                long before = window.HostForTests.ScrollbackCount;
                bool ok = window.HostForTests.RunScript(System.IO.Path.Combine(media, "tk5-boot.cli"));
                TestContext.Out.WriteLine("script ok: " + ok);
                TestContext.Out.WriteLine("command output: " + Environment.NewLine + window.HostForTests.ReadRecentOutput(60));
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine is S370MachineBase, 10000), Is.True, "machine.start attached the S/370");
                S370MachineBase m = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                for (int i = 0; i < m.Problems.Count; i++) TestContext.Out.WriteLine("machine problem: " + m.Problems[i]);

                System.Text.StringBuilder seen = new System.Text.StringBuilder();
                m.PrimaryConsole.OnByteOutput += b => { lock (seen) seen.Append((char)b); };
                m.PrimaryConsole.OnBytesOutput += d => { lock (seen) { for (int k = 0; k < d.Length; k++) seen.Append((char)d[k]); } };
                string Seen() { lock (seen) return seen.ToString(); }
                bool mvs = PumpUntil(() => Seen().Contains("IEA101A"), 120000);
                TestContext.Out.WriteLine("engine auto-run " + window.HostForTests.Engine.AutoRun + ", same machine as attached " + ReferenceEquals(window.HostForTests.Engine.CurrentMachine, m) + ", cpu stopped " + m.S370.Stopped + ", stop mode " + m.S370.StopMode);
                TestContext.Out.WriteLine("run state " + m.RunState + ", PC " + m.S370.Registers.PC.ToString("X6") + ", wait " + m.S370.Registers.WaitState + ", load lamp " + m.LoadIndicator);
                TestContext.Out.WriteLine("3215 output: " + Environment.NewLine + Seen());
                Control disp = ConsoleScreen(window);
                Bitmap? image = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                string dir = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "s370-tk5-main-window.png");
                image!.Save(path);
                TestContext.Out.WriteLine("SCREENSHOT tk5 -> " + path);
                Assert.That(mvs, Is.True, "MVS wrote IEA101A to the 3215");
                Control screenControl = ConsoleScreen(window);
                int screenLit = 0;
                bool shown = PumpUntil(() =>
                {
                    Bitmap? now = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                    global::Avalonia.Point o = global::Avalonia.VisualExtensions.TranslatePoint(screenControl, new global::Avalonia.Point(0, 0), window) ?? default;
                    screenLit = now == null ? 0 : LitPixels(now, new global::Avalonia.PixelRect((int)o.X, (int)o.Y, (int)screenControl.Bounds.Width, (int)screenControl.Bounds.Height));
                    if (screenLit > 4500) now!.Save(path);
                    return screenLit > 4500;
                }, 10000);
                TestContext.Out.WriteLine("lit pixels on the screen with MVS text: " + screenLit);
                Assert.That(shown, Is.True, "the MVS text is drawn on the main screen, more than the description line alone (about 3760 lit)");
            }
            finally
            {
                _shown.Remove(window);
                window.Close();

                // The app does not dispose the machine when it closes (the process ends instead), so
                // the 1403's hardcopy.log stays open; dispose it here so the temporary root can go.
                (window.HostForTests.Engine.CurrentMachine as IDisposable)?.Dispose();
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
            }
        }

        /// <summary>
        /// machine.start in a script run while the window is already open: the console at 009 gets its
        /// tab, the Display tab shows the panel; a machine.switch replaces the tab.
        /// </summary>
        [AvaloniaTest]
        public void Machine_start_in_an_open_window_gives_the_console_its_tab()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-start-open");
            string script = System.IO.Path.Combine(temp.Path, "start.cli");
            System.IO.File.WriteAllText(script, "machine.start s370-generic\n");
            MainWindow window = new MainWindow(); _shown.Add(window);
            try
            {
                window.Show();
                Assert.That(window.HostForTests.RunScript(script), Is.True, window.HostForTests.ReadRecentOutput(20));
                Assert.That(PumpUntil(() => ConsoleTab(window) != null, 10000), Is.True, "the console at 009 has its own tab");
                Assert.That(PumpUntil(() => ((ViewModels.MainWindowViewModel)window.DataContext!).DisplayPanel.IsShowingPanel, 5000), Is.True, "the Display tab shows the panel");
                object? first = window.HostForTests.Engine.CurrentMachine;
                Assert.That(window.HostForTests.RunCommand("machine.switch s360-generic"), Is.True, window.HostForTests.ReadRecentOutput(20));
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Not.SameAs(first), "precondition: a new machine");
                Assert.That(PumpUntil(() => ReferenceEquals(ConsoleTab(window)?.Port, window.HostForTests.Terminals.Port(0)), 10000), Is.True, "the tab is the new machine's console");
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).Docking.TerminalTabs.Count, Is.EqualTo(window.HostForTests.Terminals.Count), "no tab of the old machine is left");
            }
            finally
            {
                _shown.Remove(window);
                window.Close();
                (window.HostForTests.Engine.CurrentMachine as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// The real start path for Ronny's TK5 run (2026-12-02): <c>retrocore --script
        /// tk5-boot.cli</c> with no <c>--machine</c>. The window runs the script while it is built,
        /// the script's machine.start names the volumes relative to the media folder
        /// (<c>tk5-run/tk5res.390</c>), and the debugger listener is on as in his preferences. The
        /// machine must be attached and stay attached, and MVS's first message must reach the
        /// 3215. Copies of the volumes, in a temporary root laid out like the real one. Long, so
        /// explicit.
        /// </summary>
        [AvaloniaTest]
        [Explicit]
        public void Tk5_script_given_at_start_attaches_and_boots()
        {
            string s370 = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroCore", "Machines", "S370");
            string source = System.IO.Path.Combine(s370, "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            Assert.That(System.IO.Directory.Exists(source), Is.True, "the TK5 volumes are not at " + source);
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-tk5-start");
            string media = System.IO.Path.Combine(temp.Path, "Machines", "S370", "Media", "tk5-run");
            System.IO.Directory.CreateDirectory(media);
            string[] files = System.IO.Directory.GetFiles(source);
            for (int i = 0; i < files.Length; i++) System.IO.File.Copy(files[i], System.IO.Path.Combine(media, System.IO.Path.GetFileName(files[i])));
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(media, "hardcopy.log"), Array.Empty<byte>());

            // Ronny's tk5-boot.cli as he wrote it (paths relative to the media folder), plus
            // panel.window. Written here, never copied: his copy may name his real volumes.
            string script = System.IO.Path.Combine(media, "tk5-boot.cli");
            System.IO.File.WriteAllText(script, Tk5Script);

            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            MainWindow window = new MainWindow(null, script); _shown.Add(window);
            try
            {
                TestContext.Out.WriteLine("command output after the constructor: " + Environment.NewLine + window.HostForTests.ReadRecentOutput(60));
                window.Show();
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.InstanceOf<S370MachineBase>(), "the script's machine.start attached the S/370");
                S370MachineBase m = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;

                // panel.window ran while the window was being built: the panel's tab is in front once
                // the window shows, with no second copy in a window of its own.
                Assert.That(PumpUntil(() => PanelInFront(window), 5000), Is.True, "the script's panel.window has the panel's tab in front");
                Assert.That(window.OperatorPanelWindowForTests, Is.Null, "no second copy");
                ConsoleScreen(window);
                Assert.That(PumpUntil(() => !PanelInFront(window), 5000), Is.True, "precondition: the console tab is in front");

                // View, Operator Panel.
                ((ViewModels.MainWindowViewModel)window.DataContext!).OpenOperatorPanelCommand.Execute(null);
                Assert.That(PumpUntil(() => PanelInFront(window), 5000), Is.True, "View, Operator Panel brought the panel's tab to the front");

                // MVS's first message, answered by the script's auto-reply, must be on the main screen.
                Control screen = ConsoleScreen(window);
                int bannerLit = 0;
                PumpUntil(() => (bannerLit = ScreenLit(window, screen)) > 500, 10000);
                bool booted = PumpUntil(() => ConsoleTab(window)?.Port is RetroCore.Abstractions.Machines.Console.IConsoleHistory h && HistoryText(h).Contains("IEA101A"), 180000);
                TestContext.Out.WriteLine("still attached " + ReferenceEquals(window.HostForTests.Engine.CurrentMachine, m) + ", stop mode " + m.S370.StopMode + ", run state " + m.RunState);
                TestContext.Out.WriteLine("console text: " + Environment.NewLine + HistoryText((RetroCore.Abstractions.Machines.Console.IConsoleHistory)ConsoleTab(window)!.Port));
                Assert.That(booted, Is.True, "IEA101A reached the console the screen shows");
                int lit = 0;
                // The IEA101A line measures 989 lit pixels on this screen (2026-12-02).
                bool drawn = PumpUntil(() => (lit = ScreenLit(window, screen)) > bannerLit + 500, 10000);
                Bitmap? image = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                string dir = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "s370-tk5-start-main-window.png");
                image!.Save(path);
                TestContext.Out.WriteLine("SCREENSHOT tk5 start -> " + path + " (lit " + lit + ", banner alone " + bannerLit + ")");
                Assert.That(drawn, Is.True, "MVS's text is drawn on the main screen");
            }
            finally
            {
                _shown.Remove(window);
                window.OperatorPanelWindowForTests?.Close();
                window.Close();
                (window.HostForTests.Engine.CurrentMachine as IDisposable)?.Dispose();
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
            }
        }

        // The TK5 boot script of both TK5 tests: volumes relative to the media folder.
        private const string Tk5Script =
                "machine.start s370-generic --args \"--ipl-device=390 --device1=3390:390:tk5-run/tk5res.390 --device2=3390:391:tk5-run/tk5cat.391 --device3=3350:248:tk5-run/page00.248 --device4=3350:249:tk5-run/spool0.249 --device5=3390:290:tk5-run/work01.290 --device6=3390:291:tk5-run/work02.291 --device7=3390:292:tk5-run/work03.292 --device8=3390:293:tk5-run/work04.293 --device9=3390:298:tk5-run/tk5001.298 --device10=3390:299:tk5-run/tk5002.299 --device11=3380:380:tk5-run/int001.380 --device12=3390:190:tk5-run/tso001.190 --device13=3390:191:tk5-run/tso002.191 --device14=3390:192:tk5-run/tso003.192 --device15=1403:30E:tk5-run/hardcopy.log\"\n"
                + "console.auto-reply add 3215-009 \"IEA101A\" \"\"\n"
                + "console.auto-reply add 3215-009 \"IEA305A\" \"\"\n"
                + "panel.press load\n"
                + "panel.window\n";

        // Whether the drawn panel is the front tab of its dock and on screen.
        private static bool PanelInFront(MainWindow window)
        {
            ViewModels.DisplayPanelViewModel display = ((ViewModels.MainWindowViewModel)window.DataContext!).DisplayPanel;
            return display.IsShowingPanel && display.Owner is Dock.Model.Core.IDock dock
                && ReferenceEquals(dock.ActiveDockable, display) && display.Panel.IsEffectivelyVisible;
        }

        // The terminal tab of the machine's first console (the 3215 at 009), or null.
        private static ViewModels.TerminalTabViewModel? ConsoleTab(MainWindow window)
        {
            if (window.HostForTests.Engine.CurrentMachine is not S370MachineBase m || m.Consoles.Count == 0) return null;
            string? name = m.Consoles[0].Name;
            System.Collections.Generic.IReadOnlyList<ViewModels.TerminalTabViewModel> tabs = ((ViewModels.MainWindowViewModel)window.DataContext!).Docking.TerminalTabs;
            for (int i = 0; i < tabs.Count; i++)
            {
                if (string.Equals(tabs[i].Port.Name, name, StringComparison.Ordinal)) return tabs[i];
            }

            return null;
        }

        // Brings the console tab to the front, as a click on its title does, and returns its screen.
        private static Control ConsoleScreen(MainWindow window)
        {
            ViewModels.TerminalTabViewModel? tab = null;
            Assert.That(PumpUntil(() => (tab = ConsoleTab(window)) != null, 10000), Is.True, "the console at 009 has its own tab");
            ((ViewModels.MainWindowViewModel)window.DataContext!).Docking.SetActiveDockable(tab!);
            Assert.That(PumpUntil(() => tab!.Surface.IsVisible && tab.Surface.Bounds.Width > 0, 5000), Is.True, "the console tab's screen shows once the tab is in front");
            return tab!.Surface;
        }

        // Lit pixels inside a screen control.
        private static int ScreenLit(MainWindow window, Control screen)
        {
            Bitmap? now = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
            global::Avalonia.Point o = global::Avalonia.VisualExtensions.TranslatePoint(screen, new global::Avalonia.Point(0, 0), window) ?? default;
            return now == null ? 0 : LitPixels(now, new global::Avalonia.PixelRect((int)o.X, (int)o.Y, (int)screen.Bounds.Width, (int)screen.Bounds.Height));
        }

        // The text a console has shown so far, from its history.
        private static string HistoryText(RetroCore.Abstractions.Machines.Console.IConsoleHistory history)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            history.ReplayHistory(b => text.Append((char)b));
            return text.ToString();
        }

        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type _pin = typeof(System370Machine);
    }
}
