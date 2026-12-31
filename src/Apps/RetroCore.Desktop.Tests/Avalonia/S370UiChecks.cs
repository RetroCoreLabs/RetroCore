//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The window checks shared by <see cref="S360UiTests"/> and <see cref="S370UiTests"/>: each
    /// runs once for <c>s360-generic</c> and once for <c>s370-generic</c>, and checks what a person
    /// sees in the window app.
    /// </summary>
    internal static class S370UiChecks
    {
        /// <summary>A lamp drawn at least this bright (of 65535) counts as lit on the drawn panel.</summary>
        private const int LitBrightness = 32768;

        /// <summary>
        /// Start as <c>retrocore --machine &lt;id&gt;</c>: the console screen shows the machine's
        /// description, the machine runs, the Display tab shows the model's keys
        /// and lamps, the toolbar none.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="system370">True for the System/370.</param>
        public static void StartShowsDescriptionAndPanel(S370UiSession ui, bool system370)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "--machine starts the machine: run state Running");

            MachineAttribute? meta = m.GetDescription();
            Assert.That(meta, Is.Not.Null, "the machine has its [Machine] description");
            string head = "[" + meta!.DisplayName + " - " + meta.Description!.Substring(0, 20);
            bool shown = ui.WaitScreenContains(head, 10000);
            int lit = ui.WaitLitScreen("01-start", "Main window after --machine, console tab in front: the console at 009", 500, 10000);
            ui.Report.ScreenText("Console screen at start", ui.ScreenText());
            ui.Report.Measure("Machine description on the console screen", head + "...", shown ? "shown" : "not shown", shown);
            ui.Report.Measure("Lit pixels on the machine screen", "> 500", lit.ToString(), lit > 500);
            Assert.That(shown, Is.True, "the console screen shows the machine description '" + head + "...'; screen text:\n" + ui.ScreenText());
            Assert.That(lit, Is.GreaterThan(500), "the description is drawn: lit pixels on the machine screen");

            // Ronny's layout (2026-12-02): the operator panel is this machine's main display, so the
            // Display tab shows the drawn panel, live; the console at 009 has its own tab.
            Assert.That(ui.ViewModel.DisplayPanel.IsShowingPanel, Is.True, "the Display tab shows the drawn operator panel");
            Assert.That(ui.ConsoleTab(), Is.Not.Null, "the console at 009 has its own tab; tabs: " + ui.TabTitles());
            int panelLit = ui.CaptureDisplayTab("01-display-tab-panel", "Main window after --machine, Display tab in front: the drawn operator panel");
            ui.Report.Measure("Lit pixels of the drawn panel in the Display tab", "> 5000", panelLit.ToString(), panelLit > 5000);
            Assert.That(panelLit, Is.GreaterThan(5000), "the drawn panel is drawn in the Display tab, not an empty or black tab");

            // The status bar's fps is the panel's own picture rate while the panel is shown.
            bool fps = S370UiSession.PumpUntil(() => ui.ViewModel.DisplayPanel.Panel.CurrentFps > 0 && !ui.ViewModel.MetricsText.Contains(" 0.0 fps", StringComparison.Ordinal), 10000);
            ui.Report.Measure("Status bar frame rate", "above 0.0 fps", ui.ViewModel.MetricsText, fps);
            Assert.That(fps, Is.True, "the status bar shows the panel's frame rate: " + ui.ViewModel.MetricsText);
            Assert.That(ui.ViewModel.SpeedText + ui.ViewModel.MetricsText, Does.StartWith("Full speed").And.Not.Contain(" / "), "a machine at host speed is not compared with a rated clock");

            // A notice takes the Display tab from the panel, and the panel comes back after it.
            Hosting.RetroCoreHost host = ui.Window.HostForTests;
            host.Engine.ShowNotice("Test notice", new[] { "A notice must never be hidden by the panel." });
            Assert.That(S370UiSession.PumpUntil(() => !ui.ViewModel.DisplayPanel.IsShowingPanel, 5000), Is.True, "a notice takes the Display tab");
            host.Engine.ClearNotice();
            Assert.That(S370UiSession.PumpUntil(() => ui.ViewModel.DisplayPanel.IsShowingPanel, 5000), Is.True, "the panel has the Display tab back after the notice");

            // The Display tab has the keys and lamps: nothing on the toolbar (Ronny, 2026-12-02).
            OperatorPanelStrip strip = ui.Window.OperatorPanelForTests;
            Assert.That(strip.IsVisible, Is.False, "the toolbar shows no Operator panel strip");
            Assert.That(strip.Children.Count, Is.EqualTo(0), "no key, lamp or PANEL button on the toolbar");
            Controls.OperatorPanelControl panel = ui.ViewModel.DisplayPanel.Panel.Panel;
            string[] keys = { "load", "start", "interrupt", "stop", "system-reset" };
            for (int i = 0; i < keys.Length; i++) Assert.That(Find(panel, keys[i]), Is.Not.Null, keys[i] + " on the drawn panel");

            // Power-on leaves the CPU in the stopped state until LOAD or START (GA22-7000-4 page 52,
            // "Summary of Reset Action", Power On Reset: CPU state S; page 53 "CPU Power-On Reset"),
            // and the MANUAL lamp shows the stopped state. The machine itself runs (channels, timers).
            Assert.That(S370UiSession.PumpUntil(() => panel.DrawnBrightness("manual", 0) >= LitBrightness, 3000), Is.True, "MANUAL lamp drawn lit after power-on: the CPU is stopped until LOAD or START");

            // RESTART and STORE STATUS are System/370 keys (s370-operator-panels-research.md 2.2;
            // GA22-7000-4 pages 246-247); the System/360 has neither (A22-6821-7 pages 124-126).
            if (system370)
            {
                Assert.That(Find(panel, "restart"), Is.Not.Null, "S/370: RESTART key on the drawn panel");
                Assert.That(Find(panel, "store-status"), Is.Not.Null, "S/370: STORE STATUS key on the drawn panel");
            }
            else
            {
                Assert.That(Find(panel, "restart"), Is.Null, "S/360: no RESTART key (System/370 only)");
                Assert.That(Find(panel, "store-status"), Is.Null, "S/360: no STORE STATUS key (System/370 only)");
            }
        }

        /// <summary>
        /// A program writes HELLO to the 3215 at 009 and enters the wait state: HELLO is on the
        /// screen while it runs and still there after it waits.
        /// </summary>
        /// <param name="ui">The window.</param>
        public static void HelloIsOnTheScreen(S370UiSession ui)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "precondition: the machine runs");
            int before = ui.WaitLitScreen("02-before-hello", "The screen before the program runs", 500, 10000);

            ui.PutProgram(S370UiSession.HelloThenWait());
            bool printed = S370UiSession.PumpUntil(() => ui.Printed().Contains("HELLO", StringComparison.Ordinal), 10000);
            bool shown = ui.WaitScreenContains("HELLO", 10000);
            int lit = ui.WaitLitScreen("02-hello", "HELLO written by the program", before + 50, 10000);
            ui.Report.ScreenText("Console screen after the program wrote HELLO", ui.ScreenText());
            ui.Report.Measure("3215 at 009 sent HELLO", "HELLO", printed ? "HELLO" : ui.Printed(), printed);
            ui.Report.Measure("HELLO on the screen", "shown", shown ? "shown" : "not shown", shown);
            Assert.That(printed, Is.True, "the 3215 at 009 sent HELLO (it sent: '" + ui.Printed() + "')");
            Assert.That(shown, Is.True, "HELLO is on the console screen; screen text:\n" + ui.ScreenText());

            // The program ends in a disabled wait: the drawn WAIT lamp is the signal.
            bool waiting = WaitLamp(ui, "wait", true, 10000);
            ui.Report.Measure("WAIT lamp after the program's LPSW of a wait PSW", "lit", waiting ? "lit" : "dark", waiting);
            Assert.That(waiting, Is.True, "the WAIT lamp lights when the program loads its wait PSW; " + CpuState(ui));
            ui.Report.Measure("Lit pixels after HELLO", "> " + before + " (the screen before)", lit.ToString(), lit > before);
            Assert.That(lit, Is.GreaterThan(before), "HELLO adds lit pixels to the screen (HELLO is in the terminal's text but must also be drawn)");
            bool still = ui.WaitScreenContains("HELLO", 2000);
            ui.CaptureScreen("02-hello-wait", "HELLO still on the screen while the CPU waits");
            Assert.That(still, Is.True, "HELLO stays on the screen after the program enters the wait state");
        }

        /// <summary>
        /// Typing in the console tab reaches the 3215 read: the program echoes the typed line back
        /// as "GOT:" and the line, and it is on the screen.
        /// </summary>
        /// <param name="ui">The window.</param>
        public static void TypingReachesTheRead(S370UiSession ui)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "precondition: the machine runs");
            ui.PutProgram(S370UiSession.EchoProgram());
            Assert.That(ui.WaitScreenContains("HELLO", 10000), Is.True, "the program's HELLO is on the screen before typing; printed: '" + ui.Printed() + "'");

            int before = ui.CaptureScreen("03-before-typing", "The program's HELLO, waiting for a typed line");

            // Type as a person does: the console tab in front has the keyboard, keys go to the 3215
            // (DockFactory.OnFrontTerminalChanged points the engine's typed keys at its port).
            ui.ShowConsoleTab();
            ui.ConsoleTab()!.Surface.Focus();
            ui.Window.KeyTextInput("ABC");
            ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            ui.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            bool echoed = ui.WaitScreenContains("GOT:ABC", 10000);
            int lit = ui.WaitLitScreen("03-echo", "The program echoed the typed line ABC as GOT:ABC", before + 20, 10000);
            ui.Report.Step("typed ABC and Enter on the machine screen", echoed ? "GOT:ABC on the screen" : "no GOT:ABC on the screen", null);
            ui.Report.ScreenText("Console screen after typing", ui.ScreenText());
            Assert.That(echoed, Is.True, "the typed line reached the 3215 read and the echo is in the screen text; 3215 sent: '" + ui.Printed() + "'; screen:\n" + ui.ScreenText());
            ui.Report.Measure("Lit pixels after the echo", "> " + before + " (before typing)", lit.ToString(), lit > before);
            Assert.That(lit, Is.GreaterThan(before), "the echo GOT:ABC is drawn: more lit pixels than before typing");
        }

        /// <summary>
        /// View, Operator Panel and panel.window open the drawn panel: visible, drawn, with the model's keys,
        /// lamps and switches; SYSTEM RESET, START and STOP pressed in it change the lamps.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="system370">True for the System/370.</param>
        public static void DrawnPanelWorks(S370UiSession ui, bool system370)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            // The panel is the Display tab, a dockable of the layout. View, Operator Panel and panel.window bring
            // that tab to the front; neither makes a second copy in a window.
            Controls.OperatorPanelView pw = ui.ViewModel.DisplayPanel.Panel;
            OperatorPanelControl panel = pw.Panel;
            ui.ShowConsoleTab();
            Assert.That(S370UiSession.PumpUntil(() => !ui.PanelInFront(), 3000), Is.True, "precondition: the console tab is in front");
            ui.ViewModel.OpenOperatorPanelCommand.Execute(null);
            Assert.That(S370UiSession.PumpUntil(ui.PanelInFront, 5000), Is.True, "View, Operator Panel brings the panel's tab to the front");
            Assert.That(ui.Window.OperatorPanelWindowForTests, Is.Null, "View, Operator Panel opens no second copy");

            ui.ShowConsoleTab();
            Assert.That(S370UiSession.PumpUntil(() => !ui.PanelInFront(), 3000), Is.True, "precondition: the console tab is in front again");
            ui.Window.HostForTests.RunCommand("panel.window");
            Assert.That(S370UiSession.PumpUntil(ui.PanelInFront, 5000), Is.True, "panel.window brings the panel's tab to the front");
            Assert.That(ui.Window.OperatorPanelWindowForTests, Is.Null, "panel.window opens no second copy");

            int drawn = 0;
            S370UiSession.PumpUntil(() => (drawn = ui.CaptureDisplayTab("04-panel", "The drawn operator panel")) > 5000, 5000);
            Assert.That(drawn, Is.GreaterThan(5000), "the panel is drawn, not an empty or black tab");
            Assert.That(panel.Layout, Is.Not.Null, "the panel has the machine's layout");

            string[] common = { "system", "manual", "wait", "test", "load-light", "system-reset", "stop", "start", "load", "interrupt", "set-ic", "store", "display", "load-unit1", "load-unit2", "load-unit3", "instruction-address" };
            for (int i = 0; i < common.Length; i++) Assert.That(Find(panel, common[i]), Is.Not.Null, "the panel has " + common[i]);

            // Differences from s370-operator-panels-research.md: RESTART and STORE STATUS are
            // System/370 keys (2.2); LOAD UNIT on the 360 has a leftmost dial of 0-7 (11-bit
            // address, A22-6821-7 page 124), on the 370 three hex digits (GA22-7000-4 page 246).
            OperatorRotary? dial = Find(panel, "load-unit1") as OperatorRotary;
            Assert.That(dial, Is.Not.Null, "the leftmost LOAD UNIT dial is a rotary switch");
            if (system370)
            {
                Assert.That(Find(panel, "restart"), Is.Not.Null, "S/370 panel: RESTART key");
                Assert.That(Find(panel, "store-status"), Is.Not.Null, "S/370 panel: STORE STATUS key");
                Assert.That(dial!.Positions.Length, Is.EqualTo(16), "S/370: leftmost LOAD UNIT dial 0-F");
            }
            else
            {
                Assert.That(Find(panel, "restart"), Is.Null, "S/360 panel: no RESTART key (System/370 only, research 2.2)");
                Assert.That(Find(panel, "store-status"), Is.Null, "S/360 panel: no STORE STATUS key (System/370 only, research 2.2)");
                Assert.That(dial!.Positions.Length, Is.EqualTo(8), "S/360: leftmost LOAD UNIT dial 0-7 (research 2.1, A22-6821-7 page 124)");
            }

            // WAIT lamp: the HELLO program ends in a wait PSW.
            ui.PutProgram(S370UiSession.HelloThenWait());
            bool wait = S370UiSession.PumpUntil(() => panel.DrawnBrightness("wait", 0) >= LitBrightness, 10000);
            ui.Report.Measure("Drawn WAIT lamp after a wait PSW", ">= " + LitBrightness, panel.DrawnBrightness("wait", 0).ToString(), wait);
            Assert.That(wait, Is.True, "the drawn WAIT lamp lights when the CPU waits; " + CpuState(ui));

            // SYSTEM RESET: the CPU stops, MANUAL lights, SYSTEM goes dark.
            panel.Click("system-reset", 0, false);
            bool manual = S370UiSession.PumpUntil(() => panel.DrawnBrightness("manual", 0) >= LitBrightness && panel.DrawnBrightness("system", 0) < LitBrightness, 5000);
            string pic = ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(ui.Window)!, "04-panel-after-system-reset");
            ui.Report.Step("SYSTEM RESET on the drawn panel", "MANUAL " + panel.DrawnBrightness("manual", 0) + ", SYSTEM " + panel.DrawnBrightness("system", 0) + "; status: " + pw.StatusText, pic);
            Assert.That(manual, Is.True, "after SYSTEM RESET the MANUAL lamp is lit and SYSTEM dark; status: " + pw.StatusText);

            // START: the CPU leaves the stopped state, MANUAL goes dark.
            panel.Click("start", 0, false);
            bool started = S370UiSession.PumpUntil(() => panel.DrawnBrightness("manual", 0) < LitBrightness, 5000);
            pic = ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(ui.Window)!, "04-panel-after-start");
            ui.Report.Step("START on the drawn panel", "MANUAL " + panel.DrawnBrightness("manual", 0) + "; status: " + pw.StatusText, pic);
            Assert.That(started, Is.True, "after START the MANUAL lamp is dark; status: " + pw.StatusText);

            // STOP: the CPU stops, MANUAL lights.
            panel.Click("stop", 0, false);
            bool stopped = S370UiSession.PumpUntil(() => panel.DrawnBrightness("manual", 0) >= LitBrightness, 5000);
            pic = ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(ui.Window)!, "04-panel-after-stop");
            ui.Report.Step("STOP on the drawn panel", "MANUAL " + panel.DrawnBrightness("manual", 0) + "; status: " + pw.StatusText, pic);
            Assert.That(stopped, Is.True, "after STOP the MANUAL lamp is lit; status: " + pw.StatusText);

            // Float the tab (the call the dock makes when a tab is dragged out), press keys there,
            // then drop it back in the display dock: the panel is live and clickable all the time.
            ViewModels.DisplayPanelViewModel display = ui.ViewModel.DisplayPanel;
            Docking.DockFactory docking = ui.ViewModel.Docking;
            global::Dock.Model.Core.IDock home = (global::Dock.Model.Core.IDock)display.Owner!;
            global::Dock.Model.Controls.IRootDock root = docking.FindRoot(display, _ => true)!;
            docking.FloatDockable(display);
            Assert.That(root.Windows!.Count, Is.EqualTo(1), "floating the panel tab opens one window");
            Assert.That(home.VisibleDockables!.Contains(display), Is.False, "the panel tab has left the display dock");
            TopLevel? floated = null;
            Assert.That(S370UiSession.PumpUntil(() => (floated = TopLevel.GetTopLevel(pw)) != null && !ReferenceEquals(floated, ui.Window) && ui.PanelInFront(), 5000), Is.True, "the panel is shown in the floating window");
            PressStartAndStop(ui, pw, "floated");
            int floatDrawn = S370UiSession.DrawnPixels(HeadlessWindowExtensions.CaptureRenderedFrame(floated!)!);
            ui.Report.Picture(ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(floated!)!, "04-panel-floated"), "The panel tab floated in its own window");
            Assert.That(floatDrawn, Is.GreaterThan(5000), "the panel is drawn in the floating window");

            // panel.window brings the floated tab forward, still without a second copy.
            ui.Window.HostForTests.RunCommand("panel.window");
            Assert.That(S370UiSession.PumpUntil(ui.PanelInFront, 5000), Is.True, "panel.window with the panel floated: it is in front");
            Assert.That(ReferenceEquals(TopLevel.GetTopLevel(pw), floated), Is.True, "and still in its floating window");
            Assert.That(ui.Window.OperatorPanelWindowForTests, Is.Null, "no second copy with the panel floated");

            // What HostWindowState.Drop uses as the source: the window layout's ActiveDockable (DockBackInTests).
            global::Dock.Model.Core.IDockable source = root.Windows[0].Layout!.ActiveDockable!;
            global::Dock.Model.DockManager manager = new global::Dock.Model.DockManager(new global::Dock.Model.DockService());
            bool done = manager.ValidateDockable(source, home, global::Dock.Model.Core.DragAction.Move, global::Dock.Model.Core.DockOperation.Fill, bExecute: true);
            Assert.That(done, Is.True, "the drop back is accepted");
            Assert.That(home.VisibleDockables.Contains(display), Is.True, "the panel tab is back in the display dock");
            Assert.That(root.Windows.Count, Is.Zero, "the emptied floating window is closed");
            docking.SetActiveDockable(display);
            Assert.That(S370UiSession.PumpUntil(() => ReferenceEquals(TopLevel.GetTopLevel(pw), ui.Window) && ui.PanelInFront(), 5000), Is.True, "the panel is shown in the main window again");
            PressStartAndStop(ui, pw, "docked-back");
            Assert.That(ui.CaptureDisplayTab("04-panel-docked-back", "The panel tab docked back"), Is.GreaterThan(5000), "the panel is drawn after docking back");
        }

        /// <summary>
        /// START then STOP on the panel: the lamps follow, the machine is sampled for this view
        /// (it counts as a watcher), and new pictures keep coming with nobody clicking.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="view">The panel view.</param>
        /// <param name="where">Where the panel is, for the report.</param>
        private static void PressStartAndStop(S370UiSession ui, Controls.OperatorPanelView view, string where)
        {
            Assert.That(ui.Machine.PanelValues.Watched, Is.True, where + ": the machine publishes for the panel");
            view.Panel.Click("start", 0, false);
            bool started = S370UiSession.PumpUntil(() => view.Panel.DrawnBrightness("manual", 0) < LitBrightness, 5000);
            ui.Report.Step("START, panel " + where, "MANUAL " + view.Panel.DrawnBrightness("manual", 0) + "; status: " + view.StatusText, null);
            Assert.That(started, Is.True, where + ": START turns MANUAL dark; status: " + view.StatusText);
            bool fps = S370UiSession.PumpUntil(() => view.CurrentFps > 0, 5000);
            Assert.That(fps, Is.True, where + ": new panel pictures keep coming");
            view.Panel.Click("stop", 0, false);
            bool stopped = S370UiSession.PumpUntil(() => view.Panel.DrawnBrightness("manual", 0) >= LitBrightness, 5000);
            Assert.That(stopped, Is.True, where + ": STOP lights MANUAL; status: " + view.StatusText);
        }

        /// <summary>
        /// Every toolbar button shown for the machine does what it says: Configure opens the
        /// settings window with the device list, Reset stops the CPU, Power Off keeps the machine
        /// switched off, Power On runs it again, Console opens the command console, Debugger opens.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="system370">True for the System/370.</param>
        public static void ToolbarButtonsWork(S370UiSession ui, bool system370)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "precondition: the machine runs");
            ViewModels.MainWindowViewModel vm = ui.ViewModel;
            List<Button> shown = VisibleCommandButtons(ui.Window, vm);
            string names = string.Empty;
            for (int i = 0; i < shown.Count; i++) names += NameOf(vm, shown[i].Command!) + " ";
            ui.Report.Note("Toolbar buttons shown: " + names);
            TestContext.Out.WriteLine("toolbar buttons shown: " + names);
            string[] needed = { "Configure", "Reset", "PowerCycle", "PowerOff", "Console", "Debugger" };
            for (int i = 0; i < needed.Length; i++) Assert.That(names, Does.Contain(needed[i] + " "), "the toolbar shows " + needed[i]);

            for (int i = 0; i < shown.Count; i++)
            {
                string name = NameOf(vm, shown[i].Command!)!;
                if (name == "PowerOff" || name == "PowerOn" || name == "Reset" || name == "PowerCycle") continue;
                ClickAndCheck(ui, shown[i], name);
            }

            // Reset and Power Cycle are the machine's power-on reset (S370Model.ApplyPowerOnReset):
            // on the System/370 initial CPU reset sets the PSW to zero (GA22-7000-4 pages 50-51),
            // so a CPU left waiting by a wait PSW is no longer waiting - the WAIT lamp goes out;
            // on the System/360 system reset stops the CPU (A22-6821-8 pages 122-123) - MANUAL lights.
            string[] resets = { "Reset", "PowerCycle" };
            for (int r = 0; r < resets.Length; r++)
            {
                ui.PutProgram(S370UiSession.HelloThenWait());
                Assert.That(WaitLamp(ui, "wait", true, 10000), Is.True, "precondition for " + resets[r] + ": the program leaves the CPU waiting (WAIT lamp lit); " + CpuState(ui));
                Press(Find(shown, vm, resets[r]));
                bool reset = system370
                    ? WaitLamp(ui, "wait", false, 5000)
                    : WaitLamp(ui, "manual", true, 5000);
                ui.CaptureScreen("05-after-" + resets[r].ToLowerInvariant(), "After the toolbar " + resets[r]);
                ui.Report.Measure(resets[r] + ": the CPU is reset", system370 ? "WAIT lamp dark (PSW zero)" : "MANUAL lamp lit (CPU stopped)", reset ? "yes" : "no", reset);
                Assert.That(reset, Is.True, resets[r] + (system370 ? ": the PSW is reset, WAIT lamp dark; " : ": the CPU stops, MANUAL lamp lit; ") + CpuState(ui));
                Assert.That(ui.Window.HostForTests.Engine.CurrentMachine, Is.SameAs(m), resets[r] + " keeps the same machine");
            }

            // Power Off: the machine stays selected, switched off.
            Press(Find(shown, vm, "PowerOff"));
            Assert.That(S370UiSession.PumpUntil(() => ui.Window.IsPoweredOff, 5000), Is.True, "Power Off switches the machine off");
            Assert.That(ui.Window.HostForTests.Engine.CurrentMachine, Is.InstanceOf<S370MachineBase>(), "Power Off keeps the machine selected");
            ui.CaptureWindow("05-powered-off", "After Power Off");

            // Power On is now on the toolbar and runs it again.
            List<Button> after = VisibleCommandButtons(ui.Window, vm);
            Button? on = Find(after, vm, "PowerOn");
            Assert.That(on, Is.Not.Null, "Power On shows once the machine is off");
            Press(on!);
            Assert.That(S370UiSession.PumpUntil(() => !ui.Window.IsPoweredOff && ui.Window.HostForTests.Engine.CurrentMachine is S370MachineBase, 10000) && S370UiSession.WaitRuns(ui.Machine, 10000), Is.True, "Power On runs the machine again");
            int lit = ui.WaitLitScreen("05-powered-on", "After Power On", 500, 10000);
            Assert.That(lit, Is.GreaterThan(500), "after Power On the screen shows the console again");
        }

        /// <summary>
        /// Every drawn control that has no effect now: drawn unlike itself when it works, a click on
        /// it asks for nothing, its tooltip says why and the cursor is not the hand; live, so the
        /// state follows the CPU. Pictures of the panel stopped and running.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="panelSetting">The panel setting.</param>
        public static void InactiveControls(S370UiSession ui, string panelSetting)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Hosting.RetroCoreHost host = ui.Window.HostForTests;
            host.Engine.Invoke(() =>
            {
                m.ConfigureFromArgs(new[] { "--panel=" + panelSetting });

                // BC 15,X'200': running for ever once START is pressed.
                m.MainStorage[0x200] = 0x47;
                m.MainStorage[0x201] = 0xF0;
                m.MainStorage[0x202] = 0x02;
                m.S370.Registers.PC = 0x200;
            });
            Controls.OperatorPanelView view = ui.ViewModel.DisplayPanel.Panel;
            Controls.OperatorPanelControl panel = view.Panel;
            Assert.That(S370UiSession.PumpUntil(() => ReferenceEquals(panel.Elements, m.OperatorPanel) && ui.CaptureDisplayTab("09-inactive-stopped-" + panelSetting, "Stopped: START works, STOP has no effect") > 5000, 5000), Is.True, "the panel is drawn");
            Dictionary<string, string> stopped = DrawnKeys(ui, view);
            string inactiveStopped = CheckInactive(ui, panel, "stopped");

            host.Engine.Invoke(() => host.RunCommand("panel.press start"));
            Assert.That(S370UiSession.PumpUntil(() => !m.S370.Stopped, 5000), Is.True, "the program runs");
            ui.CaptureDisplayTab("09-inactive-running-" + panelSetting, "Running: STOP works, START, SET IC, STORE and DISPLAY have no effect");
            Dictionary<string, string> running = DrawnKeys(ui, view);
            string inactiveRunning = CheckInactive(ui, panel, "running");
            ui.Report.ScreenText("No effect while stopped", inactiveStopped);
            ui.Report.ScreenText("No effect while running", inactiveRunning);
            TestContext.Out.WriteLine(m.PanelLayout!.Title + "\nSTOPPED\n" + inactiveStopped + "RUNNING\n" + inactiveRunning);

            string[] changes = { "start", "stop", "set-ic", "store", "display" };
            for (int i = 0; i < changes.Length; i++)
            {
                Assert.That(running[changes[i]], Is.Not.EqualTo(stopped[changes[i]]), changes[i] + " is drawn differently when it has no effect");
            }

            Assert.That(running["system-reset"], Is.EqualTo(stopped["system-reset"]), "SYSTEM RESET always works and looks the same");
        }

        /// <summary>
        /// The panel at full size, stopped and running a loop that loads a word: the lamps of the
        /// storage rows are dark while stopped and glow while the program runs.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="panelSetting">The panel setting.</param>
        public static void PanelStoppedAndRunning(S370UiSession ui, string panelSetting)
        {
            S370MachineBase m = ui.Machine;
            Hosting.RetroCoreHost host = ui.Window.HostForTests;
            Controls.OperatorPanelControl panel = ui.ViewModel.DisplayPanel.Panel.Panel;
            host.Engine.Invoke(() =>
            {
                m.ConfigureFromArgs(new[] { "--panel-sample=100" });
                byte[] code = { 0x58, 0x10, 0x20, 0x00, 0x8B, 0x10, 0x00, 0x01, 0x47, 0xF0, 0x02, 0x00 };
                code.CopyTo(m.MainStorage, 0x200);
                byte[] word = { 0x5A, 0x3C, 0x96, 0x0F };
                word.CopyTo(m.MainStorage, 0x1234);
                m.S370.Registers.SetGeneral(2, 0x1234);
                m.S370.Registers.PC = 0x200;
                if (panelSetting == "360-65")
                {
                    host.RunCommand("panel.set roller-select1 2");
                    host.RunCommand("panel.set roller-select4 1");
                    host.RunCommand("panel.set roller-select5 3");
                }
                else if (panelSetting == "360-50")
                {
                    host.RunCommand("panel.set roller-select1 6");
                    host.RunCommand("panel.set roller-select2 5");
                    host.RunCommand("panel.set roller-select3 5");
                    host.RunCommand("panel.set roller-select4 3");
                }
            });
            double wide = ui.Window.Width, high = ui.Window.Height;
            ui.Window.Width = panel.Layout!.Width + 60;
            ui.Window.Height = panel.Layout.Height + 260;
            string row = panelSetting == "360-65" ? "roller5" : "storage-data";
            int lamp = panelSetting == "360-65" ? 20 : panelSetting == "360-50" ? 34 : 31;
            S370UiSession.PumpUntil(() => panel.Bounds.Width > panel.Layout.Width * 0.95, 3000);
            Assert.That(ui.CaptureDisplayTab("11-" + panelSetting + "-stopped", "Stopped, full size"), Is.GreaterThan(5000));
            if (panelSetting != "360-65") Assert.That(panel.DrawnBrightness(row, lamp), Is.EqualTo(0), "stopped, nothing sampled");
            host.Engine.Invoke(() => host.RunCommand("panel.press start"));
            Assert.That(S370UiSession.PumpUntil(() => panel.DrawnBrightness(row, lamp) > 1000 && panel.DrawnBrightness("manual", 0) == 0, 8000), Is.True, "lamp " + lamp + " of " + row + " glows while the program runs");
            ui.CaptureDisplayTab("11-" + panelSetting + "-running", "Running a load and shift loop, full size");
            host.Engine.Invoke(() => host.RunCommand("panel.press stop"));
            ui.Window.Width = wide;
            ui.Window.Height = high;
        }

        /// <summary>
        /// Two consoles, each with its own keys under its tab and in its own group under the drawn
        /// panel: REQUEST gives attention on that console only, END and CANCEL end a typed line, NOT
        /// READY and READY work, a key with no effect is disabled with the reason as tooltip, and the
        /// bar goes with the tab.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="model">The console model, 3215 or 1052.</param>
        public static void ConsoleKeysWork(S370UiSession ui, string model)
        {
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            Hosting.RetroCoreHost host = ui.Window.HostForTests;
            host.RunCommand("machine.switch " + m.GetDescription()!.Id + " --args \"--device0=" + model + ":009 --device1=" + model + ":01F\"");
            Assert.That(S370UiSession.PumpUntil(() => ui.Machine.Consoles.Count == 2 && ui.ConsoleTab() != null && ui.ViewModel.Docking.TerminalTabs.Count == 2, 10000), Is.True, "a tab per console: " + ui.TabTitles() + "; " + host.ReadRecentOutput(12) + "; consoles " + ui.Machine.Consoles.Count + " terminals " + host.Terminals.Count);
            m = ui.Machine;

            ViewModels.TerminalTabViewModel tab = ui.ConsoleTab()!;
            ViewModels.TerminalTabViewModel other = ReferenceEquals(ui.ViewModel.Docking.TerminalTabs[0], tab) ? ui.ViewModel.Docking.TerminalTabs[1] : ui.ViewModel.Docking.TerminalTabs[0];
            bool has1052 = model == "1052";
            Assert.That(tab.KeyBar.KeyCount, Is.EqualTo(has1052 ? 4 : 5), "REQUEST, END, CANCEL, READY" + (has1052 ? string.Empty : ", NOT READY"));
            Assert.That(other.KeyBar.KeyCount, Is.EqualTo(tab.KeyBar.KeyCount), "the other console has its own");
            ui.ShowConsoleTab();
            Assert.That(S370UiSession.PumpUntil(() => tab.KeyBar.IsEffectivelyVisible && tab.KeyBar.Bounds.Height > 10, 5000), Is.True, "the key bar is on screen under the terminal");
            ui.CaptureWindow("10-console-tab-keys", "The console tab with its key bar, nothing typed");

            global::RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard? first = DeviceOf(m, tab.Port), second = DeviceOf(m, other.Port);
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            int[] requests = new int[2];
            first!.StatusPendingRaised += (_, s) => { if ((s & global::RetroCore.Buses.S370Channel.S370UnitStatus.Attention) != 0) requests[0]++; };
            second!.StatusPendingRaised += (_, s) => { if ((s & global::RetroCore.Buses.S370Channel.S370UnitStatus.Attention) != 0) requests[1]++; };

            CheckDisabled(tab.KeyBar, "end", "Nothing is typed and no read is waiting.");
            CheckDisabled(tab.KeyBar, "cancel", "Nothing is typed and no read is waiting.");
            CheckDisabled(tab.KeyBar, "ready", "The console is ready.");
            PressKey(tab.KeyBar, "request");
            Assert.That(requests, Is.EqualTo(new[] { 1, 0 }), "REQUEST in the tab gives attention on that console only");
            PressKey(other.KeyBar, "request");
            Assert.That(requests, Is.EqualTo(new[] { 1, 1 }), "the other tab's REQUEST is the other console's");

            // Only there: the Display tab has no console keys (Ronny, 2026-12-02).
            ui.ShowDisplayTab();
            Controls.OperatorPanelView view = ui.ViewModel.DisplayPanel.Panel;
            int bars = 0;
            using (IEnumerator<global::Avalonia.Visual> e = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).GetEnumerator())
            {
                while (e.MoveNext()) if (e.Current is Controls.ConsoleKeyBar) bars++;
            }

            Assert.That(bars, Is.EqualTo(0), "no console keys in the Display tab");
            ui.CaptureWindow("10-display-tab-no-console-keys", "The drawn panel without console keys");
            ui.ShowConsoleTab();

            // A typed line: END ends it, CANCEL throws it away (an asterisk is printed when it is read).
            host.Engine.Invoke(() => tab.Port.TryWriteBytes("ABC"u8));
            S370UiSession.PumpUntil(() => tab.KeyBar.ButtonForTests("end")!.IsEnabled, 3000);
            ui.CaptureWindow("10-console-tab-typed", "A line typed: END and CANCEL work");
            PressKey(tab.KeyBar, "end");
            // END and CANCEL type CR and Esc into the console's input, which reaches the device on the
            // machine thread at its next pass, as every typed key does: wait for that, not a time.
            Assert.That(S370UiSession.PumpUntil(() => first.LineWaiting, 5000), Is.True, "END ended the typed line");
            CheckDisabled(tab.KeyBar, "end", "A finished line already waits for the program to read it.");
            host.Engine.Invoke(() => other.Port.TryWriteBytes("XY"u8));
            S370UiSession.PumpUntil(() => other.KeyBar.ButtonForTests("cancel")!.IsEnabled, 3000);
            PressKey(other.KeyBar, "cancel");
            Assert.That(S370UiSession.PumpUntil(() => second.LineWaiting, 5000), Is.True, "CANCEL ended the typed line");
            CheckDisabled(other.KeyBar, "cancel", "A finished line already waits for the program to read it.");
            if (!has1052)
            {
                PressKey(tab.KeyBar, "not-ready");
                Assert.That(first.Ready, Is.False, "NOT READY");
                CheckDisabled(tab.KeyBar, "not-ready", "The console is not ready.");
                PressKey(tab.KeyBar, "ready");
                Assert.That(first.Ready, Is.True, "READY");
            }

            // The bar goes with the tab, and a machine whose console has no keys shows none.
            ui.Window.SwitchMachine("tdv2215");
            Assert.That(S370UiSession.PumpUntil(() => tab.KeyBar.KeyCount == 0 && !tab.KeyBar.IsVisible, 5000), Is.True, "the old tab's bar is gone");
            ui.Window.SwitchMachine("sun2-120");
            IReadOnlyList<ViewModels.TerminalTabViewModel> tabs = ui.ViewModel.Docking.TerminalTabs;
            for (int i = 0; i < tabs.Count; i++) Assert.That(tabs[i].KeyBar.IsVisible, Is.False, "a console with no keys has no bar");
        }

        /// <summary>The device behind a console port.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="port">The port.</param>
        /// <returns>The device, or null.</returns>
        private static global::RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard? DeviceOf(S370MachineBase m, RetroCore.Abstractions.Machines.Console.IMachineConsole port)
        {
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                if (m.InstalledDevices[i].Device is global::RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard k && k.Console.Name == port.Name) return k;
            }

            return null;
        }

        /// <summary>Click a key as the mouse does.</summary>
        /// <param name="bar">The bar.</param>
        /// <param name="name">The key.</param>
        private static void PressKey(ConsoleKeyBar bar, string name)
        {
            bar.Refresh();
            Button b = bar.ButtonForTests(name)!;
            Assert.That(b.IsEnabled, Is.True, name + " works now; tooltip: " + ToolTip.GetTip(b));
            b.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>Check that a key is inactive and says why.</summary>
        /// <param name="bar">The bar.</param>
        /// <param name="name">The key.</param>
        /// <param name="why">The reason.</param>
        private static void CheckDisabled(ConsoleKeyBar bar, string name, string why)
        {
            bar.Refresh();
            Button b = bar.ButtonForTests(name)!;
            Assert.That(b.IsEnabled, Is.False, name + " has no effect now");
            Assert.That(ToolTip.GetTip(b), Is.EqualTo("No effect now: " + why));
            Assert.That(b.Cursor, Is.Null);
        }

        /// <summary>Check every inactive element of the panel now and list them.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="panel">The panel.</param>
        /// <param name="state">The state, for messages.</param>
        /// <returns>One line per inactive element.</returns>
        private static string CheckInactive(S370UiSession ui, Controls.OperatorPanelControl panel, string state)
        {
            StringBuilder list = new StringBuilder();
            int active = 0;
            for (int i = 0; i < panel.Elements.Count; i++)
            {
                OperatorPanelElement e = panel.Elements[i];
                if (e.X < 0 || (e is not OperatorKey && e is not OperatorSwitch)) continue;
                string? why = e.InactiveReason;
                panel.HoverForTests(e.Name);
                string tip = (string)ToolTip.GetTip(panel)!;
                if (why == null)
                {
                    active++;
                    Assert.That(tip, Is.EqualTo(e.Help), e.Name + " works: the tooltip says what it does");
                    Assert.That(panel.Cursor, Is.Not.Null, e.Name + " works: hand cursor");
                    continue;
                }

                list.Append(e.Label).Append(" (").Append(e.Name).Append("): ").AppendLine(why);
                Assert.That(tip, Is.EqualTo("No effect now: " + why), e.Name + " tooltip, " + state);
                Assert.That(panel.Cursor, Is.Null, e.Name + " has no effect: no hand cursor");
                string? before = panel.LastCommand;
                long lines = ui.Window.HostForTests.ScrollbackCount;
                Assert.That(panel.Click(e.Name, 0, false), Is.Null, e.Name + " has no effect: a click asks for nothing");
                Assert.That(panel.LastCommand, Is.EqualTo(before), "no command");
                Assert.That(ui.Window.HostForTests.ScrollbackCount, Is.EqualTo(lines), "no command ran");
            }

            Assert.That(active, Is.GreaterThan(4), "controls that work, " + state);
            return list.ToString();
        }

        /// <summary>The pixels of every drawn key (its cap without the edge, unlit), as text to compare.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="view">The panel view.</param>
        /// <returns>Key name to pixels.</returns>
        private static Dictionary<string, string> DrawnKeys(S370UiSession ui, Controls.OperatorPanelView view)
        {
            Controls.OperatorPanelControl panel = view.Panel;
            panel.HoverForTests(string.Empty);
            S370UiSession.PumpUntil(() => true, 100);
            Bitmap image = HeadlessWindowExtensions.CaptureRenderedFrame(ui.Window)!;
            double scale = Math.Min(panel.Bounds.Width / panel.Layout!.Width, panel.Bounds.Height / panel.Layout.Height);
            int stride = image.PixelSize.Width * 4;
            byte[] px = new byte[stride * image.PixelSize.Height];
            unsafe
            {
                fixed (byte* p = px)
                {
                    image.CopyPixels(new global::Avalonia.PixelRect(0, 0, image.PixelSize.Width, image.PixelSize.Height), (IntPtr)p, px.Length, stride);
                }
            }

            Dictionary<string, string> result = new Dictionary<string, string>();
            for (int i = 0; i < panel.Elements.Count; i++)
            {
                if (panel.Elements[i] is not OperatorKey key || key.X < 0) continue;
                StringBuilder sb = new StringBuilder();
                double w = key.Width > 0 ? key.Width : 64, h = key.Height > 0 ? key.Height : 44;

                // The cap below the legend: five places, inside the edge.
                for (int k = 0; k < 5; k++)
                {
                    global::Avalonia.Point? at = global::Avalonia.VisualExtensions.TranslatePoint(panel, new global::Avalonia.Point((key.X + (w * (10 + (k * 11)) / 64.0)) * scale, (key.Y + (h * 38 / 44.0)) * scale), ui.Window);
                    int o = ((int)at!.Value.Y * stride) + ((int)at.Value.X * 4);
                    sb.Append(px[o].ToString("X2")).Append(px[o + 1].ToString("X2")).Append(px[o + 2].ToString("X2")).Append(' ');
                }

                result[key.Name] = sb.ToString();
            }

            return result;
        }

        /// <summary>View -> Log Messages opens and shows log lines from the machine.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="machineId">The machine id.</param>
        public static void LogWindowShowsMachineLines(S370UiSession ui, string machineId)
        {
            ui.WaitForMachine();
            ViewModels.MainWindowViewModel vm = ui.ViewModel;
            vm.OpenLogCommand.Execute(null);
            LogWindow? log = null;
            Assert.That(S370UiSession.PumpUntil(() => (log = ui.Owned<LogWindow>()) != null && log.IsVisible, 5000), Is.True, "View -> Log Messages opens the log window");

            // The S/370 log is off until the user switches a part on with s370.log (README "Logging":
            // "off at start and cost nothing while off"; S370LoggingTests
            // With_every_part_off_an_IPL_writes_no_S370_line). That is the same as every other
            // machine: their start-up lines (PcAtMachineBase "BIOS installed", Sun2Machine "Boot
            // PROM loaded", MacIIciMachine "ROM installed") are written at LogLevel.Machine, below
            // the Debug level the host listens at (RetroCoreHost: _logBridge.Subscribe(Debug)), and
            // this window only starts collecting Machine lines when it opens (LogWindow
            // CollectLevel), so start-up lines are not in it for them either. So the check is the
            // one a user makes: switch the machine part on, press a key, see the lines.
            // The switch is process-wide, so it is put back in finally.
            Hosting.RetroCoreHost host = ui.Window.HostForTests;
            string machineName = ui.Machine.GetType().Name;
            string text = string.Empty;
            bool found;
            try
            {
                host.Engine.Invoke(() => host.RunCommand("s370.log machine on"));

                // STOP, not START: started on empty storage the CPU takes program interruptions for
                // ever, and nothing here needs it to run.
                host.Engine.Invoke(() => host.RunCommand("panel.press stop"));
                found = S370UiSession.PumpUntil(() =>
                {
                    text = S370UiSession.AllText(log!);
                    return text.Contains("stop key pressed", StringComparison.Ordinal);
                }, 5000);
            }
            finally
            {
                host.Engine.Invoke(() => host.RunCommand("s370.log all off"));
            }

            Bitmap? shot = HeadlessWindowExtensions.CaptureRenderedFrame(log!);
            string pic = ui.SavePicture(shot!, "06-log-window");
            ui.Report.Picture(pic, "View -> Log Messages");
            ui.Report.ScreenText("Text in the log window", text);
            Assert.That(found, Is.True, "with s370.log machine on, the log window shows the machine's 'stop key pressed' line (" + machineName + ") for " + machineId + "; it shows:\n" + text);
        }

        /// <summary>The CPU's state in words, for a failure message.</summary>
        /// <param name="ui">The window.</param>
        /// <returns>PSW address, wait bit, stopped, run state.</returns>
        private static string CpuState(S370UiSession ui)
        {
            S370MachineBase m = ui.Machine;
            string text = string.Empty;
            ui.Window.HostForTests.Engine.Invoke(() => text = "CPU: PSW address " + m.S370.Registers.PC.ToString("X6") + ", wait bit " + m.S370.Registers.WaitState + ", stopped " + m.S370.Stopped + ", run state " + m.RunState + ", 3215 sent '" + ui.Printed() + "'");
            return text;
        }

        /// <summary>
        /// Waits until a lamp of the drawn panel is lit or dark. The Display tab is brought to the
        /// front: only a panel on screen is drawn.
        /// </summary>
        /// <param name="ui">The window.</param>
        /// <param name="name">The lamp.</param>
        /// <param name="lit">True to wait for lit.</param>
        /// <param name="milliseconds">How long.</param>
        /// <returns>True when it is.</returns>
        internal static bool WaitLamp(S370UiSession ui, string name, bool lit, int milliseconds)
        {
            ui.ShowDisplayTab();
            return S370UiSession.PumpUntil(() => (ui.ViewModel.DisplayPanel.Panel.Panel.DrawnBrightness(name, 0) >= LitBrightness) == lit, milliseconds);
        }

        /// <summary>Finds a panel element by name.</summary>
        /// <param name="panel">The drawn panel.</param>
        /// <param name="name">The name.</param>
        /// <returns>The element, or null.</returns>
        private static OperatorPanelElement? Find(OperatorPanelControl panel, string name)
        {
            IReadOnlyList<OperatorPanelElement> e = panel.Elements;
            for (int i = 0; i < e.Count; i++)
            {
                if (e[i].Name == name) return e[i];
            }

            return null;
        }

        /// <summary>The toolbar's name for a view-model command, or null when it is none of them.</summary>
        /// <param name="vm">The view model.</param>
        /// <param name="c">The command.</param>
        /// <returns>The name.</returns>
        private static string? NameOf(ViewModels.MainWindowViewModel vm, ICommand c)
        {
            if (ReferenceEquals(c, vm.OpenGalleryCommand)) return "Gallery";
            if (ReferenceEquals(c, vm.OpenStorageCommand)) return "Storage";
            if (ReferenceEquals(c, vm.OpenCartridgeCommand)) return "Cartridge";
            if (ReferenceEquals(c, vm.OpenMachineConfigCommand)) return "Configure";
            if (ReferenceEquals(c, vm.SoftResetCommand)) return "Reset";
            if (ReferenceEquals(c, vm.HardResetCommand)) return "PowerCycle";
            if (ReferenceEquals(c, vm.PowerOffCommand)) return "PowerOff";
            if (ReferenceEquals(c, vm.PowerOnCommand)) return "PowerOn";
            if (ReferenceEquals(c, vm.ToggleVirtualKeyboardCommand)) return "VirtualKeyboard";
            if (ReferenceEquals(c, vm.ToggleKeyboardJoystickCommand)) return "KeyboardJoystick";
            if (ReferenceEquals(c, vm.ToggleConsoleCommand)) return "Console";
            if (ReferenceEquals(c, vm.OpenDebuggerCommand)) return "Debugger";
            if (ReferenceEquals(c, vm.ContinueCommand)) return "Continue";
            if (ReferenceEquals(c, vm.CancelPasteCommand)) return "CancelPaste";
            return null;
        }

        /// <summary>The visible buttons of the main window bound to a toolbar command.</summary>
        /// <param name="window">The window.</param>
        /// <param name="vm">The view model.</param>
        /// <returns>The buttons.</returns>
        private static List<Button> VisibleCommandButtons(MainWindow window, ViewModels.MainWindowViewModel vm)
        {
            S370UiSession.PumpUntil(() => false, 200);
            List<Button> all = new List<Button>();
            LogicalTreeSearch.Collect(window, all);
            List<Button> shown = new List<Button>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Command != null && all[i].IsEffectivelyVisible && NameOf(vm, all[i].Command!) != null) shown.Add(all[i]);
            }

            return shown;
        }

        /// <summary>Finds a shown button by its toolbar name.</summary>
        /// <param name="shown">The shown buttons.</param>
        /// <param name="vm">The view model.</param>
        /// <param name="name">The name.</param>
        /// <returns>The button, or null.</returns>
        private static Button? Find(List<Button> shown, ViewModels.MainWindowViewModel vm, string name)
        {
            for (int i = 0; i < shown.Count; i++)
            {
                if (NameOf(vm, shown[i].Command!) == name) return shown[i];
            }

            return null;
        }

        /// <summary>Presses a toolbar button as a click does: runs its command when it is enabled.</summary>
        /// <param name="b">The button.</param>
        private static void Press(Button? b)
        {
            Assert.That(b, Is.Not.Null, "the button is on the toolbar");
            Assert.That(b!.Command!.CanExecute(b.CommandParameter), Is.True, "the button is enabled");
            b.Command.Execute(b.CommandParameter);
        }

        /// <summary>Presses one window-opening toolbar button and checks what it opened.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="b">The button.</param>
        /// <param name="name">Its toolbar name.</param>
        private static void ClickAndCheck(S370UiSession ui, Button b, string name)
        {
            int ownedBefore = ui.Window.OwnedWindows.Count;
            ViewModels.MainWindowViewModel vm = ui.ViewModel;
            switch (name)
            {
                case "Configure":
                {
                    Press(b);
                    MachineConfigWindow? cfg = null;
                    Assert.That(S370UiSession.PumpUntil(() => (cfg = ui.Window.MachineConfigWindowForTests) != null && cfg.IsVisible, 5000), Is.True, "Configure opens the settings window");
                    string text = string.Empty;
                    bool devices = S370UiSession.PumpUntil(() => (text = S370UiSession.AllText(cfg!)).Contains("3215", StringComparison.Ordinal), 5000);
                    string pic = ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(cfg!)!, "05-configure");
                    ui.Report.Picture(pic, "Configure: the settings window");
                    Assert.That(devices, Is.True, "the settings window shows the device list (the 3215 at 009); it shows:\n" + text);
                    cfg!.Close();
                    break;
                }

                case "Console":
                {
                    bool was = vm.IsConsoleDockVisible;
                    Press(b);
                    Assert.That(S370UiSession.PumpUntil(() => vm.IsConsoleDockVisible != was, 3000), Is.True, "Console shows or hides the command console");
                    if (!vm.IsConsoleDockVisible) Press(b);
                    Assert.That(S370UiSession.PumpUntil(() => vm.IsConsoleDockVisible, 3000), Is.True, "Console opens the command console");
                    ui.CaptureWindow("05-console", "Console: the command console docked in the main window");
                    Press(b);
                    S370UiSession.PumpUntil(() => !vm.IsConsoleDockVisible, 3000);
                    break;
                }

                case "Debugger":
                {
                    Press(b);
                    Debugger.Views.DebuggerWindow? dbg = null;
                    Assert.That(S370UiSession.PumpUntil(() => (dbg = ui.Owned<Debugger.Views.DebuggerWindow>()) != null && dbg.IsVisible, 5000), Is.True, "Debugger opens the debugger window");
                    Bitmap? shot = null;
                    int drawn = 0;
                    S370UiSession.PumpUntil(() =>
                    {
                        shot = HeadlessWindowExtensions.CaptureRenderedFrame(dbg!);
                        drawn = shot == null ? 0 : S370UiSession.DrawnPixels(shot);
                        return drawn > 2000;
                    }, 5000);
                    string pic = ui.SavePicture(shot!, "05-debugger");
                    ui.Report.Picture(pic, "Debugger window (" + drawn + " drawn pixels)");
                    Assert.That(drawn, Is.GreaterThan(2000), "the debugger window draws its panels");
                    dbg!.Close();
                    break;
                }

                case "Gallery":
                case "Storage":
                {
                    Press(b);
                    Assert.That(S370UiSession.PumpUntil(() => ui.Window.OwnedWindows.Count > ownedBefore, 5000), Is.True, name + " opens its window");
                    Window opened = ui.Window.OwnedWindows[ui.Window.OwnedWindows.Count - 1];
                    string pic = ui.SavePicture(HeadlessWindowExtensions.CaptureRenderedFrame(opened)!, "05-" + name.ToLowerInvariant());
                    ui.Report.Picture(pic, name + " window");
                    opened.Close();
                    break;
                }

                case "Continue":
                {
                    Press(b);
                    Assert.That(S370UiSession.WaitRuns(ui.Machine, 5000), Is.True, "Continue runs the machine");
                    break;
                }

                default:
                    Assert.Fail("the toolbar shows " + name + " for this machine and no check is written for it");
                    break;
            }
        }
    }
}
