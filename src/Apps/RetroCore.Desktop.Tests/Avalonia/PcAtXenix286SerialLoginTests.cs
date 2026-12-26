//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.PCAT;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// SCO Xenix 286 2.1.3 on a pcat286, from the kept hard disk, run by the desktop app's host:
    /// logins on the serial ports, typed into the window's terminal tabs.
    /// </summary>
    /// <remarks>
    /// <para>Read on the kept disk 2026-11-22: <c>/etc/ttys</c> has 14 lines, the console and
    /// tty02 to tty14 (each line: a 1 or 0 for on or off, the <c>/etc/gettydefs</c> label, the
    /// device name), and no line for the serial ports <c>/dev/tty1a</c> (COM1) and
    /// <c>/dev/tty2a</c> (COM2), which exist. There is no <c>enable</c> for terminals:
    /// <c>/bin/enable</c> is the print spooler's (owner lp). gettydefs label <c>m</c> is 9600
    /// baud, the one the console lines use. So the tests add a line <c>1mtty2a</c> (and
    /// <c>1mtty1a</c>) and restart Xenix (<c>haltsys</c>, a key, the normal start), so init
    /// reads <c>/etc/ttys</c> with them; a hangup signal to init took this Xenix to its
    /// single-user question instead (measured 2026-11-22). There is no <c>/usr/lib/uucp/Devices</c>, so no modem dialer runs on
    /// COM1. Root has no password; root's <c>.profile</c> runs <c>tset -m ansi:ansi -m :\?ansi</c>,
    /// which asks <c>TERM = (ansi)</c> on a terminal it does not know.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt286Machine))]
    public class PcAtXenix286SerialLoginTests
    {
        private const string HardDiskName = "unittest-sco-xenix-286-2.1.3-installed.img";

        /// <summary>
        /// Turns on logins on COM2 from the console, logs in as root on the COM2 tab and runs
        /// <c>who</c> there.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: SCO Xenix 286 2.1.3, a login on COM2 through the terminal tab")]
        public void ScoXenix286_LogsInOnCom2_ThroughTheTerminalTab()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat286", string.Empty, HardDiskName, "xenix286-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat286 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            LinesOn(run, "1mtty2a");
            Restart(run);
            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            LogIn(run, 1, "root");
            run.Type("who\r");
            string who = run.WaitTab(1, "#\n", 60);
            bool ok = who.Contains("root", StringComparison.Ordinal) && who.Contains("tty2a", StringComparison.Ordinal);
            run.Measure("who on the COM2 tab lists root on tty2a", "yes", ok ? "yes" : who, ok);
            run.PictureTab(1, "COM2 tab, root, who");
            Assert.That(ok, Is.True, "who on the COM2 tab must list root on tty2a. Tab:\n" + who);
        }

        /// <summary>
        /// Root on the COM1 tab and guest on the COM2 tab at the same time; <c>who</c> lists both.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: SCO Xenix 286 2.1.3, two users on COM1 and COM2 at once")]
        public void ScoXenix286_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat286", string.Empty, HardDiskName, "xenix286-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat286 must have COM1 and COM2 tabs");
            BootToRootShell(run);
            AddGuest(run);
            LinesOn(run, "1mtty1a");
            LinesOn(run, "1mtty2a");
            Restart(run);
            run.ToTab(0);
            run.Type("\r");
            run.WaitTab(0, "login:", 120);
            LogIn(run, 0, "root");
            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            run.Type("guest\r");
            run.WaitTab(1, "$\n", 120);
            run.Type("who\r");
            string who = run.WaitTab(1, "$\n", 60);
            bool both = who.Contains("tty1a", StringComparison.Ordinal) && who.Contains("guest", StringComparison.Ordinal) && who.Contains("tty2a", StringComparison.Ordinal);
            run.Measure("who on COM2 lists root on tty1a and guest on tty2a", "both", both ? "both" : who, both);
            run.PictureTab(0, "COM1 tab, root");
            run.PictureTab(1, "COM2 tab, guest, who");
            Assert.That(both, Is.True, "who must list root on tty1a and guest on tty2a. Tab:\n" + who);
        }

        /// <summary>
        /// Writes <c>sco-xenix-286-2.1.3-serial.img</c> and its <c>unittest-</c> copy: the kept disk
        /// with logins on COM1 and COM2 and the user guest, shut down with <c>haltsys</c>. The
        /// kept disk is only read.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Makes the SCO Xenix 286 2.1.3 serial-login disk")]
        public void ScoXenix286_MakesTheSerialLoginDisk()
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat286", string.Empty, HardDiskName, "xenix286-make-serial");
            try
            {
                BootToRootShell(run);
                AddGuest(run);
                LinesOn(run, "1mtty1a");
                LinesOn(run, "1mtty2a");
                run.Type("grep tty.a /etc/ttys\r");
                run.WaitConsole("# ", 30);
                run.Type("haltsys\r");
                run.WaitConsole("Reboot", 180);
                run.PictureConsole("shut down");
                run.Stop();
                File.Copy(run.DiskCopy, Path.Combine(folder, "sco-xenix-286-2.1.3-serial.img"), true);
                File.Copy(run.DiskCopy, Path.Combine(folder, "unittest-sco-xenix-286-2.1.3-serial.img"), true);
                OsTestReport.Current?.Note("Saved " + Path.Combine(folder, "sco-xenix-286-2.1.3-serial.img") + " and its unittest- copy.");
            }
            finally
            {
                run.Dispose();
            }
        }

        /// <summary>
        /// Boots the disk written by <see cref="ScoXenix286_MakesTheSerialLoginDisk"/> (its
        /// <c>unittest-</c> copy) and logs guest in on the COM2 tab, with nothing changed on the
        /// console first.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: the SCO Xenix 286 2.1.3 serial-login disk, guest on COM2")]
        public void ScoXenix286_SerialDisk_LogsInOnCom2_WithNothingChangedFirst()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat286", string.Empty, "unittest-sco-xenix-286-2.1.3-serial.img", "xenix286-serial-disk");
            BootToRootShell(run);
            run.ToTab(1);
            run.Type("\r");
            run.WaitTab(1, "login:", 120);
            run.Type("guest\r");
            run.WaitTab(1, "$\n", 120);
            run.Type("who\r");
            string who = run.WaitTab(1, "$\n", 60);
            bool ok = who.Contains("guest", StringComparison.Ordinal) && who.Contains("tty2a", StringComparison.Ordinal);
            run.Measure("who on the COM2 tab lists guest on tty2a", "yes", ok ? "yes" : who, ok);
            run.PictureTab(1, "COM2 tab, guest, who");
            Assert.That(ok, Is.True, "who on the COM2 tab must list guest on tty2a. Tab:\n" + who);
        }

        /// <summary>
        /// Diagnostic: boots the kept disk to root's shell and runs the commands in the run
        /// setting <c>XenixCommands</c> (split by <c>|</c>), saving the console after each.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Diagnostic: Xenix 286 commands from the run settings")]
        public void Diagnose_ScoXenix286_SerialPorts()
        {
            string commands = TestContext.Parameters.Get("XenixCommands", "cat /etc/ttys|ls /dev/tty*|grep tty /usr/lib/uucp/Devices|ls -l /bin/enable /etc/enable|cat /.profile");
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat286", string.Empty, HardDiskName, "xenix286-diagnose");
            BootToRootShell(run);
            string[] list = commands.Split('|');
            for (int i = 0; i < list.Length; i++)
            {
                run.Type(list[i] + "\r");
                run.WaitConsole("# ", 60);
                run.PictureConsole("after " + list[i]);
            }
        }

        // Boots the disk to root's shell on the console (docs/sco-xenix-286-2.1.3.md, "Try it
        // yourself": Enter at Boot, Ctrl+D at the maintenance question, Enter for the time,
        // root with no password).
        private static void BootToRootShell(PcAtSerialLoginSession run)
        {
            run.WaitConsole("Boot", 240);
            run.Type("\r");
            run.WaitConsole("give root password for system maintenance", 300);
            run.CtrlChord(HostKey.D);
            run.WaitConsole("Enter new time", 240);
            run.Type("\r");
            run.WaitConsole("login:", 240);
            run.Type("root\r");
            run.WaitConsole("# ", 120);
            run.PictureConsole("root shell on the console");
        }

        // Adds a line to /etc/ttys (on, gettydefs label m, device). init reads the file when it
        // starts the logins; a hangup signal does not make it read it again here: measured
        // 2026-11-22, "kill -1 1" took this Xenix to "Type CONTROL-d to proceed with normal
        // startup", the single-user question of a fresh start.
        private static void LinesOn(PcAtSerialLoginSession run, string line)
        {
            run.Type("echo " + line + " >> /etc/ttys\r");
            run.WaitConsole("# ", 30);
        }

        // Shuts Xenix down with haltsys, presses a key for the reboot it offers, and boots to
        // root's shell again, so init starts the logins of the new /etc/ttys lines.
        private static void Restart(PcAtSerialLoginSession run)
        {
            run.Type("haltsys\r");
            run.WaitConsole("Reboot", 180);
            run.Type("\r");
            BootToRootShell(run);
        }

        // A second user with no password and the Bourne shell, written into /etc/passwd
        // (name:password:uid:gid:comment:home:shell).
        private static void AddGuest(PcAtSerialLoginSession run)
        {
            run.Type("echo 'guest::201:50:Guest:/tmp:/bin/sh' >> /etc/passwd\r");
            run.WaitConsole("# ", 30);
        }

        // Logs root in on a tab: no password, then Enter at tset's "TERM = (ansi)" question,
        // then root's prompt (a line holding only "#", trailing blanks removed).
        private static void LogIn(PcAtSerialLoginSession run, int tab, string user)
        {
            run.Type(user + "\r");
            run.WaitTab(tab, "TERM = ", 180);
            run.Type("\r");
            run.WaitTab(tab, "#\n", 120);
        }
    }
}
