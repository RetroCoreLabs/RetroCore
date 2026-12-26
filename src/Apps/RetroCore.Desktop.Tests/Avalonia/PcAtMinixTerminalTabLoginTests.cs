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
using System.Text;
using System.Threading;
using Avalonia.Headless.NUnit;
using RetroCore.Abstractions.Paths;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// MINIX on a pcat386, run by the RetroCore host the window uses: the login prompt comes up
    /// in the tty0 terminal tab, and keys typed with that tab in front reach the guest and are
    /// answered there.
    /// </summary>
    /// <remarks>
    /// <para>The pieces are the window's own: <see cref="RetroCoreHost"/> starts the machine and
    /// makes the terminals, <see cref="TerminalTabViewModel.ForHost"/> makes the tabs, a key
    /// goes in through the engine's input queue after <see cref="EmulationEngine.SetInputConsole"/>
    /// (what the window does when a terminal tab comes to the front), and the text is read off the
    /// tab's own terminal screen. Only the window around them is missing.</para>
    /// <para>MINIX turns on logins on COM1 (its tty00) from its ttytab file: the test adds the line
    /// on the console and tells init to read the file again (MINIX manual pages ttytab(5) and
    /// init(8)). On tty00 MINIX asks root for a password; the test stops at that prompt, since
    /// whether root may log in there without one is MINIX's own rule.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtMinixTerminalTabLoginTests
    {
        private const string HardDiskName = "unittest-minix-2.0.4-64MB.img";

        /// <summary>
        /// Boots MINIX from the hard disk, logs in on the console, turns on COM1 logins, then waits
        /// for <c>login:</c> on the tty0 tab, types root there and waits for <c>Password:</c>.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder and a 386 BIOS")]
        public void Minix_LoginPromptOnTheTty0Tab_AnswersWhatIsTypedThere()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            Assert.That(File.Exists(image), Is.True, "The MINIX hard-disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-tab-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            File.SetAttributes(copy, FileAttributes.Normal);

            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            StringBuilder log = new StringBuilder();
            try
            {
                host.RunCommand("machine.start pcat386");
                PcAt386Machine? machine = host.Engine.CurrentMachine as PcAt386Machine;
                Assert.That(machine, Is.Not.Null, "pcat386 must start");
                host.Engine.FullSpeed = true;
                bool mounted = false;
                host.Engine.Invoke(() =>
                {
                    mounted = machine!.MountHardDiskFile(0, copy);
                    machine.Reset();
                });
                Assert.That(mounted, Is.True, "mount the MINIX hard disk on IDE unit 0");

                List<TerminalTabViewModel> tabs = TerminalTabViewModel.ForHost(host);
                Assert.That(tabs.Count, Is.GreaterThan(0), "the machine must have terminal tabs");
                Assert.That(tabs[0].Port.Name, Is.EqualTo("tty0"));

                // When the boot monitor shows its menu it waits there: press = as a person would.
                // Measured 2026-11-06: with the app's saved pcat386 settings MINIX went straight
                // to login: with no menu, so the menu is waited for only until login: shows.
                string first = WaitForConsoleEither(host, machine!, "Start Minix", "login:", 180, log);
                if (!first.Contains("login:", StringComparison.Ordinal))
                {
                    Type(host, "=");
                    WaitForConsole(host, machine!, "login:", 180, log);
                }
                Type(host, "root\r");
                WaitForConsole(host, machine!, "#", 60, log);
                Type(host, "echo 'tty00 vt100 getty' >> /etc/ttytab\r");
                Type(host, "kill -1 1\r");

                // The tty0 tab comes to the front: from now on keys go to COM1.
                host.Engine.SetInputConsole(tabs[0].Port);
                WaitForTab(host, 0, "login:", 120, log);
                Type(host, "root\r");
                string tab = WaitForTab(host, 0, "Password:", 60, log);
                Assert.That(tab.Contains("login: root"), Is.True, "the tab must show the name typed into it. Tab:\n" + tab);
            }
            finally
            {
                string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-tab.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                // Let go of the disk copy before deleting it: measured 2026-11-06, a delete with the
                // disk still mounted failed and left the 70 MB copy in the temp folder.
                if (host.Engine.CurrentMachine is PcAt386Machine mountedOn)
                {
                    host.Engine.TryInvoke(() => mountedOn.UnmountHardDisk(0), 5000);
                }
                host.Shutdown();
                File.Delete(copy);
            }
        }

        // Each character as one typed key, through the engine's input queue (the window's path).
        private static void Type(RetroCoreHost host, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                while (!host.Engine.Input.TryEnqueue(HostInputEvent.Text(text[i])))
                {
                    Thread.Sleep(5);
                }
                Thread.Sleep(30);
            }
            Thread.Sleep(300);
        }

        // Waits up to 'seconds' for either text on the machine's own screen; returns the screen.
        private static string WaitForConsoleEither(RetroCoreHost host, PcAt386Machine machine, string one, string other, int seconds, StringBuilder log)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                host.Engine.TryInvoke(() => { screen = TextPage(machine); }, 2000);
                if (screen.Contains(one, StringComparison.Ordinal) || screen.Contains(other, StringComparison.Ordinal))
                {
                    log.Append("---- console has \"").Append(one).Append("\" or \"").Append(other).Append("\":\n").Append(screen);
                    return screen;
                }
                Thread.Sleep(250);
            }
            log.Append("---- console had neither \"").Append(one).Append("\" nor \"").Append(other).Append("\":\n").Append(screen);
            Assert.Fail("the console showed neither \"" + one + "\" nor \"" + other + "\" in " + seconds + " s. Screen:\n" + screen);
            return screen;
        }

        // Waits up to 'seconds' for the text on the machine's own screen (the VGA text page).
        private static string WaitForConsole(RetroCoreHost host, PcAt386Machine machine, string text, int seconds, StringBuilder log)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                host.Engine.TryInvoke(() => { screen = TextPage(machine); }, 2000);
                if (screen.Contains(text, StringComparison.Ordinal))
                {
                    log.Append("---- console has \"").Append(text).Append("\":\n").Append(screen);
                    return screen;
                }
                Thread.Sleep(250);
            }
            log.Append("---- console never had \"").Append(text).Append("\":\n").Append(screen);
            Assert.Fail("the console did not show \"" + text + "\" in " + seconds + " s. Screen:\n" + screen);
            return screen;
        }

        // Waits up to 'seconds' for the text on terminal tab 'index' (its own VT100 screen).
        private static string WaitForTab(RetroCoreHost host, int index, string text, int seconds, StringBuilder log)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                host.Engine.TryInvoke(() => { screen = TabText(host, index); }, 2000);
                if (screen.Contains(text, StringComparison.Ordinal))
                {
                    log.Append("---- tab ").Append(index).Append(" has \"").Append(text).Append("\":\n").Append(screen);
                    return screen;
                }
                Thread.Sleep(250);
            }
            log.Append("---- tab ").Append(index).Append(" never had \"").Append(text).Append("\":\n").Append(screen);
            Assert.Fail("terminal tab " + index + " did not show \"" + text + "\" in " + seconds + " s. Tab:\n" + screen);
            return screen;
        }

        // The tab's terminal screen, one line per row, trailing blanks removed.
        private static string TabText(RetroCoreHost host, int index)
        {
            RetroCore.Chips.Terminal.Terminals.TerminalAnsi terminal = host.Terminals.Display(index).Terminal;
            StringBuilder text = new StringBuilder();
            for (int y = 0; y < terminal.ScreenHeight; y++)
            {
                text.Append(terminal.GetViewLine(y).TrimEnd()).Append('\n');
            }
            return text.ToString();
        }

        // The 80x25 colour text page at B8000h: every even byte is a character.
        private static string TextPage(PcAt386Machine machine)
        {
            StringBuilder text = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte c = machine.Bus.ReadMemory(0xB8000u + (uint)(row * 160 + col * 2));
                    text.Append(c >= 0x20 && c < 0x7F ? (char)c : ' ');
                }
                text.Append('\n');
            }
            return text.ToString();
        }
    }
}
