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
using NUnit.Framework;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Machines.TDV2200;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The ND-100's console on an emulated TDV 2200 in the main window: the terminal runs its real
    /// firmware, shows what the ND-100 prints, and keys typed in the window go through it to the ND-100.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class EmulatedTerminalWindowTests
    {
        // Only a limit for a test that will never come right: the terminal's own start-up test
        // takes some seconds of its time, and more of ours on a PC that is busy.
        private const int LongestWait = 120_000;

        private MainWindow _window = null!;

        private RetroCoreHost Host => _window.HostForTests;

        private IReadOnlyList<TerminalTabViewModel> Tabs => ((MainWindowViewModel)_window.DataContext!).Docking.TerminalTabs;

        [AvaloniaTest]
        public void Nd100Console_OnATdv2200_ShowsTheTextAndTakesTheKeys()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("nd100-tdv2200");
            TestRoms.CopyInto(temp.Path, typeof(TDV2200Machine));
            RetroCoreHost.SuppressBackgroundServices = true;
            Themes.ThemeManager settings = Themes.ThemeManager.Instance;
            bool dapBefore = settings.DapEnabled;
            settings.DapEnabled = false; // the test must not take the program's debugger port
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            global::Avalonia.Application.Current!.Styles.Add(dockTheme);
            ViewLocator locator = new ViewLocator();
            global::Avalonia.Application.Current!.DataTemplates.Add(locator);
            _window = new MainWindow("nd100");
            try
            {
                _window.Show();
                Wait(() => Host.Engine.CurrentMachine != null, "the ND-100 starts");

                Assert.That(Host.RunCommand("console.terminal tdv2200"), Is.True);
                EmulatedConsoleTerminal holder = Host.EmulatedTerminal;
                Assert.That(holder.Terminal, Is.InstanceOf<TDV2200Machine>());
                TDV2200Machine terminal = (TDV2200Machine)holder.Terminal!;
                Wait(() => Tabs.Count > 0 && Tabs[Tabs.Count - 1].TerminalEngine == holder.Engine, "the terminal gets a tab");
                Wait(() => terminal.LampLit(4), "the terminal is on its line");

                // The operator's console answers while the processor stands still: 100/ gives what the
                // memory word at 100 octal holds.
                Assert.That(Host.RunCommand("machine.reset"), Is.True);
                Type("100/");
                Wait(() => ScreenHas(terminal, "100/"), "the ND-100 answers on the terminal's screen", () => Screen(terminal) + Environment.NewLine + "keys to the terminal: " + _window.TerminalTakesKeysForTests + ", ND-100 " + Host.Engine.CurrentMachine!.RunState + ", running " + Host.Engine.AutoRun);

                // The text screen in front takes the keys again; the terminal stays where it is.
                Assert.That(Host.RunCommand("console.show"), Is.True);
                Wait(() => !holder.InFront && !_window.TerminalTakesKeysForTests, "the text screen comes in front");
                Assert.That(holder.Terminal, Is.SameAs(terminal));

                Assert.That(Host.RunCommand("console.terminal text"), Is.True);
                Wait(() => Tabs.Count == 0 || Tabs[Tabs.Count - 1].TerminalEngine == null, "the tab goes with the terminal");
            }
            finally
            {
                _window.Close();
                settings.DapEnabled = dapBefore;
                global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                global::Avalonia.Application.Current!.DataTemplates.Remove(locator);
            }
        }

        // What a person's keyboard gives the window: the key, and the character it makes.
        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                PhysicalKey key = text[i] switch
                {
                    '0' => PhysicalKey.Digit0,
                    '1' => PhysicalKey.Digit1,
                    '/' => PhysicalKey.Slash,
                    _ => throw new ArgumentOutOfRangeException(nameof(text)),
                };
                _window.KeyPressQwerty(key, RawInputModifiers.None);
                _window.KeyTextInput(text[i].ToString());
                _window.KeyReleaseQwerty(key, RawInputModifiers.None);
            }
        }

        private string Screen(TDV2200Machine terminal)
        {
            string[] rows = Array.Empty<string>();
            Host.EmulatedTerminal.Engine!.Invoke(() => rows = ((IScreenTextMachine)terminal).ReadScreenText());
            return string.Join(Environment.NewLine, rows).TrimEnd();
        }

        private bool ScreenHas(TDV2200Machine terminal, string text)
        {
            return Screen(terminal).Contains(text, StringComparison.Ordinal);
        }

        private delegate string Seen();

        private void Wait(S370UiCondition condition, string what, Seen? seen = null)
        {
            bool held = S370UiSession.PumpUntil(() =>
            {
                _window.TickTimersForTests();
                return condition();
            }, LongestWait);
            Assert.That(held, Is.True, what + (seen == null ? string.Empty : Environment.NewLine + seen()));
        }
    }
}
