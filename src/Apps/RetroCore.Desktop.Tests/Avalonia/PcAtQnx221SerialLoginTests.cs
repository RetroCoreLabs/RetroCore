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
    /// QNX 2.21 (protected-mode kernel, "QNX Version 3.21") installed on the IDE disk of a
    /// pcat386, run by the desktop app's host: logins on the serial ports, typed into the
    /// window's terminal tabs.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [OsTestReport(typeof(PcAt386Machine))]
    public class PcAtQnx221SerialLoginTests
    {
        private const string HardDiskName = "unittest-qnx-2.21-386-20MB.img";

        // The disk of the install run to its end (PcAtQnx2Tests.Diagnose_Qnx221_Install_On386 with
        // the answers in docs/qnx-2.md), 2026-11-22.
        private const string CompleteDiskName = "unittest-qnx-2.21-386-20MB-complete.img";

        /// <summary>
        /// Turns on COM2's interrupt from the console, types Ctrl-z on the COM2 tab, logs in as
        /// qnx on the COM2 tab and runs <c>files /drivers</c> and <c>tsk</c> there.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-qnx-2.21-386-20MB.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void Qnx221_LogsInOnCom2_ThroughTheTerminalTab()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "qnx221-com2");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have a COM2 tab");
            BootToShell(run);
            Com2On(run);

            run.ToTab(1);
            // QNX 2.2 Operating System manual, 5.1.6 "Logging In From A Terminal": type a
            // Ctrl-z on the terminal and login prompts for a user id.
            run.Type("\u001A");
            run.WaitTab(1, "Login:", 120);
            run.Type("qnx\r");
            run.WaitTab(1, "$\n", 120);
            run.Type("files /drivers\r");
            string files = run.WaitTab(1, "Total files:", 60);
            run.Measure("files /drivers on COM2 lists the disk driver", "/drivers/disk.atc", files.Contains("disk.atc", StringComparison.Ordinal) ? "/drivers/disk.atc" : "missing", true);
            run.Type("tsk\r");
            string tsk = run.WaitTab(1, "/cmds/tsk", 60);
            run.PictureTab(1, "COM2 tab after files and tsk");
            Assert.That(tsk, Does.Contain("  4 "), "tsk must show a task on tty 4 ($term1, COM2). Tab:\n" + tsk);
        }

        /// <summary>
        /// Turns on COM2, adds a second user, logs in as qnx on the COM1 tab and as that user on
        /// the COM2 tab, has each answer a command, and has <c>tsk</c> show both login shells at
        /// once, each on its own line and with its own user number.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot, runs for minutes; needs unittest-qnx-2.21-386-20MB.img in the PC/AT HardDisks folder and a 386 BIOS")]
        public void Qnx221_TwoUsersOnCom1AndCom2_AtTheSameTime()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, HardDiskName, "qnx221-two");
            Assert.That(run.Tabs.Count, Is.GreaterThanOrEqualTo(2), "the pcat386 must have COM1 and COM2 tabs");
            BootToShell(run);
            AddGuest(run);
            run.Type("dump /config/pass\r");
            run.WaitConsole("$ ", 30);
            run.PictureConsole("the password file");
            Com2On(run);

            run.ToTab(0);
            run.Type("\u001A");
            run.WaitTab(0, "Login:", 120);
            run.Type("qnx\r");
            run.WaitTab(0, "$\n", 120);
            run.Type("files /drivers\r");
            run.WaitTab(0, "Total files:", 60);

            run.ToTab(1);
            run.Type("\u001A");
            run.WaitTab(1, "Login:", 120);
            run.Type("guest\r");
            // Measured 2026-11-21: the shell of a user outside the privileged group 255 prompts
            // with "%", where qnx's shell prompts with "$".
            run.WaitTab(1, "%\n", 120);
            run.Type("files /config\r");
            run.WaitTab(1, "Total files:", 60);

            run.Type("tsk\r");
            string tsk = run.WaitTab(1, "/cmds/tsk", 60);
            // tsk's columns (seen 2026-11-21): Tty Program Tid State Blk Pri Flags Grp Mem ...;
            // qnx is user 255.255 and guest 0.12.
            bool com1 = false;
            bool com2 = false;
            string[] lines = tsk.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("  3 /cmds/sh", StringComparison.Ordinal) && line.Contains(" 255 255 ", StringComparison.Ordinal))
                {
                    com1 = true;
                }
                if (line.StartsWith("  4 /cmds/sh", StringComparison.Ordinal) && line.Contains("   0  12 ", StringComparison.Ordinal))
                {
                    com2 = true;
                }
            }
            run.Measure("tsk lists qnx's shell on tty 3 (COM1) and guest's on tty 4 (COM2)", "both", com1 && com2 ? "both" : tsk, com1 && com2);
            run.PictureTab(0, "COM1 tab, qnx");
            run.PictureTab(1, "COM2 tab, guest, tsk");
            Assert.That(com1 && com2, Is.True, "tsk must list a shell of user 255.255 on tty 3 and one of user 0.12 on tty 4. Tab:\n" + tsk);
        }

        /// <summary>
        /// Writes <c>qnx-2.21-386-20MB-serial.img</c> and its <c>unittest-</c> copy: the disk of the
        /// complete install with <c>stty inton=3 &gt;$term1</c> added to its start-up file
        /// <c>/config/sys.init.0</c>, so COM2 takes logins from the start. The complete-install
        /// disk is only read.
        /// </summary>
        /// <remarks>
        /// Measured 2026-11-22 on the complete-install disk: it starts with no "file busy", its
        /// start-up file runs (the clock task is in <c>tsk</c>), and boot runs
        /// <c>sys.init.&lt;node&gt;</c> first, here <c>sys.init.0</c>. The start-up file's end sets
        /// the system-up flag, so Ctrl-z works on the terminals with no <c>sysup</c> typed.
        /// </remarks>
        [AvaloniaTest]
        [Explicit("Makes the QNX 2.21 serial-login disk")]
        public void Qnx221_MakesTheSerialLoginDisk()
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, CompleteDiskName, "qnx221-make-serial");
            try
            {
                BootToShell(run);
                run.Type("echo \"stty inton=3 >$term1\" >>/config/sys.init.0\r");
                run.WaitConsole("$ ", 30);
                run.Type("dump /config/sys.init.0\r");
                string dump = run.WaitConsole("$ ", 30);
                run.PictureConsole("the start-up file");
                Assert.That(dump.Contains("inton=3", StringComparison.Ordinal), Is.True, "the start-up file must end with the stty line. Console:\n" + dump);
                run.Stop();
                File.Copy(run.DiskCopy, Path.Combine(folder, "qnx-2.21-386-20MB-serial.img"), true);
                File.Copy(run.DiskCopy, Path.Combine(folder, "unittest-qnx-2.21-386-20MB-serial.img"), true);
                OsTestReport.Current?.Note("Saved " + Path.Combine(folder, "qnx-2.21-386-20MB-serial.img") + " and its unittest- copy.");
            }
            finally
            {
                run.Dispose();
            }
        }

        /// <summary>
        /// Boots the disk written by <see cref="Qnx221_MakesTheSerialLoginDisk"/> (its
        /// <c>unittest-</c> copy) and logs qnx in on the COM2 tab with nothing typed on the
        /// console: Ctrl-z on the tab, <c>Login:</c>, qnx.
        /// </summary>
        [AvaloniaTest]
        [Explicit("OS boot gate: the QNX 2.21 serial-login disk, qnx on COM2")]
        public void Qnx221_SerialDisk_LogsInOnCom2_WithNothingTypedFirst()
        {
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, "unittest-qnx-2.21-386-20MB-serial.img", "qnx221-serial-disk");
            run.WaitConsole("Login:", 300);
            run.ToTab(1);
            run.Type("\u001A");
            run.WaitTab(1, "Login:", 120);
            run.Type("qnx\r");
            run.WaitTab(1, "$\n", 120);
            run.Type("tsk\r");
            string tsk = run.WaitTab(1, "/cmds/tsk", 60);
            bool ok = tsk.Contains("  4 /cmds/sh", StringComparison.Ordinal);
            run.Measure("tsk on the COM2 tab lists a shell on tty 4", "yes", ok ? "yes" : tsk, ok);
            run.PictureTab(1, "COM2 tab, qnx, tsk");
            Assert.That(ok, Is.True, "tsk must list a shell on tty 4 (COM2). Tab:\n" + tsk);
        }

        /// <summary>
        /// Diagnostic: boots the installed disk, logs in as qnx on the console and runs the
        /// commands in the run setting <c>QnxCommands</c> (split by <c>|</c>), saving the console
        /// after each, to find how QNX 2 names and uses its serial ports. The run setting
        /// <c>QnxDisk</c> names another disk (a name in the HardDisks folder, or a full path).
        /// </summary>
        [AvaloniaTest]
        [Explicit("Diagnostic: QNX 2.21 commands from the run settings")]
        public void Diagnose_Qnx221_SerialPorts()
        {
            string commands = TestContext.Parameters.Get("QnxCommands", "sin|tsk|stty <$mdm|stty <$tty2|stty <$tty3|stty <$tty4|stty <$tty5");
            using PcAtSerialLoginSession run = PcAtSerialLoginSession.Start("pcat386", string.Empty, TestContext.Parameters.Get("QnxDisk", HardDiskName), "qnx221-diagnose");
            BootToShell(run);
            string[] list = commands.Split('|');
            for (int i = 0; i < list.Length; i++)
            {
                run.Type(list[i] + "\r");
                run.WaitConsole("$ ", 60);
                run.PictureConsole("after " + list[i]);
            }
        }

        // Turns on COM2 for logins and lets terminals log in. QNX 2.2 Operating System manual,
        // technical note on serial ports: "COM1 (port 3F8) uses interrupt 4 while COM2 (port
        // 2F8) uses interrupt 3 ... By default, QNX only enables interrupt 4 ... you must
        // explicitly turn on interrupt 3 with the STTY command: stty inton=3" (measured
        // 2026-11-21: IMR E8 before, E0 after, and only one character came out on COM2 before).
        // QNX 2.2 Utilities manual, SYSUP: "Until this flag is set, Ctrl-z and Breaks will be
        // ignored on terminals"; it is set when /config/sys.init has run, and this disk's
        // start-up file cannot run ("3:/config/sys.init.0 : file busy" at every boot), so sysup
        // sets it by hand.
        private static void Com2On(PcAtSerialLoginSession run)
        {
            run.Type("stty inton=3 >$term1\r");
            run.WaitConsole("$ ", 30);
            run.Type("sysup\r");
            run.WaitConsole("$ ", 30);
        }

        // Two users in the password file, each with no password: qnx (user number 255.255, the
        // privileged group) and guest (0.12, home /user/guest), then password protection on.
        // QNX 2.2 Operating System manual, "Adding a new user": /config/pass has five lines per
        // user (user id, then password, user number, login directory and login command, each
        // indented by ONE tab; "If this field is left blank, then this userid does not have a
        // password ... the leading tab is still needed"). Utilities manual, PASSON: it "will cause
        // the LOGIN command to look for the file /config/pass and enforce password protection";
        // "Once passwords are enabled, they cannot be turned off" (on this copy of the disk only).
        // Measured 2026-11-21: this disk's /config/pass did not exist before (dump showed only the
        // lines written here), and without PASSON every login, guest too, ran as 255.255.
        private static void AddGuest(PcAtSerialLoginSession run)
        {
            // Measured 2026-11-21: with "/" as the login directory login answered "Directory
            // /user/guest not found", so the user gets its own directory as the manual's example
            // does (mkdir, then chattr g= m= gives it to the user).
            run.Type("mkdir /user/guest\r");
            run.WaitConsole("$ ", 30);
            run.Type("chattr /user/guest g=0 m=12\r");
            run.WaitConsole("$ ", 30);
            string[] lines = { "qnx", "\t", "\t255.255", "\t/", "\t", "guest", "\t", "\t0.12", "\t/user/guest", "\t" };
            for (int i = 0; i < lines.Length; i++)
            {
                run.Type("echo \"" + lines[i] + "\" >>/config/pass\r");
                run.WaitConsole("$ ", 30);
            }
            run.Type("passon\r");
            run.WaitConsole("$ ", 30);
        }

        // Boots the installed disk to the shell on the console as qnx.
        private static void BootToShell(PcAtSerialLoginSession run)
        {
            run.WaitConsole("Login:", 300);
            run.Type("qnx\r");
            run.WaitConsole("$ ", 120);
        }
    }
}
