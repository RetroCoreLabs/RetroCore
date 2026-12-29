//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using NUnit.Framework;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The window with the help of the commands: how it opens, its keys, and the command it puts in the console.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class CommandHelpWindowTests
    {
        /// <summary>What a test does with the open window.</summary>
        /// <param name="window">The window.</param>
        private delegate void WindowTest(MainWindow window);

        /// <summary>help typed in the console opens the window; run by a script or a program it prints text.</summary>
        [AvaloniaTest]
        public void HelpTypedInTheConsole_OpensTheWindow_AnyOtherHelpIsText()
        {
            Run(window =>
            {
                string text = RunLine(window, "help");
                Assert.That(window.CommandHelpWindowForTests, Is.Null);
                Assert.That(text, Does.Contain("Available commands").And.Contain(CommandCategories.Media));
                Assert.That(text.Split('\n').Length, Is.LessThan(25), text);

                window.HostForTests.Help.RunTyped("help", line => window.HostForTests.RunCommand(line));
                Pump();
                Assert.That(window.CommandHelpWindowForTests!.StateText, Is.EqualTo("Help"));
                Assert.That(RunLine(window, "ui.state"), Does.Contain("command help window: Help"));
                RunLine(window, "ui.help.close");
                Pump();
                Assert.That(window.CommandHelpWindowForTests, Is.Null);
            });
        }

        /// <summary>From the groups to a command with the keyboard only; Enter puts it in the console.</summary>
        [AvaloniaTest]
        public void WithTheKeyboard_ToACommand_AndOntoTheCommandLine()
        {
            Run(window =>
            {
                window.OpenCommandHelp();
                Pump();
                CommandHelpWindow help = window.CommandHelpWindowForTests!;
                ListBox list = help.FindDescendantOfType<ListBox>()!;
                Assert.That(list.SelectedIndex, Is.Zero);

                Press(help, PhysicalKey.ArrowDown);
                Assert.That(list.SelectedIndex, Is.EqualTo(1));
                Press(help, PhysicalKey.Enter);
                Assert.That(help.StateText, Is.EqualTo("Help > " + CommandCategories.Media));
                Press(help, PhysicalKey.Escape);
                Assert.That(help.StateText, Is.EqualTo("Help"));
                Assert.That(list.SelectedIndex, Is.EqualTo(1), "back on the group it came from");

                Press(help, PhysicalKey.Digit2);
                if (help.StateText == "Help") Press(help, PhysicalKey.Enter);
                HelpMenuItem first = (HelpMenuItem)((ListBoxItem)list.Items[0]!).Tag!;
                Press(help, PhysicalKey.Enter);
                Assert.That(help.StateText, Does.EndWith("> " + first.Text));
                Assert.That(Text(help).IsEffectivelyVisible, Is.True);
                Assert.That(Text(help).Text, Does.Contain("Command: " + first.Text));

                Press(help, PhysicalKey.Enter);
                Assert.That(window.CommandHelpWindowForTests, Is.Null, "the window closes");
                Assert.That(window.ConsoleInputForTests, Is.EqualTo(first.Text + " "));
                Assert.That(RunLine(window, "ui.state"), Does.Contain("command help window: closed"));
            });
        }

        /// <summary>The console gets the focus also when its panel is not on the screen yet.</summary>
        [AvaloniaTest]
        public void TheConsoleLine_HasTheFocus_WhenItsPanelIsOpenedJustNow()
        {
            ConsoleControl console = new ConsoleControl();
            console.SetInput("device.boot ");
            Window window = new Window { Content = console, Width = 400, Height = 200 };
            window.Show();
            Pump();
            window.KeyTextInput("BD0");
            Pump();
            Assert.That(console.InputText, Is.EqualTo("device.boot BD0"));
            window.Close();
        }

        /// <summary>One command by name, and a name that is no command.</summary>
        [AvaloniaTest]
        public void TheCommand_OpensOneCommand_OrSaysThereIsNone()
        {
            Run(window =>
            {
                Assert.That(RunLine(window, "ui.help.commands no.such"), Does.Contain("no command 'no.such'"));
                Pump();
                Assert.That(window.CommandHelpWindowForTests, Is.Null);
                RunLine(window, "ui.help.commands machine.start");
                Pump();
                CommandHelpWindow help = window.CommandHelpWindowForTests!;
                Assert.That(help.StateText, Does.EndWith("> machine.start"));
                RunLine(window, "ui.help.commands");
                Pump();
                Assert.That(window.CommandHelpWindowForTests, Is.SameAs(help), "one window");
                Assert.That(help.StateText, Is.EqualTo("Help"));
            });
        }

        /// <summary>
        /// Every command module of the program names a group the help knows, so no command is hidden under Other.
        /// </summary>
        [AvaloniaTest]
        public void EveryCommandModule_NamesAKnownGroup()
        {
            Run(window =>
            {
                List<string> without = new List<string>();
                int modules = 0;
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int a = 0; a < assemblies.Length; a++)
                {
                    string name = assemblies[a].GetName().Name ?? string.Empty;
                    if (!name.StartsWith("RetroCore.", StringComparison.Ordinal) || name.EndsWith("Tests", StringComparison.Ordinal)) continue;
                    Type[] types = assemblies[a].GetTypes();
                    for (int t = 0; t < types.Length; t++)
                    {
                        CommandModuleAttribute? module = types[t].GetCustomAttribute<CommandModuleAttribute>();
                        if (module == null) continue;
                        modules++;
                        if (!CommandCategories.IsKnown(module.Category)) without.Add(types[t].FullName + ": " + module.Category);
                    }
                }

                Assert.That(modules, Is.GreaterThan(40), "precondition: the modules were found");
                Assert.That(without, Is.Empty);
            });
        }

        /// <summary>Saves pictures of the window, for looking at it. Set RETROCORE_HELP_PICTURES to a folder.</summary>
        [AvaloniaTest]
        [Explicit("Writes pictures to the folder named by RETROCORE_HELP_PICTURES.")]
        public void Pictures()
        {
            string folder = Environment.GetEnvironmentVariable("RETROCORE_HELP_PICTURES") ?? throw new InvalidOperationException("RETROCORE_HELP_PICTURES names no folder");
            Run(window =>
            {
                window.OpenCommandHelp();
                Pump();
                CommandHelpWindow help = window.CommandHelpWindowForTests!;
                Save(help, folder, "groups.png");
                Press(help, PhysicalKey.Enter);
                Save(help, folder, "commands.png");
                Press(help, PhysicalKey.Enter);
                Save(help, folder, "command.png");
            });
        }

        private static void Save(Window window, string folder, string file)
        {
            Pump();
            using global::Avalonia.Media.Imaging.WriteableBitmap? picture = window.CaptureRenderedFrame();
            picture!.Save(System.IO.Path.Combine(folder, file));
        }

        private static SelectableTextBlock Text(CommandHelpWindow help)
        {
            foreach (Visual visual in help.GetVisualDescendants())
            {
                if (visual is SelectableTextBlock { Name: "CommandHelpText" } text) return text;
            }

            throw new InvalidOperationException("no text");
        }

        private static void Press(Window window, PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            if (window.IsVisible) window.KeyReleaseQwerty(key, RawInputModifiers.None); // Enter and Esc can close it
            Pump();
        }

        private static void Pump()
        {
            for (int i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        private static void Run(WindowTest test)
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreCommandHelp");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                Pump();
                test(window);
            }
            finally
            {
                window.Close();
                Pump();
            }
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
    }
}
