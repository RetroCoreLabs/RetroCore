//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.PCAT;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// SCO Xenix 386 2.3.4 on a pcat386, run by the desktop app's host: logins on the serial
    /// ports, typed into the window's terminal tabs.
    /// </summary>
    /// <remarks>
    /// <para>Xenix turns on a login on a serial line with <c>enable</c>, which marks the line on in
    /// <c>/etc/ttys</c> and tells init to start a getty there (SCO Xenix System Administrator's
    /// Guide, "Adding Terminals"; enable(C)). <c>tty1a</c> is COM1 and <c>tty2a</c> is COM2, both
    /// without modem control; <c>tty1A</c> and <c>tty2A</c> are the same ports with modem control.
    /// The pcat386 has COM1 and COM2 on its standard cards.</para>
    /// <para>The disk's <c>/usr/lib/uucp/Devices</c> lists COM1 with a Hayes 2400 modem, so the
    /// getty on tty1a first runs the modem dialer; a Return from the terminal ends that, and
    /// getty asks for a key before it shows <c>login:</c> (measured 2026-11-06, see
    /// PcAtScoXenix386InstallTests). Nothing of the kind is listed for COM2. A terminal on COM1
    /// needs no dialer, so the tests that use COM1 take that line out of the copy's Devices file
    /// first, as an administrator who puts a terminal rather than a modem on COM1 would.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt386Machine))]
    public class PcAtXenix386SerialLoginTests
    {
        private const string HardDiskName = "unittest-sco-xenix-386-2.3.4-standard.img";
        private const string Password = "root!root";

        /// <summary>
        /// Turns on logins on COM2 from the console, logs in as root on the COM2 tab and runs
        /// <c>ls /</c> and <c>who</c> there.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void ScoXenix386_LogsInOnCom2_ThroughTheTerminalTab()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "xenix386-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have a COM2 tab");
            BootToRootShell(run);
            run.Type("enable tty2a\r");
            run.WaitConsole("# ", 30);

            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            LogIn(run, 1, "root", Password);
            run.Type("ls /\r");
            string ls = run.WaitTab(1, "xenix", 60);
            run.Measure("ls / on COM2 lists the kernel file", "xenix", ls.Contains("xenix", StringComparison.Ordinal) ? "xenix" : "missing", true);
            run.Type("who\r");
            string who = run.WaitTab(1, "tty2a", 60);
            run.Measure("who on COM2 names the COM2 line", "root tty2a", who.Contains("tty2a", StringComparison.Ordinal) ? "root tty2a" : who, true);
            run.PictureTab(1, "COM2 tab after ls and who");
        }

        /// <summary>
        /// Turns on logins on COM1 with the disk's Hayes 2400 line for COM1 left in uucp's Devices
        /// file, so getty first runs the modem dialer; a person at the COM1 tab presses Return when
        /// the dialer has written its commands and again when the line has gone quiet, and gets
        /// <c>login:</c> (measured on 2026-11-06 outside the app, see the class remarks).
        /// </summary>
        /// <remarks>
        /// Fails in some runs and passes in others (2026-11-21: one failed, two passed); BUGS.md
        /// row "PC/AT 386, SCO Xenix 386 2.3.4: no login on COM1 after the modem dialer" has the
        /// measurements of a good and a bad run. The COM1 event log is in every run's log file.
        /// </remarks>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void ScoXenix386_LogsInOnCom1_AfterTheModemDialer()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "xenix386-com1-dialer");
            BootToRootShell(run);
            run.Type("enable tty1a\r");
            run.WaitConsole("# ", 30);
            run.ToTab(0);
            run.WaitTab(0, "ATQ0H", 120);
            for (int press = 0; press < 6 && !run.TabNow(0).Contains("login:", StringComparison.Ordinal); press++)
            {
                run.Type("\r");
                run.WaitTabQuiet(0, 30);
            }
            if (!run.TabNow(0).Contains("login:", StringComparison.Ordinal))
            {
                // No login yet: list the processes on the console, so the log shows whether the
                // dialer (dialHA24) is still alive on tty1A and what getty is doing.
                run.ToConsole();
                run.Type("ps -ef\r");
                string ps = run.WaitConsole("# ", 30);
                Assert.Fail("no login: on COM1 after the dialer. ps -ef on the console:\n" + ps);
            }
            LogIn(run, 0, "root", Password);
            run.PictureTab(0, "COM1 tab after the dialer");
        }

        /// <summary>
        /// Turns on logins on COM1 and COM2 and adds a second user, then logs in as root on the
        /// COM1 tab and as that user on the COM2 tab, has each answer a command, and has
        /// <c>who</c> show both sessions at once.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void ScoXenix386_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "xenix386-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            AddGuest(run);
            NoModemOnCom1(run);
            run.Type("enable tty1a tty2a\r");
            run.WaitConsole("# ", 30);

            run.ToTab(0);
            run.Type("\r");
            run.WaitTab(0, "login:", 120);
            LogIn(run, 0, "root", Password);
            run.Type("expr 6 \\* 7\r");
            run.WaitTab(0, "\n42\n", 60);

            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            run.Type("guest\r");
            run.WaitTab(1, "\n$\n", 120);
            run.Type("expr 7 \\* 8\r");
            run.WaitTab(1, "\n56\n", 60);

            run.Type("who\r");
            string who = run.WaitTab(1, "tty1a", 60);
            bool both = who.Contains("root", StringComparison.Ordinal) && who.Contains("tty1a", StringComparison.Ordinal)
                && who.Contains("guest", StringComparison.Ordinal) && who.Contains("tty2a", StringComparison.Ordinal);
            run.Measure("who on COM2 lists both sessions", "root on tty1a and guest on tty2a", both ? "both" : who, both);
            run.PictureTab(0, "COM1 tab, root");
            run.PictureTab(1, "COM2 tab, guest, who");
            Assert.That(both, Is.True, "who must list root on tty1a and guest on tty2a. Tab:\n" + who);
        }

        /// <summary>
        /// Makes the disk of the setup "SCO Xenix 386 2.3.4 - serial login on COM2": a copy of the
        /// standard disk with logins on COM1 and COM2 turned on and a user <c>guest</c> with no
        /// password, shut down cleanly, saved as <c>sco-xenix-386-2.3.4-serial.img</c> and
        /// <c>unittest-sco-xenix-386-2.3.4-serial.img</c> in the HardDisks folder. The standard
        /// images are only read.
        /// </summary>
        [AvaloniaTest]
        [Explicit("writes two new disk images into the PC/AT HardDisks folder; runs for minutes")]
        public void ScoXenix386_MakesTheSerialLoginDisk()
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "xenix386-make-serial");
            try
            {
                BootToRootShell(run);
                AddGuest(run);
                NoModemOnCom1(run);
                run.Type("enable tty1a tty2a\r");
                run.WaitConsole("# ", 30);
                run.Type("grep tty.a /etc/ttys\r");
                run.WaitConsole("tty2a", 30);
                run.Type("haltsys\r");
                run.WaitConsole("Press Any Key to Reboot", 120);
                run.PictureConsole("shut down");
                run.Stop();
                File.Copy(run.DiskCopy, Path.Combine(folder, "sco-xenix-386-2.3.4-serial.img"), true);
                File.Copy(run.DiskCopy, Path.Combine(folder, "unittest-sco-xenix-386-2.3.4-serial.img"), true);
                OsTestReport.Current?.Note("Saved " + Path.Combine(folder, "sco-xenix-386-2.3.4-serial.img") + " and its unittest- copy.");
            }
            finally
            {
                run.Dispose();
            }
        }

        // Boots the disk to the console root shell, as PcAtScoXenix386InstallTests does.
        private static void BootToRootShell(PcAtSerialLoginSession run)
        {
            string first = run.WaitConsoleAny(new[] { "Boot", "Proceed with cleaning", "give root password for system maintenance" }, 240);
            if (first.Contains("Boot", StringComparison.Ordinal) && !first.Contains("Proceed with cleaning", StringComparison.Ordinal) && !first.Contains("give root password", StringComparison.Ordinal))
            {
                run.Type("\r");
                first = run.WaitConsoleAny(new[] { "Proceed with cleaning", "give root password for system maintenance" }, 240);
            }
            // Measured 2026-11-21: the unittest- disk of that day was not shut down cleanly, and
            // Xenix asks before it repairs the root file system (fsck); y repairs it on the copy.
            if (first.Contains("Proceed with cleaning", StringComparison.Ordinal))
            {
                run.Type("y\r");
                run.WaitConsole("give root password for system maintenance", 240);
            }
            run.CtrlChord(HostKey.D);
            run.WaitConsole("Enter new time", 240);
            run.Type("\r");
            run.WaitConsole("login:", 240);
            run.Type("root\r");
            run.WaitConsole("Password:", 60);
            run.Type(Password + "\r");
            run.WaitConsole("# ", 120);
            run.PictureConsole("root shell on the console");
        }

        // A second user with no password and the Bourne shell, written straight into the copy's
        // /etc/passwd (passwd(F): name:password:uid:gid:comment:home:shell).
        private static void AddGuest(PcAtSerialLoginSession run)
        {
            run.Type("echo 'guest::201:50:Guest:/tmp:/bin/sh' >> /etc/passwd\r");
            run.WaitConsole("# ", 30);
        }

        // COM1 carries a terminal, not a modem: the Hayes 2400 line for COM1 comes out of
        // /usr/lib/uucp/Devices ("ACU tty1A - 1200-2400 /usr/lib/uucp/dialHA24"), so getty on
        // tty1a no longer runs the modem dialer first (see the class remarks).
        private static void NoModemOnCom1(PcAtSerialLoginSession run)
        {
            run.Type("sed '/tty1A/d' /usr/lib/uucp/Devices > /tmp/Devices && cp /tmp/Devices /usr/lib/uucp/Devices\r");
            run.WaitConsole("# ", 30);
        }

        // Answers login:, Password: and Xenix's "TERM = (ansi)" question on a tab.
        private static void LogIn(PcAtSerialLoginSession run, int tab, string user, string password)
        {
            run.Type(user + "\r");
            run.WaitTab(tab, "Password:", 120);
            run.Type(password + "\r");
            run.WaitTab(tab, "TERM = ", 180);
            run.Type("\r");
            // The tab's lines are read with trailing blanks removed, so the root prompt "# " is
            // a line holding only "#".
            run.WaitTab(tab, "\n#\n", 120);
        }
    }
}
