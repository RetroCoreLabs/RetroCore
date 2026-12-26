//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.PCAT;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// ELKS 0.9.2 on a pcat286, from its 1.44 MB floppy, run by the desktop app's host: logins on
    /// the serial ports, typed into the window's terminal tabs.
    /// </summary>
    /// <remarks>
    /// The floppy's <c>/etc/inittab</c> (read from the image 2026-11-21) starts in run level 1
    /// (<c>id:1:initdefault:</c>, "single user tty1 only") and has the serial lines ready:
    /// <c>s0:2346:respawn:/bin/getty /dev/ttyS0</c> and <c>s1:46:respawn:/bin/getty /dev/ttyS1
    /// 9600</c>; run level 6 is "multiuser console and serial".
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt286Machine))]
    public class PcAtElks092SerialLoginTests
    {
        private const string FloppyName = "elks-0.9.2-fd1440-minix.img";

        /// <summary>
        /// Diagnostic: boots the floppy, logs in as root on the console and runs the commands in
        /// the run setting <c>ElksCommands</c> (split by <c>|</c>), saving the console after each.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Diagnostic: ELKS commands from the run settings")]
        public void Diagnose_Elks092_SerialPorts()
        {
            string commands = TestContext.Parameters.Get("ElksCommands", "ls /bin|ls /sbin|ls /dev|ps");
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartFromFloppy("pcat286", string.Empty, FloppyName, "elks092-diagnose");
            BootToRootShell(run);
            string[] list = commands.Split('|');
            for (int i = 0; i < list.Length; i++)
            {
                run.Type(list[i] + "\r");
                run.WaitConsole("# ", 60);
                run.PictureConsole("after " + list[i]);
            }
        }

        /// <summary>
        /// Boots the floppy, switches init to run level 6 and logs root in on the COM2 terminal tab.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: ELKS 0.9.2, a login on COM2 through the terminal tab")]
        public void Elks092_LogsInOnCom2_ThroughTheTerminalTab()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartFromFloppy("pcat286", string.Empty, FloppyName, "elks092-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat286 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            SerialLinesOn(run);
            run.ToTab(1);
            LogIn(run, 1, "root");
            run.Type("ps\r");
            string ps = run.WaitTab(1, "#\n", 60);
            bool ok = HasShell(ps, "S1", "root");
            run.Measure("ps lists root's shell on ttyS1 (COM2)", "yes", ok ? "yes" : ps, ok);
            run.PictureTab(1, "COM2 tab, root, ps");
            Assert.That(ok, Is.True, "ps on the COM2 tab must list a shell of root on S1. Tab:\n" + ps);
        }

        /// <summary>
        /// Adds a second user, switches to run level 6 and logs root in on COM1 and tester on
        /// COM2 at the same time; ps on the console must list both shells.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: ELKS 0.9.2, two users on COM1 and COM2 at once")]
        public void Elks092_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartFromFloppy("pcat286", string.Empty, FloppyName, "elks092-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat286 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            AddTester(run);
            SerialLinesOn(run);
            run.ToTab(0);
            LogIn(run, 0, "root");
            run.ToTab(1);
            LogIn(run, 1, "tester");
            run.ToConsole();
            run.Type("ps\r");
            string ps = run.WaitConsole("# ", 60);
            bool com1 = HasShell(ps, "S0", "root");
            bool com2 = HasShell(ps, "S1", "tester");
            run.Measure("ps lists root's shell on ttyS0 (COM1) and tester's on ttyS1 (COM2)", "both", com1 && com2 ? "both" : ps, com1 && com2);
            run.PictureTab(0, "COM1 tab, root");
            run.PictureTab(1, "COM2 tab, tester");
            run.PictureConsole("console, ps");
            Assert.That(com1 && com2, Is.True, "ps must list root's shell on S0 and tester's on S1. Console:\n" + ps);
        }

        /// <summary>
        /// Writes a new floppy that starts in run level 6 (console and both serial ports) and has
        /// the user tester: <c>elks-0.9.2-serial.img</c> and its <c>unittest-</c> copy in the
        /// PC/AT <c>Disks</c> folder. The floppy it starts from is not changed.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Makes the ELKS 0.9.2 serial-login floppy")]
        public void Elks092_MakesTheSerialLoginFloppy()
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartFromFloppy("pcat286", string.Empty, FloppyName, "elks092-make-serial");
            BootToRootShell(run);
            AddTester(run);
            run.Type("sed 's/^id:1:/id:6:/' /etc/inittab > /tmp/inittab && cp /tmp/inittab /etc/inittab && sync\r");
            run.WaitConsole("# ", 60);
            run.Type("cat /etc/inittab\r");
            string text = run.WaitConsole("# ", 30);
            run.PictureConsole("inittab now");
            Assert.That(text.Contains("id:6:initdefault", StringComparison.Ordinal), Is.True, "inittab must start in run level 6. Console:\n" + text);
            run.Type("sync\r");
            run.WaitConsole("# ", 30);
            string target = Path.Combine(folder, "elks-0.9.2-serial.img");
            run.SaveFloppy(target);
            File.Copy(target, Path.Combine(folder, "unittest-elks-0.9.2-serial.img"), true);
            OsTestReport.Current?.Note("Saved " + target + " and its unittest- copy.");
        }

        /// <summary>
        /// Boots the floppy written by <see cref="Elks092_MakesTheSerialLoginFloppy"/> (its
        /// <c>unittest-</c> copy) and logs tester in on the COM2 tab with nothing typed on the
        /// console first: the floppy itself starts in run level 6.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: the ELKS 0.9.2 serial-login floppy, tester on COM2")]
        public void Elks092_SerialFloppy_LogsInOnCom2_WithNothingTypedFirst()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartFromFloppy("pcat286", string.Empty, "unittest-elks-0.9.2-serial.img", "elks092-serial-floppy");
            run.WaitConsole("login:", 300);
            run.ToTab(1);
            LogIn(run, 1, "tester");
            run.Type("echo $HOME\r");
            string tab = run.WaitTab(1, "$\n", 60);
            bool ok = tab.Contains("\n/tmp\n", StringComparison.Ordinal);
            run.Measure("tester's shell on COM2 prints its home /tmp", "/tmp", ok ? "/tmp" : tab, ok);
            run.PictureTab(1, "COM2 tab, tester");
            Assert.That(ok, Is.True, "tester's shell on the COM2 tab must print /tmp. Tab:\n" + tab);
        }

        // Boots the floppy to root's shell on the console (root has no password).
        private static void BootToRootShell(PcAtSerialLoginSession run)
        {
            run.WaitConsole("login:", 300);
            run.Type("root\r");
            run.WaitConsole("# ", 120);
            run.PictureConsole("root shell on the console");
        }

        // Run level 6 is "multiuser console and serial" in the floppy's inittab: init starts
        // getty on /dev/ttyS0 (COM1) and /dev/ttyS1 (COM2, 9600 baud). Measured 2026-11-21 with ps.
        private static void SerialLinesOn(PcAtSerialLoginSession run)
        {
            run.Type("init 6\r");
            run.WaitConsole("# ", 60);
        }

        // A second user with no password and the shell, written into the in-memory floppy's
        // /etc/passwd (name:password:uid:gid:comment:home:shell).
        private static void AddTester(PcAtSerialLoginSession run)
        {
            run.Type("echo 'tester::201:100:Tester:/tmp:/bin/sh' >> /etc/passwd && cat /etc/passwd\r");
            run.WaitConsole("# ", 30);
            run.PictureConsole("tester added");
        }

        // Answers getty's login: on a tab and waits for the shell. root's prompt is "# ", other
        // users' "$ "; the tab's lines are read with trailing blanks removed.
        private static void LogIn(PcAtSerialLoginSession run, int tab, string user)
        {
            run.WaitTab(tab, "login:", 120);
            run.Type(user + "\r");
            run.WaitTab(tab, user == "root" ? "#\n" : "$\n", 120);
        }

        // True when a ps line (columns PID GRP TTY USER STAT ...) is a shell of user on tty.
        private static bool HasShell(string ps, string tty, string user)
        {
            string[] lines = ps.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Contains(" " + tty + " " + user + " ", StringComparison.Ordinal) && line.Contains("sh", StringComparison.Ordinal) && !line.Contains("getty", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }
}