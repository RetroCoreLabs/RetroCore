//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using RetroCore.Hosting.Machines.Shell;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Themes;
using RetroCore.Desktop.ViewModels;

using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The main window in RetroFrame's frame: the machine list, the bottom row, the Settings tab, the
    /// question on exit and the window's <c>ui.*</c> commands.
    /// </summary>
    /// <remarks>
    /// The machine is the RISC-V xv6 machine, which needs no ROM.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MainWindowFrameTests
    {
        /// <summary>The machine the tests start.</summary>
        private const string MachineId = "riscv64-xv6";

        /// <summary>Another machine in the list.</summary>
        private const string OtherId = "tdv2215";

        /// <summary>What a test does with the open window.</summary>
        /// <param name="window">The window.</param>
        private delegate void WindowTest(MainWindow window);

        /// <summary>The list has the three sections in order, and the favourite is in two of them under one key.</summary>
        [AvaloniaTest]
        public void MachineList_HasFavouritesRecentAll_AndOneKeyPerMachine()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            RetroCoreConfigService seed = new RetroCoreConfigService(temp.Path);
            seed.AddFavouriteMachine(MachineId);
            seed.RecordMachineUsed(OtherId);

            Run(window =>
            {
                List<string> sections = new List<string>();
                int favouriteRows = 0;
                Panel rows = Rows(window);
                for (int i = 0; i < rows.Children.Count; i++)
                {
                    if (rows.Children[i] is SideNavGroup group && !group.IsSubgroup) sections.Add(group.Text!);
                    if (rows.Children[i] is SideNavItem item)
                    {
                        Assert.That(item.Indent, Is.EqualTo(1), "machine rows are indented");
                        if (item.Key == MachineId) favouriteRows++;
                    }
                }
                Assert.That(sections, Is.EqualTo(new[] { "Favourites", "Recent", "All machines" }));
                Assert.That(favouriteRows, Is.EqualTo(2), "in Favourites and in All machines, under the same key");
            });
        }

        /// <summary>A click on a machine shows its description and starts nothing; its Start button starts it.</summary>
        [AvaloniaTest]
        public void ClickShowsTheDescription_TheStartButtonStarts()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Row(window, MachineId).Command!.Execute(null);
                PumpFor(200);

                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "a click starts nothing");
                Assert.That(Frame(window).SelectedNavKey, Is.EqualTo(MachineId));
                Button start = StartButton(window);
                Assert.That(start.Content, Is.EqualTo("Start"));

                start.Command!.Execute(null);
                PumpFor(200);
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(MachineId), "Start starts it");
                Assert.That(Row(window, MachineId).Status, Is.EqualTo(ItemStatus.On), "its row says it runs");
                Assert.That(StartButton(window).Content, Is.EqualTo("Show"));
            });
        }

        /// <summary>Start on the machine that runs keeps that machine and brings its screen to the front.</summary>
        [AvaloniaTest]
        public void StartOnTheRunningMachine_BringsItToTheFront_AndDoesNotRestart()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.SwitchMachine(MachineId);
                PumpFor(200);
                object machine = window.HostForTests.Engine.CurrentMachine!;
                window.OpenSettingsTab(string.Empty);
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                Assert.That(FrontTab(vm), Is.SameAs(window.SettingsTabForTests), "precondition: Settings is in front");

                window.StartFromMachineList(MachineId);
                PumpFor(100);
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.SameAs(machine), "the same machine, not a new one");
                Assert.That(FrontTab(vm), Is.SameAs(vm.DisplayPanel), "its screen is in front");
            });
        }

        /// <summary>
        /// A C128 made with a typed command (<c>machine.create</c>, the same attach as
        /// <c>machine.start</c>, which wants the ROMs) shows both its screens, by names that say
        /// which is which; the <c>screens</c> option is followed, and the screens go with the machine.
        /// </summary>
        [AvaloniaTest]
        public void TypedMachineCommand_ShowsBothScreensOfTheC128()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                // Not RunLine: without the ROMs the machine attaches and the command still says they are missing.
                window.HostForTests.TryRunCommand("machine.create c128", out _);
                PumpFor(200);

                Assert.That(vm.Docking.ScreenTabs, Has.Count.EqualTo(1));
                Assert.That(vm.DisplayPanel.Title, Is.EqualTo("40 columns"));
                Assert.That(vm.Docking.ScreenTabs[0].Title, Is.EqualTo("80 columns"));

                window.HostForTests.Engine.CurrentMachine!.ApplyHostDisplayOptions(new[] { "--screens=windows" });
                window.StatusTickForTests();
                Assert.That(vm.Docking.ScreenTabs, Is.Empty, "the option asks for a window");
                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1));

                RunLine(window, "machine.switch " + MachineId);
                PumpFor(200);
                Assert.That(window.OwnedWindows, Is.Empty, "the screens go with their machine");
                Assert.That(vm.DisplayPanel.Title, Is.EqualTo("Display"));
            });
        }

        /// <summary>
        /// display.show and display.next bring the tab of the screen to the front, and the commands know
        /// the screen of a tab the user brought to the front.
        /// </summary>
        [AvaloniaTest]
        public void DisplayShow_BringsTheTabToTheFront_AndKnowsATabTheUserChose()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                window.HostForTests.TryRunCommand("machine.create c128", out _);
                PumpFor(200);
                Assert.That(FrontTab(vm), Is.SameAs(vm.DisplayPanel), "precondition: 40 columns is in front");

                RunLine(window, "display.show 1");
                window.StatusTickForTests();
                Assert.That(FrontTab(vm), Is.SameAs(vm.Docking.ScreenTabs[0]), "display.show 1");
                RunLine(window, "display.next");
                window.StatusTickForTests();
                Assert.That(FrontTab(vm), Is.SameAs(vm.DisplayPanel), "display.next goes round to the first");

                vm.Docking.SetActiveDockable(vm.Docking.ScreenTabs[0]);
                window.StatusTickForTests();
                Assert.That(RunLine(window, "display.next"), Does.Contain("#0"), "next after the tab the user chose");
                window.StatusTickForTests();
                Assert.That(FrontTab(vm), Is.SameAs(vm.DisplayPanel));
            });
        }

        /// <summary>display-scaling needs no restart: the picture follows it while the machine runs.</summary>
        [AvaloniaTest]
        public void DisplayScalingOption_IsFollowed_WhileTheMachineRuns()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.SwitchMachine(MachineId);
                PumpFor(200);
                Assert.That(window.DisplayForTests.ScalingMode, Is.EqualTo(RetroCore.Desktop.Controls.DisplayScalingMode.Integer), "precondition");

                RunLine(window, "machine.option display-scaling fill");
                window.StatusTickForTests();
                Assert.That(window.DisplayForTests.ScalingMode, Is.EqualTo(RetroCore.Desktop.Controls.DisplayScalingMode.Fill));
            });
        }

        /// <summary>The commands ui.iec.* and ui.bus.* open one window, change it, and ui.state tells what it shows.</summary>
        [AvaloniaTest]
        public void BusWindowCommands_OpenOneCopy_AndTellTheState()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Assert.That(RunLine(window, "ui.state"), Does.Contain("IEC bus page: closed").And.Contain("bus activity window: closed"));
                SwitchTo(window, "c64");
                RunLine(window, "ui.iec.open");
                RunLine(window, "ui.iec.show --device 9 --errors");
                RunLine(window, "ui.iec.bytes commands");
                RunLine(window, "ui.bus.open");
                RunLine(window, "ui.bus.view timeline");
                PumpFor(50);

                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1), "both are the same window");
                Assert.That(RunLine(window, "ui.state"), Does.Contain("device: 9, channel: all, errors only, bytes: commands").And.Contain("bus activity window: open, page: all"));

                RunLine(window, "ui.iec.close");
                PumpFor(50);
                Assert.That(window.OwnedWindows, Is.Empty);
            });
        }

        /// <summary>
        /// The IEC devices window opens once and comes to the front when asked for again; when another
        /// machine is started while it is open, it shows that machine at once.
        /// </summary>
        [AvaloniaTest]
        public void IecDevices_OpenOneCopy_OfTheMachineThatRuns()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.OpenIecDevices();
                window.OpenIecDevices();
                PumpFor(50);
                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1));
                IecDevicesWindow open = (IecDevicesWindow)window.OwnedWindows[0];

                IIecBusMachine before = SwitchTo(window, "c64");
                Assert.That(open.ShownMachine, Is.SameAs(before), "the open window shows the machine that was started");
                IIecBusMachine running = SwitchTo(window, "c128");
                Assert.That(running, Is.Not.SameAs(before), "precondition: another machine");
                window.OpenIecDevices();
                PumpFor(50);
                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1), "one window, also when it is asked for again");
                Assert.That(((IecDevicesWindow)window.OwnedWindows[0]).ShownMachine, Is.SameAs(running), "the machine that runs");

                int devicesBefore = before.IecDevices.Count;
                int devicesRunning = running.IecDevices.Count;
                Window shown = window.OwnedWindows[0];
                shown.FindControl<ComboBox>("DeviceInput")!.SelectedItem = 9;
                shown.FindControl<Button>("AttachButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                Assert.That(running.IecDevices, Has.Count.EqualTo(devicesRunning + 1), "Attach reaches the machine that runs");
                Assert.That(before.IecDevices, Has.Count.EqualTo(devicesBefore), "and not the one before");

                window.OwnedWindows[0].Close();
                PumpFor(50);
                window.OpenIecDevices();
                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1), "closed by the user, it opens again");
            });
        }

        // Starts a machine from the window and returns it.
        private static IIecBusMachine SwitchTo(MainWindow window, string machineId)
        {
            window.SwitchMachine(machineId);
            PumpFor(200);
            object? machine = window.HostForTests.Engine.CurrentMachine;
            Assert.That(machine, Is.InstanceOf<IIecBusMachine>(), machineId + " runs");
            return (IIecBusMachine)machine!;
        }

        /// <summary>The grouping chosen in the list is saved and used by the next window.</summary>
        [AvaloniaTest]
        public void Grouping_IsSaved_AndUsedNextTime()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Assert.That(Menu(window).Grouping, Is.EqualTo("CPU"), "by CPU at first");
                Menu(window).Grouping = "A-Z";
                PumpFor(50);
                Assert.That(Subgroups(window), Is.EqualTo(0), "A to Z has no groups");
            });
            Run(window =>
            {
                Assert.That(Menu(window).Grouping, Is.EqualTo("A-Z"));
                Menu(window).Grouping = "Brand";
                PumpFor(50);
                Assert.That(Subgroups(window), Is.GreaterThan(1), "one heading per brand");
            });
            Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineListGrouping.Brand));
        }

        /// <summary>The side panel's state and width are saved and used by the next window.</summary>
        [AvaloniaTest]
        public void SidePanel_IsSaved_AndUsedNextTime()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Frame(window).SidePanelWidth = 310;
                window.SetSidePanelState("narrow");
            });
            Run(window =>
            {
                Assert.That(Frame(window).SidePanelState, Is.EqualTo(SidePanelState.Narrow));
                Assert.That(Frame(window).SidePanelWidth, Is.EqualTo(310));
            });
        }

        /// <summary>Ctrl+B moves the side panel while no machine runs, and is the machine's while one does.</summary>
        [AvaloniaTest]
        public void CtrlB_IsTheMachinesWhileOneRuns()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
                PumpFor(50);
                Assert.That(Frame(window).SidePanelState, Is.EqualTo(SidePanelState.Narrow), "no machine: the app's key");

                window.SwitchMachine(MachineId);
                PumpFor(200);
                window.DisplayForTests.Focus();
                window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
                PumpFor(50);
                Assert.That(Frame(window).SidePanelState, Is.EqualTo(SidePanelState.Narrow), "a machine runs: not the app's key");
            });
        }

        /// <summary>
        /// The speed button of the bottom row names the speed; its list and that of Machine > Speed are the same, set the
        /// engine, and mark the present speed, also one that is not in the list.
        /// </summary>
        [AvaloniaTest]
        public void SpeedButton_NamesTheSpeed_AndItsMenuSetsIt()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                Button button = window.FindControl<Button>("SpeedStatus")!;
                MenuFlyout list = (MenuFlyout)button.Flyout!;
                vm.SetSpeedCommand.Execute("100");
                try
                {
                    Assert.That(vm.SpeedText, Is.EqualTo("Speed 100 %"));
                    list.ShowAt(button);
                    Assert.That(TickedSpeed(list.Items), Is.EqualTo("100 % (as the real machine)"));

                    MenuItem twice = (MenuItem)list.Items[3]!;
                    twice.Command!.Execute(twice.CommandParameter);
                    Assert.That(vm.SpeedText, Is.EqualTo("Speed 200 %"));
                    list.Hide();

                    MenuItem inMenuBar = window.FindControl<MenuItem>("MachineSpeedMenu")!;
                    SpeedMenu.Fill(inMenuBar.Items, vm);
                    Assert.That(TickedSpeed(inMenuBar.Items), Is.EqualTo("200 %"));

                    vm.SetSpeedCommand.Execute("full");
                    Assert.That(vm.SpeedText, Is.EqualTo("Full speed"));
                    vm.SetSpeedCommand.Execute("150");
                    Assert.That(vm.SpeedText, Is.EqualTo("Speed 150 %"), "a percentage ends full speed");
                    SpeedMenu.Fill(inMenuBar.Items, vm);
                    Assert.That(TickedSpeed(inMenuBar.Items), Is.Null);
                    Assert.That(((MenuItem)inMenuBar.Items[^1]!).Header, Is.EqualTo("Other speed… (now 150 %)"));
                }
                finally
                {
                    vm.SetSpeedCommand.Execute("100");
                }
            });
        }

        /// <summary>
        /// The Settings tab has an X on it that closes it; the display and the consoles of a machine have none.
        /// The dock theme is loaded as the program loads it.
        /// </summary>
        [AvaloniaTest]
        public void Tabs_ThatCanBeClosed_HaveAnX()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dock = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Insert(0, dock);
            ViewLocator views = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(views);
            try
            {
                Run(window =>
                {
                    window.StartFromMachineList(OtherId);
                    PumpFor(500);
                    window.OpenSettingsTab("Machines");
                    PumpFor(300);
                    string? folder = System.Environment.GetEnvironmentVariable("RETROCORE_TEST_PICTURES");
                    if (folder != null) window.CaptureRenderedFrame()!.Save(System.IO.Path.Combine(folder, "tab-x.png"));

                    int without = 0;
                    Button? closeSettings = null;
                    List<Dock.Avalonia.Controls.DocumentTabStripItem> tabs = VisibleInside<Dock.Avalonia.Controls.DocumentTabStripItem>(window);
                    for (int i = 0; i < tabs.Count; i++)
                    {
                        Dock.Avalonia.Controls.DocumentTabStripItem tab = tabs[i];
                        List<Button> buttons = VisibleInside<Button>(tab);
                        Button? close = buttons.Count == 0 ? null : buttons[0];
                        if (tab.DataContext is SettingsTabViewModel) closeSettings = close;
                        else
                        {
                            Assert.That(close, Is.Null, tab.DataContext!.GetType().Name);
                            without++;
                        }
                    }
                    Assert.That(without, Is.GreaterThan(0), "the display has a tab");
                    Assert.That(closeSettings, Is.Not.Null);
                    global::Avalonia.Controls.Shapes.Path cross = VisibleInside<global::Avalonia.Controls.Shapes.Path>(closeSettings!)[0];
                    Assert.That(cross.Bounds.Width, Is.GreaterThanOrEqualTo(6), "the cross can be seen");
                    Assert.That(closeSettings!.Bounds.Width, Is.LessThan(30));

                    global::Avalonia.Point middle = global::Avalonia.VisualExtensions.TranslatePoint(closeSettings!, new global::Avalonia.Point(closeSettings.Bounds.Width / 2, closeSettings.Bounds.Height / 2), window)!.Value;
                    window.MouseDown(middle, global::Avalonia.Input.MouseButton.Left);
                    window.MouseUp(middle, global::Avalonia.Input.MouseButton.Left);
                    PumpFor(200);
                    Assert.That(window.SettingsTabForTests, Is.Null, "the X closed the tab");
                });
            }
            finally
            {
                global::Avalonia.Application.Current!.DataTemplates.Remove(views);
                global::Avalonia.Application.Current!.Styles.Remove(dock);
            }
        }

        private static List<T> VisibleInside<T>(global::Avalonia.Visual root) where T : global::Avalonia.Visual
        {
            List<T> found = new List<T>();
            IEnumerator<global::Avalonia.Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is T one && one.IsEffectivelyVisible) found.Add(one);
            }
            return found;
        }

        private static string? TickedSpeed(ItemCollection items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is MenuItem item && item.IsChecked) return (string?)item.Header;
            }
            return null;
        }

        /// <summary>The bottom row says what the MCP server does, and the version; both open their page of Settings.</summary>
        [AvaloniaTest]
        public void BottomRow_ShowsMcpAndVersion_AndOpensTheirSettings()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                Assert.That(vm.McpText, Is.EqualTo("MCP off"), "the tests run without the server");
                Assert.That(vm.IsMcpOn, Is.False);
                Assert.That(vm.VersionText, Does.Match("^v[0-9]"));

                Button mcp = window.FindControl<Button>("McpStatus")!;
                mcp.Command!.Execute(mcp.CommandParameter);
                Assert.That(window.SettingsTabForTests!.Settings.SelectedSection, Is.EqualTo("MCP"));

                Button version = window.FindControl<Button>("VersionStatus")!;
                version.Command!.Execute(version.CommandParameter);
                Assert.That(window.SettingsTabForTests!.Settings.SelectedSection, Is.EqualTo("About"));
            });
        }

        /// <summary>Settings has every page of Preferences, and About with the version as the last one.</summary>
        [AvaloniaTest]
        public void Settings_HasEveryPage_AndAboutWithTheVersion()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.OpenSettingsTab("About");
                SettingsTab settings = window.SettingsTabForTests!.Settings;
                List<string> titles = new List<string>();
                for (int i = 0; i < settings.Sections.Count; i++)
                {
                    titles.Add(settings.Sections[i].Title!);
                    Assert.That(settings.Sections[i].Content, Is.Not.Null, "page " + settings.Sections[i].Title + " has its content");
                }
                Assert.That(titles, Is.SupersetOf(new[] { "Display", "Terminal", "MCP", "DAP", "Machines" }));
                Assert.That(settings.About, Does.Contain("Version ").And.Contain("Built ").And.Contain("Source "));
                Assert.That(settings.SelectedSection, Is.EqualTo("About"));

                // A second call brings the same tab to the front.
                SettingsTabViewModel first = window.SettingsTabForTests!;
                window.OpenSettingsTab(string.Empty);
                Assert.That(window.SettingsTabForTests, Is.SameAs(first));
            });
        }

        /// <summary>Exit while a machine runs asks first; Cancel keeps everything, Stop and close closes.</summary>
        [AvaloniaTest]
        public void Exit_WhileAMachineRuns_AsksFirst()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                bool closed = false;
                window.Closed += (sender, e) => closed = true;
                window.SwitchMachine(MachineId);
                PumpFor(200);

                window.ExitApplication();
                PumpFor(100);
                DialogWindow question = Dialog();
                Assert.That(question.Heading, Does.StartWith("Stop ").And.EndsWith(" and close?"));
                Assert.That(question.ButtonWords, Is.EqualTo(new[] { "Stop and close", "Cancel" }), "RetroFrame's question, main action first");
                Assert.That(question.Press("Cancel"), Is.True);
                PumpFor(100);
                Assert.That(closed, Is.False, "Cancel closes nothing");
                Assert.That(Dialogs.Open, Is.Empty, "the question is gone");
                Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "and the machine still runs");

                window.ExitApplication();
                PumpFor(100);
                Assert.That(Dialog().Press("Stop and close"), Is.True);
                PumpFor(200);
                Assert.That(closed, Is.True, "Stop and close closes");
            });
        }

        /// <summary>
        /// The question asked on closing can be read and answered by the <c>ui.dialog.*</c> commands,
        /// as the MCP server does (house UI style guide: every UI action is a command).
        /// </summary>
        [AvaloniaTest]
        public void CloseQuestion_IsReadAndAnsweredByCommands()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                bool closed = false;
                window.Closed += (sender, e) => closed = true;
                window.SwitchMachine(MachineId);
                PumpFor(200);
                RetroCore.Hosting.Machines.Shell.IShellWindow shell = window;
                Assert.That(shell.OpenDialogs(), Is.Empty, "precondition: no question");

                window.ExitApplication();
                PumpFor(100);
                IReadOnlyList<string> open = shell.OpenDialogs();
                Assert.That(open.Count, Is.EqualTo(1));
                Assert.That(open[0], Does.EndWith(" and close? [Stop and close] [Cancel]"));

                Assert.That(shell.PressDialog("Maybe", out bool pressed), Is.Not.Null);
                Assert.That(pressed, Is.False, "no such button");
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Cancel"), Is.True);
                PumpFor(100);
                Assert.That(closed, Is.False, "Cancel closes nothing");
                Assert.That(Dialogs.Open, Is.Empty);
            });
        }

        /// <summary>
        /// A <c>ui.dialog.*</c> command that comes from outside (the MCP server) holds the machine
        /// lock on another thread, and the window may be waiting for that lock. The command must
        /// answer without the window's help, or both wait for ever (seen 29 December 2026: the
        /// window was starting a machine when the command came).
        /// </summary>
        [AvaloniaTest]
        public void DialogCommands_FromAnotherThread_NeverWaitForTheWindow()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.SwitchMachine(MachineId);
                PumpFor(200);
                Assert.That(AnswersWhileTheWindowIsBusy(window, "ui.dialog.list"), Is.True, "ui.dialog.list with no question open");

                window.ExitApplication();
                PumpFor(100);
                Assert.That(Dialogs.Open.Count, Is.EqualTo(1), "precondition: a question is open");
                RetroCore.Hosting.Machines.Shell.IShellWindow shell = window;
                IReadOnlyList<string> seen = System.Array.Empty<string>();
                System.Threading.Thread reader = new System.Threading.Thread(() => seen = shell.OpenDialogs()) { IsBackground = true };
                reader.Start();
                Assert.That(reader.Join(BusyWindowLimitMs), Is.True, "reading the open questions");
                Assert.That(seen, Is.EqualTo(shell.OpenDialogs()), "another thread reads what the window itself says");

                Assert.That(AnswersWhileTheWindowIsBusy(window, "ui.dialog.press Cancel"), Is.True, "ui.dialog.press");
                PumpFor(100);
                Assert.That(Dialogs.Open, Is.Empty, "the button was pressed when the window had time");
                Assert.That(AnswersWhileTheWindowIsBusy(window, "ui.dialog.list"), Is.True, "ui.dialog.list after the question");
            });
        }

        /// <summary>
        /// No code of the window program waits for the window's own thread. A command can hold the
        /// machine lock, which the window may be waiting for, so such a wait can lock up the program
        /// (see <see cref="DialogCommands_FromAnotherThread_NeverWaitForTheWindow"/>). Post the work,
        /// or let the window keep a ready answer.
        /// </summary>
        [Test]
        public void WindowProgram_HasNoWaitForItsOwnThread()
        {
            string root = SourceFolder();
            string[] files = System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "Apps", "RetroCore.Desktop"), "*.cs", System.IO.SearchOption.AllDirectories);
            System.Text.RegularExpressions.Regex wait = new System.Text.RegularExpressions.Regex(
                @"UIThread\s*\.\s*Invoke\s*(<[^>]*>)?\s*\(|UIThread\s*\.\s*InvokeAsync[^;]*(\.Wait\s*\(|\.Result\b|GetResult\s*\()");
            List<string> found = new List<string>();
            int read = 0;
            for (int i = 0; i < files.Length; i++)
            {
                string inside = System.IO.Path.GetRelativePath(root, files[i]).Replace('\\', '/');
                if (inside.Contains("/obj/") || inside.Contains("/bin/")) continue;
                read++;
                if (wait.IsMatch(System.IO.File.ReadAllText(files[i]))) found.Add(inside);
            }
            Assert.That(read, Is.GreaterThan(50), "the source files were found");
            Assert.That(found, Is.Empty, "files that wait for the window's thread");
        }

        // The src folder, from where this file was compiled: three folders up.
        private static string SourceFolder([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        {
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "..", "..", ".."));
        }

        // How long a command may take while the window does nothing at all. Our own choice; it only
        // decides how soon a lock-up is reported.
        private const int BusyWindowLimitMs = 10000;

        // Runs a command as the MCP server does (another thread, machine lock held) while the
        // window's thread stands still here, and tells whether it came back.
        private static bool AnswersWhileTheWindowIsBusy(MainWindow window, string command)
        {
            System.Threading.Thread caller = new System.Threading.Thread(
                () => window.HostForTests.Engine.Invoke(() => window.HostForTests.RunCommand(command))) { IsBackground = true };
            caller.Start();
            if (caller.Join(BusyWindowLimitMs)) return true;
            // Let the stuck command go, so that a failure here does not hang the rest of the test.
            while (!caller.Join(0)) PumpFor(20);
            return false;
        }

        /// <summary>
        /// Each machine row has the icon of its family (from the machine's own tags, decided in the
        /// shared code); Enter on a row starts its machine, and Enter again on the running machine
        /// brings it to the front without starting another.
        /// </summary>
        [AvaloniaTest]
        public void MachineRows_HaveTheirFamily_AndEnterStarts()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Assert.That(Row(window, OtherId).Kind, Is.EqualTo(RetroFrame.Avalonia.Themes.ItemKind.Terminal), "the TDV 2215 is tagged terminal");
                Assert.That(Row(window, MachineId).Kind, Is.EqualTo(RetroFrame.Avalonia.Themes.ItemKind.OtherMachine), "a RISC-V board is no family of its own");
                Panel rows = Rows(window);
                for (int i = 0; i < rows.Children.Count; i++)
                {
                    if (rows.Children[i] is SideNavItem item)
                    {
                        Assert.That(item.Kind, Is.Not.EqualTo(RetroFrame.Avalonia.Themes.ItemKind.None), item.Key + " has a family");
                        Assert.That(item.StartCommand, Is.Not.Null, item.Key + " starts on a double click");
                        Assert.That(item.ContextMenu, Is.Not.Null, item.Key + " has its menu");
                    }
                    if (rows.Children[i] is SideNavGroup group && !group.IsSubgroup) Assert.That(group.CanFold, Is.True, group.Text + " folds");
                }

                SideNavItem row = Row(window, MachineId);
                row.Focus();
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                PumpFor(300);
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(MachineId), "Enter starts it");
                object machine = window.HostForTests.Engine.CurrentMachine!;

                window.OpenSettingsTab(string.Empty);
                Row(window, MachineId).StartCommand!.Execute(null);
                PumpFor(200);
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.SameAs(machine), "the same machine, not another");
                Assert.That(FrontTab(vm), Is.SameAs(vm.DisplayPanel), "its screen is in front");
            });
        }

        /// <summary>
        /// A machine row's menu has Start (Show while it runs), the favourite star, its help and, for the
        /// running machine, its settings; the star is stored and the list drawn again.
        /// </summary>
        [AvaloniaTest]
        public void MachineRowMenu_StartsStarsAndFitsTheRunningMachine()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                ContextMenu menu = Row(window, MachineId).ContextMenu!;
                menu.Open(Row(window, MachineId));
                PumpFor(50);
                Assert.That(Headers(menu), Is.EqualTo(new[] { "Start", "Add to favourites", "Help for this machine…" }), "a machine that does not run");
                menu.Close();

                ((MenuItem)menu.Items[2]!).Command!.Execute(null);
                PumpFor(100);
                Assert.That(new RetroCoreConfigService(temp.Path).GetFavouriteMachines(), Is.EqualTo(new[] { MachineId }), "the star is stored");
                Assert.That(Sections(window), Does.Contain("Favourites"), "and the list shows it");

                window.SwitchMachine(MachineId);
                PumpFor(200);
                menu = Row(window, MachineId).ContextMenu!;
                menu.Open(Row(window, MachineId));
                PumpFor(50);
                Assert.That(Headers(menu), Is.EqualTo(new[] { "Show", "Remove from favourites", "Remove from recent", "Machine settings…", "Help for this machine…" }));
                menu.Close();

                // The menu key opens it from the keyboard (RetroFrame's row does that).
                Row(window, MachineId).Focus();
                window.KeyPress(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
                PumpFor(50);
                Assert.That(Row(window, MachineId).ContextMenu!.IsOpen, Is.True, "the menu key opens the menu");
                Assert.That(Headers(Row(window, MachineId).ContextMenu!)[0], Is.EqualTo("Show"));
                Row(window, MachineId).ContextMenu!.Close();

                Assert.That(window.HostForTests.RunCommand("ui.machines.favourite " + MachineId + " off"), Is.True);
                PumpFor(100);
                Assert.That(new RetroCoreConfigService(temp.Path).GetFavouriteMachines(), Is.Empty, "the command takes the star away");
            });
        }

        /// <summary>
        /// Settings stores nothing until Save, and Cancel throws the change away; both buttons and the
        /// <c>ui.settings.*</c> commands do it (Ronny, 2026-12-03).
        /// </summary>
        [AvaloniaTest]
        public void Settings_StoresOnlyOnSave_AndCancelThrowsAway()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                window.OpenSettingsTab("Machines");
                PumpFor(100);
                SettingsTab tab = window.SettingsTabForTests!.Settings;
                Assert.That(tab.SaveCommand, Is.Not.Null, "Save is there");
                Assert.That(tab.CancelCommand, Is.Not.Null, "Cancel is there");
                Assert.That(Find<Button>(tab, "SettingsSave").Content, Is.EqualTo("Save"));
                Assert.That(Find<Button>(tab, "SettingsCancel").Content, Is.EqualTo("Cancel"));

                ComboBox grouping = Find<ComboBox>(tab, "global-" + nameof(GlobalConfig.MachineGrouping));
                grouping.SelectedIndex = 1;
                Assert.That(window.SettingsTabForTests!.HasChanges, Is.True);
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineListGrouping.Cpu), "not stored before Save");

                Assert.That(window.HostForTests.RunCommand("ui.settings.cancel"), Is.True);
                PumpFor(100);
                Assert.That(grouping.SelectedIndex, Is.EqualTo(0), "Cancel shows the stored choice");
                Assert.That(window.SettingsTabForTests!.HasChanges, Is.False);

                grouping.SelectedIndex = 1;
                tab.SaveCommand!.Execute(null);
                PumpFor(100);
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineList.Groupings[1]), "Save stores it");
                Assert.That(Menu(window).Grouping, Is.EqualTo(MachineList.Label(MachineList.Groupings[1])), "and the side panel follows");
                Assert.That(tab.ErrorMessage, Is.Null.Or.Empty);

                grouping.SelectedIndex = 2;
                Assert.That(window.HostForTests.RunCommand("ui.settings.save"), Is.True);
                PumpFor(100);
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineList.Groupings[2]), "ui.settings.save stores it");
            });
        }

        /// <summary>
        /// Help, About RetroCore opens the Settings tab (the separate window is gone, Ronny
        /// 2026-12-03); no window opens. The File menu has Settings and no Preferences item, which
        /// opened the same tab and was taken away (Ronny, 2026-12-03).
        /// </summary>
        [AvaloniaTest]
        public void AboutMenu_OpensTheSettingsTab_AndFileHasNoPreferences()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;
                vm.OpenAboutCommand.Execute(null);
                PumpFor(100);
                Assert.That(window.SettingsTabForTests!.Settings.SelectedSection, Is.EqualTo("About"));
                Assert.That(window.OwnedWindows.Count, Is.EqualTo(0), "no window opens");

                MenuItem file = (MenuItem)window.FindControl<Menu>("MainMenu")!.Items[0]!;
                List<string> headers = new List<string>();
                for (int i = 0; i < file.Items.Count; i++)
                {
                    if (file.Items[i] is MenuItem item) headers.Add((string)item.Header!);
                }
                Assert.That(headers, Does.Contain("Se_ttings"));
                Assert.That(headers, Does.Not.Contain("_Preferences…"), "File, Preferences is gone");
            });
        }

        /// <summary>
        /// Closing the Settings tab with changes not saved asks "Save changes before closing?" with
        /// RetroFrame's [Save] [Don't save] [Cancel], read and answered by the <c>ui.dialog.*</c>
        /// commands (Ronny, 2026-12-03): Cancel keeps the tab and its change, Don't save throws the
        /// change away and closes, Save stores it and closes. With no change it closes at once.
        /// </summary>
        [AvaloniaTest]
        public void SettingsTab_ClosedWithChanges_AsksSaveDontSaveCancel()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                RetroCore.Hosting.Machines.Shell.IShellWindow shell = window;

                // No change: closes, asks nothing.
                window.OpenSettingsTab("Machines");
                PumpFor(100);
                Assert.That(window.SettingsTabForTests!.HasChanges, Is.False, "precondition: no change");
                CloseSettingsTab(window);
                PumpFor(100);
                Assert.That(shell.OpenDialogs(), Is.Empty, "nothing to ask");
                Assert.That(window.SettingsTabForTests, Is.Null, "closed");

                // Cancel keeps the tab open with its change.
                window.OpenSettingsTab("Machines");
                PumpFor(100);
                Find<ComboBox>(window.SettingsTabForTests!.Settings, "global-" + nameof(GlobalConfig.MachineGrouping)).SelectedIndex = 1;
                CloseSettingsTab(window);
                PumpFor(100);
                IReadOnlyList<string> open = shell.OpenDialogs();
                Assert.That(open, Is.EqualTo(new[] { "Save changes before closing? [Save] [Don't save] [Cancel]" }));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Cancel"), Is.True);
                PumpFor(100);
                Assert.That(Dialogs.Open, Is.Empty);
                Assert.That(window.SettingsTabForTests, Is.Not.Null, "Cancel keeps the tab");
                Assert.That(window.SettingsTabForTests!.HasChanges, Is.True, "and its change");

                // Don't save throws it away and closes.
                CloseSettingsTab(window);
                PumpFor(100);
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press \"Don't save\""), Is.True);
                PumpFor(100);
                Assert.That(Dialogs.Open, Is.Empty, "the command pressed Don't save");
                Assert.That(window.SettingsTabForTests, Is.Null, "Don't save closes");
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineListGrouping.Cpu), "nothing stored");

                // Save stores it and closes.
                window.OpenSettingsTab("Machines");
                PumpFor(100);
                ComboBox grouping = Find<ComboBox>(window.SettingsTabForTests!.Settings, "global-" + nameof(GlobalConfig.MachineGrouping));
                Assert.That(grouping.SelectedIndex, Is.EqualTo(0), "the tab was built again from what is stored");
                grouping.SelectedIndex = 1;
                CloseSettingsTab(window);
                PumpFor(100);
                Assert.That(Dialog().Heading, Is.EqualTo("Save changes before closing?"));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Save"), Is.True);
                PumpFor(100);
                Assert.That(window.SettingsTabForTests, Is.Null, "Save closes");
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineList.Groupings[1]), "Save stores it");
            });
        }

        /// <summary>
        /// Exit with Settings changes not saved asks about them first; Cancel closes nothing. Save
        /// stores them, then the question about the running machine follows, and its answer closes
        /// (Ronny, 2026-12-03).
        /// </summary>
        [AvaloniaTest]
        public void Exit_WithSettingsNotSaved_AsksFirst_ThenTheMachineQuestion()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                bool closed = false;
                window.Closed += (sender, e) => closed = true;
                window.SwitchMachine(MachineId);
                PumpFor(200);
                window.OpenSettingsTab("Machines");
                PumpFor(100);
                Find<ComboBox>(window.SettingsTabForTests!.Settings, "global-" + nameof(GlobalConfig.MachineGrouping)).SelectedIndex = 1;

                window.ExitApplication();
                PumpFor(100);
                Assert.That(Dialog().Heading, Is.EqualTo("Save changes before closing?"));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Cancel"), Is.True);
                PumpFor(100);
                Assert.That(closed, Is.False, "Cancel closes nothing");
                Assert.That(Dialogs.Open, Is.Empty);
                Assert.That(window.SettingsTabForTests!.HasChanges, Is.True, "the change is still there");

                window.ExitApplication();
                PumpFor(100);
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Save"), Is.True);
                PumpFor(200);
                Assert.That(new RetroCoreConfigService(temp.Path).GetMachineGrouping(), Is.EqualTo(MachineList.Groupings[1]), "Save stores it");
                Assert.That(closed, Is.False, "the machine is asked about next");
                Assert.That(Dialog().Heading, Does.StartWith("Stop ").And.EndsWith(" and close?"));
                Assert.That(Dialog().Press("Stop and close"), Is.True);
                PumpFor(200);
                Assert.That(closed, Is.True);
            });
        }

        /// <summary>The <c>ui.*</c> commands reach the window through the host's own command stack.</summary>
        [AvaloniaTest]
        public void UiCommands_ReachTheWindow()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            Run(window =>
            {
                Assert.That(window.HostForTests.RunCommand("ui.sidepanel.set hidden"), Is.True);
                Assert.That(window.HostForTests.RunCommand("ui.machines.group brand"), Is.True);
                Assert.That(window.HostForTests.RunCommand("ui.machines.select " + MachineId), Is.True);
                Assert.That(window.HostForTests.RunCommand("ui.settings.open About"), Is.True);
                PumpFor(200);

                Assert.That(Frame(window).SidePanelState, Is.EqualTo(SidePanelState.Hidden));
                Assert.That(Menu(window).Grouping, Is.EqualTo("Brand"));
                Assert.That(Frame(window).SelectedNavKey, Is.EqualTo(MachineId));
                Assert.That(window.SettingsTabForTests!.Settings.SelectedSection, Is.EqualTo("About"));
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "none of these starts a machine");

                Assert.That(window.HostForTests.RunCommand("ui.machines.start " + MachineId), Is.True);
                PumpFor(300);
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(MachineId));
            });
        }

        /// <summary>
        /// A closed window's DAP server is stopped. It went on listening, and its accept thread kept the
        /// whole window and its machine (a heap dump, 2 December 2026).
        /// </summary>
        [AvaloniaTest]
        public void ClosingTheWindow_StopsItsDapServer()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            RetroCore.Hosting.DebugGate? gate = null;
            Run(window =>
            {
                gate = window.HostForTests.Engine.Debug;
                if (gate.TcpPort == 0) gate.EnableTcp(0);
                Assert.That(gate.TcpPort, Is.Not.Zero, "precondition: the server listens");
            });
            Assert.That(gate!.TcpPort, Is.Zero);
        }

        /// <summary>
        /// The window drawn in two themes, the Settings tab with its Save and Cancel buttons and a change
        /// not saved, and the question asked on closing while a machine runs, for a person to look at.
        /// The dock theme is loaded as the program loads it.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Saves pictures outside the repository.")]
        public void Pictures()
        {
            string folder = System.IO.Path.Combine(
                RetroCore.Testing.OsTestReport.FolderFor("Desktop"), "Screenshots", "frame-2026-12-03");
            System.IO.Directory.CreateDirectory(folder);

            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreFrame");
            RetroCoreConfigService seed = new RetroCoreConfigService(temp.Path);
            seed.AddFavouriteMachine(MachineId);
            seed.RecordMachineUsed(OtherId);

            ThemeDefinition before = ThemeManager.Instance.CurrentTheme;
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dock = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dock);
            ViewLocator views = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(views);
            try
            {
                Run(window =>
                {
                    window.StartFromMachineList(OtherId);
                    for (int i = 0; i < 60; i++)
                    {
                        PumpFor(50);
                        window.TickTimersForTests();
                    }
                    Save(window, BuiltInThemes.RetroDark, folder, "main-window-retro-dark.png");
                    Save(window, BuiltInThemes.Light, folder, "main-window-light.png");
                    window.OpenSettingsTab("Machines");
                    Find<ComboBox>(window.SettingsTabForTests!.Settings, "global-" + nameof(GlobalConfig.MachineGrouping)).SelectedIndex = 1;
                    Save(window, BuiltInThemes.RetroDark, folder, "settings-save-cancel-dark.png");
                    Save(window, BuiltInThemes.Light, folder, "settings-save-cancel-light.png");
                    window.SettingsTabForTests!.Cancel();
                    window.OpenSettingsTab("About");
                    Save(window, BuiltInThemes.RetroDark, folder, "settings-about.png");

                    window.ExitApplication();
                    PumpFor(200);
                    DialogWindow question = Dialog();
                    ThemeManager.Instance.ApplyTheme(BuiltInThemes.RetroDark, persist: false);
                    PumpFor(300);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    string path = System.IO.Path.Combine(folder, "close-while-running-dark.png");
                    question.CaptureRenderedFrame()!.Save(path);
                    TestContext.Out.WriteLine(path);
                    question.Press("Cancel");
                    PumpFor(100);

                    // The question when the Settings tab is closed with a change not saved.
                    window.OpenSettingsTab("Machines");
                    Find<ComboBox>(window.SettingsTabForTests!.Settings, "global-" + nameof(GlobalConfig.MachineGrouping)).SelectedIndex = 1;
                    CloseSettingsTab(window);
                    PumpFor(200);
                    DialogWindow unsaved = Dialog();
                    PumpFor(300);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    path = System.IO.Path.Combine(folder, "settings-unsaved-question.png");
                    unsaved.CaptureRenderedFrame()!.Save(path);
                    TestContext.Out.WriteLine(path);
                    unsaved.Press("Don't save");
                    PumpFor(100);
                });
            }
            finally
            {
                global::Avalonia.Application.Current!.DataTemplates.Remove(views);
                global::Avalonia.Application.Current!.Styles.Remove(dock);
                ThemeManager.Instance.ApplyTheme(before, persist: false);
            }
        }

        private static void Save(MainWindow window, ThemeDefinition theme, string folder, string name)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            PumpFor(400);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            WriteableBitmap frame = window.CaptureRenderedFrame()!;
            string path = System.IO.Path.Combine(folder, name);
            frame.Save(path);
            TestContext.Out.WriteLine(path);
        }

        private static void Run(WindowTest test)
        {
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                PumpFor(200);
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "precondition: nothing starts at launch");
                Assert.That(window.OwnedWindows.Count, Is.EqualTo(0), "precondition: no window opens by itself");
                test(window);
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        private static AppFrame Frame(MainWindow window) => window.FindControl<AppFrame>("Frame")!;

        private static SideMenu Menu(MainWindow window) => window.FindControl<SideMenu>("SidePanelMachines")!;

        private static Panel Rows(MainWindow window) => (Panel)Menu(window).Rows!;

        private static int Subgroups(MainWindow window)
        {
            int count = 0;
            Panel rows = Rows(window);
            for (int i = 0; i < rows.Children.Count; i++)
            {
                if (rows.Children[i] is SideNavGroup group && group.IsSubgroup) count++;
            }
            return count;
        }

        private static SideNavItem Row(MainWindow window, string id)
        {
            Panel rows = Rows(window);
            for (int i = 0; i < rows.Children.Count; i++)
            {
                if (rows.Children[i] is SideNavItem item && item.Key == id) return item;
            }
            throw new AssertionException("no row for " + id);
        }

        private static Button StartButton(MainWindow window)
        {
            // Start sits at the right end of the description's title line (RetroFrame SideMenu.DescriptionActions).
            return (Button)((StackPanel)Menu(window).DescriptionActions!).Children[^1];
        }

        private static object? FrontTab(MainWindowViewModel vm)
        {
            return ((global::Dock.Model.Core.IDock)vm.DisplayPanel.Owner!).ActiveDockable;
        }

        private static List<string> Headers(ContextMenu menu)
        {
            List<string> headers = new List<string>();
            for (int i = 0; i < menu.Items.Count; i++)
            {
                if (menu.Items[i] is MenuItem item) headers.Add((string)item.Header!);
            }
            return headers;
        }

        private static List<string> Sections(MainWindow window)
        {
            List<string> sections = new List<string>();
            Panel rows = Rows(window);
            for (int i = 0; i < rows.Children.Count; i++)
            {
                if (rows.Children[i] is SideNavGroup group && !group.IsSubgroup) sections.Add(group.Text!);
            }
            return sections;
        }

        private static T Find<T>(Control root, string name)
            where T : Control
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(root, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name) return match;
            }
            throw new AssertionException("no " + typeof(T).Name + " named " + name);
        }

        /// <summary>Closes the Settings tab as its X does: through the dock.</summary>
        /// <param name="window">The window.</param>
        private static void CloseSettingsTab(MainWindow window)
        {
            SettingsTabViewModel tab = window.SettingsTabForTests!;
            tab.Factory!.CloseDockable(tab);
        }

        private static DialogWindow Dialog()
        {
            Assert.That(Dialogs.Open.Count, Is.EqualTo(1), "one question is open");
            return Dialogs.Open[0];
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
        }

        // Runs a command and gives back what it printed; it must work.
        private static string RunLine(MainWindow window, string line)
        {
            Assert.That(window.HostForTests.TryRunCommand(line, out string answer), Is.True, answer);
            return answer;
        }
    }
}
