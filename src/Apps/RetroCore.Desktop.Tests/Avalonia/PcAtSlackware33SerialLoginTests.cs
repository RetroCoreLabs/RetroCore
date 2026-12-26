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
    /// Slackware 3.3 (Linux 2.0.30) installed on the IDE disk of a pcat386, run by the desktop
    /// app's host: logins on the serial ports, typed into the window's terminal tabs.
    /// </summary>
    /// <remarks>
    /// <para>Linux starts a login on a serial line from <c>/etc/inittab</c>: init runs and
    /// restarts each <c>respawn</c> line in the current run level, and <c>init q</c> makes it read
    /// the file again (inittab(5), init(8)). The disk's own inittab carries the serial lines
    /// ready, commented out: <c>#s1:12345:respawn:/sbin/agetty 19200 ttyS0 vt100</c> and the same
    /// <c>s2</c> line for <c>ttyS1</c> (read from the disk image 2026-11-21). ttyS0 is COM1 and
    /// ttyS1 is COM2. The tests take the <c>#</c> off those two lines on a copy of the disk.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt386Machine))]
    public class PcAtSlackware33SerialLoginTests
    {
        private const string HardDiskName = "unittest-slackware-3.3-installed.img";

        // The root file system is unpacked from no floppy here, but the docs start the installed
        // disk with 15 232 KB above 1 MB (docs/slackware-3.3.md, "Start the installed disk").
        private const string Args = "--ext-ram=15232";

        /// <summary>
        /// Turns on the login on COM2 from the console, logs in as root on the COM2 tab and runs
        /// <c>ls /</c> and <c>who</c> there.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-slackware-3.3-installed.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void Slackware33_LogsInOnCom2_ThroughTheTerminalTab()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", Args, HardDiskName, "slackware33-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have a COM2 tab");
            BootToRootShell(run);
            SerialLinesOn(run, "2");

            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            LogIn(run, 1, "root");
            run.Type("ls /\r");
            string ls = run.WaitTab(1, "vmlinuz", 60);
            run.Measure("ls / on COM2 lists the kernel file", "vmlinuz", ls.Contains("vmlinuz", StringComparison.Ordinal) ? "vmlinuz" : "missing", true);
            run.Type("who\r");
            string who = run.WaitTab(1, "ttyS1", 60);
            run.Measure("who on COM2 names the COM2 line", "root ttyS1", who.Contains("ttyS1", StringComparison.Ordinal) ? "root ttyS1" : who, true);
            run.PictureTab(1, "COM2 tab after ls and who");
        }

        /// <summary>
        /// Turns on logins on COM1 and COM2 and adds a second user, then logs in as root on the
        /// COM1 tab and as that user on the COM2 tab, has each answer a command, and has
        /// <c>who</c> show both sessions at once.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-slackware-3.3-installed.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void Slackware33_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", Args, HardDiskName, "slackware33-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            AddTester(run);
            SerialLinesOn(run, "12");

            run.ToTab(0);
            run.Type("\r");
            run.WaitTab(0, "login:", 120);
            LogIn(run, 0, "root");
            run.Type("expr 6 \\* 7\r");
            run.WaitTab(0, "\n42\n", 60);

            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            run.Type("tester\r");
            run.WaitTab(1, "$\n", 120);
            run.Type("expr 7 \\* 8\r");
            run.WaitTab(1, "\n56\n", 60);

            run.Type("who\r");
            string who = run.WaitTab(1, "ttyS0", 60);
            bool both = who.Contains("root", StringComparison.Ordinal) && who.Contains("ttyS0", StringComparison.Ordinal)
                && who.Contains("tester", StringComparison.Ordinal) && who.Contains("ttyS1", StringComparison.Ordinal);
            run.Measure("who on COM2 lists both sessions", "root on ttyS0 and tester on ttyS1", both ? "both" : who, both);
            run.PictureTab(0, "COM1 tab, root");
            run.PictureTab(1, "COM2 tab, tester, who");
            Assert.That(both, Is.True, "who must list root on ttyS0 and tester on ttyS1. Tab:\n" + who);
        }

        /// <summary>
        /// Makes the disk of the setup "Slackware 3.3 - serial login on COM2": a copy of the
        /// installed disk with logins on COM1 and COM2 turned on and a user <c>tester</c> with no
        /// password, shut down cleanly, saved as <c>slackware-3.3-serial.img</c> and
        /// <c>unittest-slackware-3.3-serial.img</c> in the HardDisks folder. The installed images
        /// are only read.
        /// </summary>
        [AvaloniaTest]
        [Explicit("writes two new disk images into the PC/AT HardDisks folder; runs for minutes")]
        public void Slackware33_MakesTheSerialLoginDisk()
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", Args, HardDiskName, "slackware33-make-serial");
            try
            {
                BootToRootShell(run);
                AddTester(run);
                SerialLinesOn(run, "12");
                run.Type("grep ttyS /etc/inittab\r");
                run.WaitConsole("# ", 30);
                // halt(8): init runs rc.0, which unmounts the file systems, and the kernel says so.
                run.Type("halt\r");
                run.WaitConsole("System halted", 180);
                run.PictureConsole("shut down");
                run.Stop();
                File.Copy(run.DiskCopy, Path.Combine(folder, "slackware-3.3-serial.img"), true);
                File.Copy(run.DiskCopy, Path.Combine(folder, "unittest-slackware-3.3-serial.img"), true);
                OsTestReport.Current?.Note("Saved " + Path.Combine(folder, "slackware-3.3-serial.img") + " and its unittest- copy.");
            }
            finally
            {
                run.Dispose();
            }
        }

        // Boots the installed disk to root's shell on the console (root has no password).
        private static void BootToRootShell(PcAtSerialLoginSession run)
        {
            run.WaitConsole("darkstar login:", 600);
            run.Type("root\r");
            run.WaitConsole("# ", 120);
            run.PictureConsole("root shell on the console");
        }

        // Takes the # off the inittab lines s1 (ttyS0, COM1) and/or s2 (ttyS1, COM2) and has init
        // read the file again. ports is "1", "2" or "12".
        private static void SerialLinesOn(PcAtSerialLoginSession run, string ports)
        {
            run.Type("sed 's/^#s\\([" + ports + "]\\):/s\\1:/' /etc/inittab > /tmp/inittab && cp /tmp/inittab /etc/inittab && init q\r");
            run.WaitConsole("# ", 30);
        }

        // A second user with no password and the Bourne shell, written straight into the copy's
        // /etc/passwd (passwd(5): name:password:uid:gid:comment:home:shell; gid 100 is users).
        // Slackware 3.3 keeps the passwords in /etc/shadow: measured 2026-11-21, with an empty
        // field in /etc/passwd alone login still asked for a password and refused the empty one.
        // So the passwd field is x and the shadow line has an empty password (shadow(5):
        // name:password:lastchange:min:max:warn:inactive:expire:). The name is not guest: the
        // disk already has a locked guest (guest:x:405 in passwd, guest:* in shadow; measured
        // 2026-11-21), and login uses the first line.
        private static void AddTester(PcAtSerialLoginSession run)
        {
            run.Type("echo 'tester:x:201:100:Tester:/tmp:/bin/sh' >> /etc/passwd && echo 'tester::10000:0:99999:7:::' >> /etc/shadow\r");
            run.WaitConsole("# ", 30);
            run.Type("ls -l /etc/shadow; grep tester /etc/passwd /etc/shadow\r");
            run.WaitConsole("# ", 30);
            run.PictureConsole("tester added");
        }

        // Answers login: for a user with no password and waits for root's prompt "darkstar:~#".
        private static void LogIn(PcAtSerialLoginSession run, int tab, string user)
        {
            run.Type(user + "\r");
            // The tab's lines are read with trailing blanks removed, so the prompt "darkstar:~# "
            // ends a line in "#".
            run.WaitTab(tab, "#\n", 120);
        }
    }
}
