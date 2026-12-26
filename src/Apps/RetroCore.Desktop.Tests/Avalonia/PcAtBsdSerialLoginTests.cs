//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using System.Runtime.CompilerServices;
using RetroCore.Machines.PCAT;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// FreeBSD 2.2.8 and NetBSD 1.3.3 from their installed disks, run by the desktop app's host:
    /// logins on the serial ports, typed into the window's terminal tabs.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt386Machine))]
    public class PcAtBsdSerialLoginTests
    {
        // Both disks are type 32 (1024 x 15 x 17, 127.5 MB) of the CS4031 board's AMI BIOS; the
        // pcat386's BIOS has no type that holds them, so its mount refuses them.
        private const string Board = "pcat486-cs4031";

        // No mouse, so COM1 is a terminal (tty0 says "terminal"): the board's mouse setting
        // defaults to a serial mouse on COM1 and takes the port over (measured 2026-11-22 with
        // --tty0=terminal alone: COM1's modem status read 00, no carrier, and getty never opened
        // the line).
        private const string Args = "--mouse=none";

        // FreeBSD 2.2.8 (read on the disk 2026-11-22): sio0 at 3F8 IRQ 4 and sio1 at 2F8 IRQ 3,
        // /etc/ttys has ttyd0..ttyd3 "/usr/libexec/getty std.9600" dialup off secure.
        private static readonly Bsd FreeBsd = new Bsd("unittest-freebsd-2.2.8.img", "FreeBSD 2.2.8", "freebsd228", "ttyd0", "ttyd1", "freebsd-2.2.8-serial.img", false);

        // NetBSD 1.3.3: com0 and com1, /etc/ttys lines tty00 and tty01.
        private static readonly Bsd NetBsd = new Bsd("unittest-netbsd-1.3.3.img", "NetBSD 1.3.3", "netbsd133", "tty00", "tty01", "netbsd-1.3.3-serial.img", true);

        /// <summary>FreeBSD 2.2.8: root logs in on the COM2 terminal tab once ttyd1 is on.</summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: FreeBSD 2.2.8, a login on COM2 through the terminal tab")]
        public void FreeBsd228_LogsInOnCom2_ThroughTheTerminalTab()
        {
            LogsInOnCom2(FreeBsd);
        }

        /// <summary>FreeBSD 2.2.8: root on COM1 and tester on COM2 at once.</summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: FreeBSD 2.2.8, two users on COM1 and COM2 at once")]
        public void FreeBsd228_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            TwoUsers(FreeBsd);
        }

        /// <summary>
        /// FreeBSD 2.2.8: writes <c>freebsd-2.2.8-serial.img</c> and its <c>unittest-</c> copy, with
        /// logins on COM1 and COM2 and the user tester. The installed disk is not changed.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Makes the FreeBSD 2.2.8 serial-login disk")]
        public void FreeBsd228_MakesTheSerialLoginDisk()
        {
            MakeDisk(FreeBsd);
        }

        /// <summary>NetBSD 1.3.3: root logs in on the COM2 terminal tab once tty01 is on.</summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: NetBSD 1.3.3, a login on COM2 through the terminal tab")]
        public void NetBsd133_LogsInOnCom2_ThroughTheTerminalTab()
        {
            LogsInOnCom2(NetBsd);
        }

        /// <summary>NetBSD 1.3.3: root on COM1 and tester on COM2 at once.</summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: NetBSD 1.3.3, two users on COM1 and COM2 at once")]
        public void NetBsd133_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            TwoUsers(NetBsd);
        }

        /// <summary>
        /// NetBSD 1.3.3: writes <c>netbsd-1.3.3-serial.img</c> and its <c>unittest-</c> copy, with
        /// logins on COM1 and COM2 and the user tester. The installed disk is not changed.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Makes the NetBSD 1.3.3 serial-login disk")]
        public void NetBsd133_MakesTheSerialLoginDisk()
        {
            MakeDisk(NetBsd);
        }

        private static void LogsInOnCom2(Bsd os)
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartWithCmos(Board, Args, os.Disk, SetupCmos(os.Setup), os.Log + "-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the board must have COM1 and COM2 tabs");
            BootToRootShell(run);
            LinesOn(run, os, os.Com2);
            run.ToTab(1);
            LogIn(run, os, 1, "root");
            run.Type("who\r");
            string tab = run.WaitTab(1, "#\n", 60);
            bool ok = tab.Contains("root", StringComparison.Ordinal) && tab.Contains(os.Com2, StringComparison.Ordinal);
            run.Measure("who on the COM2 tab lists root on " + os.Com2, "yes", ok ? "yes" : tab, ok);
            run.PictureTab(1, "COM2 tab, root, who");
            Assert.That(ok, Is.True, "who on the COM2 tab must list root on " + os.Com2 + ". Tab:\n" + tab);
        }

        private static void TwoUsers(Bsd os)
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartWithCmos(Board, Args, os.Disk, SetupCmos(os.Setup), os.Log + "-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the board must have COM1 and COM2 tabs");
            BootToRootShell(run);
            AddTester(run);
            LinesOn(run, os, os.Com1);
            LinesOn(run, os, os.Com2);
            run.ToTab(0);
            LogIn(run, os, 0, "root");
            run.ToTab(1);
            LogIn(run, os, 1, "tester");
            run.Type("who\r");
            string who = run.WaitTab(1, "$\n", 60);
            bool com1 = HasLine(who, "root", os.Com1);
            bool com2 = HasLine(who, "tester", os.Com2);
            run.Measure("who lists root on " + os.Com1 + " (COM1) and tester on " + os.Com2 + " (COM2)", "both", com1 && com2 ? "both" : who, com1 && com2);
            run.PictureTab(0, "COM1 tab, root");
            run.PictureTab(1, "COM2 tab, tester, who");
            Assert.That(com1 && com2, Is.True, "who must list root on " + os.Com1 + " and tester on " + os.Com2 + ". Tab:\n" + who);
        }

        private static void MakeDisk(Bsd os)
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            PcAtSerialLoginSession run = PcAtSerialLoginSession.StartWithCmos(Board, Args, os.Disk, SetupCmos(os.Setup), os.Log + "-make-serial");
            try
            {
                BootToRootShell(run);
                AddTester(run);
                LinesOn(run, os, os.Com1);
                LinesOn(run, os, os.Com2);
                run.Type("grep '^" + os.Com1 + "' /etc/ttys; grep '^" + os.Com2 + "' /etc/ttys\r");
                run.WaitConsole("# ", 30);
                run.PictureConsole("ttys now");
                // halt(8): the kernel writes "syncing disks... done" once every buffer is on the
                // disk, then "The operating system has halted." and "Please press any key to
                // reboot." (seen 2026-11-22 on both systems). "halted" alone is no sign: syslog
                // prints "halt: halted by root" before the sync.
                run.Type("halt\r");
                string end = run.WaitConsole("any key to reboot", 300);
                Assert.That(end.Contains("syncing disks... done", StringComparison.Ordinal), Is.True, "the kernel must sync the disks before it stops. Console:\n" + end);
                run.PictureConsole("halted");
                run.Stop();
                File.Copy(run.DiskCopy, Path.Combine(folder, os.SerialDisk), true);
                File.Copy(run.DiskCopy, Path.Combine(folder, "unittest-" + os.SerialDisk), true);
                OsTestReport.Current?.Note("Saved " + Path.Combine(folder, os.SerialDisk) + " and its unittest- copy.");
            }
            finally
            {
                run.Dispose();
            }
        }

        /// <summary>
        /// Diagnostic: boots the disk named by the run setting <c>BsdDisk</c> on the board
        /// <c>BsdBoard</c>, logs in as root on the console and runs the commands in
        /// <c>BsdCommands</c> (split by <c>~</c>), saving the console after each.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Diagnostic: BSD commands from the run settings")]
        public void Diagnose_Bsd_SerialPorts()
        {
            string disk = TestContext.Parameters.Get("BsdDisk", "unittest-freebsd-2.2.8.img");
            string setup = TestContext.Parameters.Get("BsdSetup", "FreeBSD 2.2.8");
            string commands = TestContext.Parameters.Get("BsdCommands", "grep ttyd /etc/ttys~dmesg | grep sio");
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.StartWithCmos(Board, Args, disk, SetupCmos(setup), "bsd-diagnose");
            BootToRootShell(run);
            string[] list = commands.Split('~');
            for (int i = 0; i < list.Length; i++)
            {
                run.Type(list[i] + "\r");
                run.WaitConsole("# ", 120);
                run.PictureConsole("after " + i);
            }
        }

        // Boots the disk to root's shell on the console (root has no password). NetBSD asks for
        // the terminal type first ("Terminal type? [pc3]", seen 2026-11-22); Enter takes pc3.
        private static void BootToRootShell(PcAtSerialLoginSession run)
        {
            run.WaitConsole("login:", 900);
            run.Type("root\r");
            string seen = run.WaitConsoleAny(new[] { "# ", "[pc3]" }, 120);
            if (seen.TrimEnd().EndsWith("[pc3]", StringComparison.Ordinal))
            {
                run.Type("\r");
                run.WaitConsole("# ", 60);
            }
            run.PictureConsole("root shell on the console");
        }

        // Turns the ttys(5) line of a port on (its status field "off" becomes "on") and has init
        // read the file again (init(8): SIGHUP).
        private static void LinesOn(PcAtSerialLoginSession run, Bsd os, string tty)
        {
            run.Type("sed -e '/^" + tty + "/s/off/on/' /etc/ttys > /tmp/ttys && cp /tmp/ttys /etc/ttys && kill -HUP 1\r");
            run.WaitConsole("# ", 30);
        }

        // A second user with no password and the Bourne shell, written into master.passwd
        // (name:password:uid:gid:class:change:expire:gecos:home:shell) and the password databases
        // rebuilt from it (pwd_mkdb(8)).
        private static void AddTester(PcAtSerialLoginSession run)
        {
            run.Type("echo 'tester::1001:20::0:0:Tester:/tmp:/bin/sh' >> /etc/master.passwd && pwd_mkdb -p /etc/master.passwd && grep tester /etc/passwd\r");
            run.WaitConsole("# ", 60);
            run.PictureConsole("tester added");
        }

        // Answers getty's login: on a tab and waits for the shell: root's prompt ends in "#",
        // the Bourne shell's in "$" (the tab's lines are read with trailing blanks removed).
        // NetBSD's root .profile asks for the terminal type ("Terminal type? [unknown]" on a
        // serial line, seen 2026-11-22); the tab is answered vt100.
        private static void LogIn(PcAtSerialLoginSession run, Bsd os, int tab, string user)
        {
            run.WaitTab(tab, "login:", 180);
            run.Type(user + "\r");
            if (user == "root" && os.AsksTerminalType)
            {
                run.WaitTab(tab, "[unknown]", 120);
                run.Type("vt100\r");
            }
            run.WaitTab(tab, user == "root" ? "#\n" : "$\n", 120);
        }

        // True when a line of who's output names the user and the tty.
        private static bool HasLine(string text, string user, string tty)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(user + " ", StringComparison.Ordinal) && lines[i].Contains(tty, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // The checked-in setup's BIOS settings (setups/pcat486-cs4031/<setup>/Nvram).
        private static string SetupCmos(string setup, [CallerFilePath] string callerFile = "")
        {
            // The PCAT package is found by its name; callerFile is no longer used for this.
            return Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Machines.PCAT"), "setups", Board, setup, "Nvram", "cmos-" + Board + ".bin");
        }

        // One BSD's disk, setup, run-log name, the ttys names of COM1 and COM2 and the name of the
        // serial-login disk the disk maker writes.
        private sealed class Bsd
        {
            public Bsd(string disk, string setup, string log, string com1, string com2, string serialDisk, bool asksTerminalType)
            {
                Disk = disk;
                Setup = setup;
                Log = log;
                Com1 = com1;
                Com2 = com2;
                SerialDisk = serialDisk;
                AsksTerminalType = asksTerminalType;
            }

            public string Disk { get; }

            public string Setup { get; }

            public string Log { get; }

            public string Com1 { get; }

            public string Com2 { get; }

            public string SerialDisk { get; }

            public bool AsksTerminalType { get; }
        }
    }
}
