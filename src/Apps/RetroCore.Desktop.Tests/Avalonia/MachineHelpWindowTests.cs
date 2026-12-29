//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using NUnit.Framework;

using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base.Help;

using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The help window: how it opens, what it shows, its links, and that it opens by itself once per machine.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MachineHelpWindowTests
    {
        private const string LxId = "sun4m-lx";
        private const string LcdId = "commodorelcd";

        /// <summary>What a test does with the open window.</summary>
        /// <param name="window">The window.</param>
        private delegate void WindowTest(MainWindow window);

        /// <summary>The ? button by a machine shows its help and starts nothing.</summary>
        [AvaloniaTest]
        public void TheButtonByTheMachine_ShowsItsHelp_WithoutStartingIt()
        {
            Run(window =>
            {
                Choose(window, LxId);
                Button help = HelpButton(window);
                Assert.That(help.Content, Is.EqualTo("?"));
                Assert.That(AutomationProperties.GetName(help), Is.EqualTo("Help for this machine"));
                help.Command!.Execute(null);
                PumpFor(100);

                Assert.That(window.HelpWindowForTests!.Title, Is.EqualTo("Help: Sun SPARCstation LX - RetroCore"));
                Assert.That(Titles(window.HelpWindowForTests), Is.EqualTo(new[]
                {
                    "About this machine", "First start", "Disks, floppies, tapes and cartridges", "Install the operating system", "Log in", "Network", "Problems",
                    "ROMs, folders, options and keys",
                }), "the chapters it has, in their order");
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null);
            });
        }

        /// <summary>There is one help window: asked for another machine it shows that one.</summary>
        [AvaloniaTest]
        public void TheCommands_OpenOneWindow_AndTellItsState()
        {
            Run(window =>
            {
                Assert.That(RunLine(window, "ui.state"), Does.Contain("help window: closed"));
                RunLine(window, "ui.help.open " + LxId + " install");
                PumpFor(100);
                Assert.That(RunLine(window, "ui.state"), Does.Contain("help window: sun4m-lx install"));

                RunLine(window, "ui.help.open " + LcdId);
                PumpFor(100);
                Assert.That(RunLine(window, "ui.state"), Does.Contain("help window: commodorelcd about"));
                Assert.That(window.OwnedWindows, Has.Count.EqualTo(1));

                RunLine(window, "ui.help.close");
                PumpFor(100);
                Assert.That(window.HelpWindowForTests, Is.Null);
                Assert.That(window.OwnedWindows, Is.Empty);
            });
        }

        /// <summary>A link to a chapter opens it here, with its heading in view; a web address goes to the browser.</summary>
        [AvaloniaTest]
        public void Links_OpenTheChapter_OrTheBrowser()
        {
            Run(window =>
            {
                RunLine(window, "ui.help.open " + LxId + " problems");
                PumpFor(100);
                MachineHelpWindow help = window.HelpWindowForTests!;
                List<Uri> opened = new List<Uri>();
                help.OpenWebAddress = opened.Add;

                Click(Link(help, "start.md#3-make-it-start-from-the-disk"));
                PumpFor(100);
                Assert.That(help.StateText, Is.EqualTo("sun4m-lx start"));
                ScrollViewer scroller = help.FindDescendantOfType<HelpDocumentView>()!.FindAncestorOfType<ScrollViewer>()!;
                Assert.That(scroller.Offset.Y, Is.GreaterThan(100), "the heading is further down the page");

                RunLine(window, "ui.help.open " + LxId + " media");
                PumpFor(100);
                Assert.That(scroller.Offset.Y, Is.Zero, "a new chapter starts at the top");
                Click(Link(help, "https://archive.org/details/solaris112sparc"));
                Assert.That(opened, Is.EqualTo(new[] { new Uri("https://archive.org/details/solaris112sparc") }));
                Assert.That(help.StateText, Is.EqualTo("sun4m-lx media"));
            });
        }

        /// <summary>The help opens at the first start of a machine and not at the second.</summary>
        [AvaloniaTest]
        public void TheFirstStart_OpensTheHelp_Once()
        {
            Run(window =>
            {
                window.SwitchMachine(LxId);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests, Is.Null, "never by itself in a test, or in a run with --script, --mcp or --dap");

                window.MayShowHelpAtStart = true;
                window.SwitchMachine(LxId);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests?.StateText, Is.EqualTo("sun4m-lx about"));
                window.HelpWindowForTests!.Close();

                window.SwitchMachine(LxId);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests, Is.Null, "the second start");

                // The id of a listed machine, so that the window could open, with a class that has no written help.
                MachineCatalogueEntry plain = new MachineCatalogueEntry
                {
                    Id = "riscv64-xv6",
                    MachineTypeFullName = typeof(RetroCore.Machines.Generic8080.Generic8080Machine).FullName!,
                };
                Assert.That(MachineTypes.Find(plain), Is.Not.Null);
                window.ShowHelpAtFirstStart(plain);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests, Is.Null, "a machine with nothing written");
            });
        }

        /// <summary>"Do not show again" holds for every machine, is saved, and can be taken back.</summary>
        [AvaloniaTest]
        public void DoNotShowAgain_IsSaved_AndHoldsForEveryMachine()
        {
            Run(window =>
            {
                window.MayShowHelpAtStart = true;
                RunLine(window, "ui.help.open " + LcdId);
                PumpFor(100);
                CheckBox box = NotAgain(window.HelpWindowForTests!);
                Assert.That(box.IsChecked, Is.False);
                box.IsChecked = true;
                window.HelpWindowForTests!.Close();
                Assert.That(new RetroCoreConfigService().Global.HelpAtStartOff, Is.True, "saved at once");

                window.SwitchMachine(LxId);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests, Is.Null);

                RunLine(window, "ui.help.atstart on");
                window.SwitchMachine(LxId);
                PumpFor(200);
                Assert.That(window.HelpWindowForTests, Is.Not.Null, "the box is off again, and this machine's help has not been shown");
                RunLine(window, "ui.help.atstart off");
                PumpFor(50);
                Assert.That(NotAgain(window.HelpWindowForTests!).IsChecked, Is.True, "the open window follows the command");
            });
        }

        /// <summary>A machine a command starts, perhaps over MCP, does not open its help.</summary>
        [AvaloniaTest]
        public void AStartByCommand_OpensNoHelp()
        {
            Run(window =>
            {
                window.MayShowHelpAtStart = true;
                RunLine(window, "ui.machines.start " + LxId);
                PumpFor(200);
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(LxId));
                Assert.That(window.HelpWindowForTests, Is.Null);
                Assert.That(window.MayShowHelpAtStart, Is.True, "the user's own next start may");
            });
        }

        /// <summary>The Copy button puts the lines of its code block on the clipboard, and nothing else.</summary>
        [AvaloniaTest]
        public void CopyButton_CopiesTheCode()
        {
            Run(window =>
            {
                RunLine(window, "ui.help.open " + LxId + " install");
                PumpFor(100);
                Button? copy = null;
                foreach (Visual visual in window.HelpWindowForTests!.GetVisualDescendants())
                {
                    if (copy == null && visual is Button { Content: "Copy" } button) copy = button;
                }

                Click(copy!);
                PumpFor(50);
                Assert.That(copy!.Content, Is.EqualTo("Copied"));
                Assert.That(copy.Tag, Is.EqualTo("boot cdrom"));
            });
        }

        /// <summary>An open page follows a change of theme.</summary>
        [AvaloniaTest]
        public void AnOpenPage_FollowsTheTheme()
        {
            ThemeDefinition before = ThemeManager.Instance.CurrentTheme;
            Run(window =>
            {
                try
                {
                    ThemeManager.Instance.ApplyTheme(ThemeManager.Instance.GetThemeById("dark"), persist: false);
                    RunLine(window, "ui.help.open " + LxId + " install");
                    PumpFor(100);
                    SelectableTextBlock text = window.HelpWindowForTests!.FindDescendantOfType<HelpDocumentView>()!.FindDescendantOfType<SelectableTextBlock>()!;
                    Color dark = ((ISolidColorBrush)text.Foreground!).Color;
                    ThemeManager.Instance.ApplyTheme(ThemeManager.Instance.GetThemeById("light"), persist: false);
                    PumpFor(100);
                    Assert.That(((ISolidColorBrush)text.Foreground!).Color, Is.Not.EqualTo(dark));
                }
                finally
                {
                    ThemeManager.Instance.ApplyTheme(before, persist: false);
                }
            });
        }

        /// <summary>
        /// Writes pictures of the help window to look at: both machines, dark and light, and the smallest size.
        /// </summary>
        [AvaloniaTest]
        public void Pictures_OfTheHelpWindow()
        {
            string folder = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "help-pictures");
            System.IO.Directory.CreateDirectory(folder);
            ThemeDefinition before = ThemeManager.Instance.CurrentTheme;
            Run(window =>
            {
                try
                {
                    string[] themes = { "dark", "light" };
                    for (int t = 0; t < themes.Length; t++)
                    {
                        ThemeManager.Instance.ApplyTheme(ThemeManager.Instance.GetThemeById(themes[t]), persist: false);
                        Choose(window, LxId);
                        Save(window, folder, themes[t] + "-main.png");
                        string[] pages = { LxId + " about", LxId + " start", LxId + " media", LxId + " install", LxId + " reference", LcdId + " start" };
                        for (int p = 0; p < pages.Length; p++)
                        {
                            RunLine(window, "ui.help.open " + pages[p]);
                            Save(window.HelpWindowForTests!, folder, themes[t] + "-" + pages[p].Replace(' ', '-') + ".png");
                        }
                    }

                    MachineHelpWindow help = window.HelpWindowForTests!;
                    help.Width = help.MinWidth;
                    help.Height = help.MinHeight;
                    PumpFor(100);
                    Button close = Buttons(help, "Close");
                    CheckBox box = NotAgain(help);
                    Assert.That(box.Bounds.Right, Is.LessThanOrEqualTo(close.Bounds.Left), "nothing overlaps at the smallest size");
                    Save(help, folder, "smallest.png");
                }
                finally
                {
                    ThemeManager.Instance.ApplyTheme(before, persist: false);
                }
            });
        }

        private static void Save(Window window, string folder, string name)
        {
            PumpFor(300);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using WriteableBitmap frame = window.CaptureRenderedFrame()!;
            string path = System.IO.Path.Combine(folder, name);
            frame.Save(path, PngBitmapEncoderOptions.Default);
            Assert.That(new System.IO.FileInfo(path).Length, Is.GreaterThan(5000), "an empty picture");
            TestContext.Out.WriteLine(path);
        }

        private static void Run(WindowTest test)
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreHelp");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                PumpFor(200);
                Assert.That(window.MayShowHelpAtStart, Is.False, "precondition: a test run never shows help by itself");
                test(window);
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        private static void Choose(MainWindow window, string machineId)
        {
            RunLine(window, "ui.machines.select " + machineId);
            PumpFor(100);
        }

        private static Button HelpButton(MainWindow window)
        {
            SideMenu menu = window.FindControl<SideMenu>("SidePanelMachines")!;
            Panel actions = (Panel)menu.DescriptionActions!;
            for (int i = 0; i < actions.Children.Count; i++)
            {
                if (actions.Children[i].Name == "MachineHelpButton") return (Button)actions.Children[i];
            }

            throw new InvalidOperationException("no ? button by the machine");
        }

        private static List<string> Titles(MachineHelpWindow window)
        {
            ListBox list = window.FindDescendantOfType<ListBox>()!;
            List<string> titles = new List<string>();
            for (int i = 0; i < list.Items.Count; i++) titles.Add((string)((ListBoxItem)list.Items[i]!).Content!);
            return titles;
        }

        private static CheckBox NotAgain(MachineHelpWindow window) => window.FindDescendantOfType<CheckBox>()!;

        private static Button Buttons(Window window, string words)
        {
            foreach (Visual visual in window.GetVisualDescendants())
            {
                if (visual is Button button && Equals(button.Content, words)) return button;
            }

            throw new InvalidOperationException("no button " + words);
        }

        private static Button Link(MachineHelpWindow window, string target)
        {
            foreach (Visual visual in window.GetVisualDescendants())
            {
                if (visual is Button { Tag: string tag } button && tag == target) return button;
            }

            throw new InvalidOperationException("no link to " + target);
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static string RunLine(MainWindow window, string line)
        {
            List<string> lines = new List<string>();
            void Capture(string text, bool isError) => lines.Add(text);
            window.HostForTests.Output.LineEmitted += Capture;
            try
            {
                window.HostForTests.RunCommand(line);
            }
            finally
            {
                window.HostForTests.Output.LineEmitted -= Capture;
            }

            return string.Join("\n", lines);
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < until)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(5);
            }
        }
    }
}
