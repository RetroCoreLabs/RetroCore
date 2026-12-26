//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// QNX 2 (Quantum Software Systems, the late-1980s QNX) on the PC/AT: QNX 2.15C (1989, four
    /// 360 KB floppies, runs on a PC, AT or PS/2) and QNX 2.21 for AT and PS/2 (1993, one
    /// 1.44 MB floppy) boot from the floppy, log in as <c>qnx</c> and run commands at the shell.
    /// </summary>
    /// <remarks>
    /// <para>The images are the user's, in the PC/AT media folder as <c>Disks/qnx-2.15c-boot.img</c>,
    /// <c>Disks/qnx-2.15c-bootutil.img</c> and <c>Disks/qnx-2.21-at.img</c>. They are read into
    /// memory and mounted from there, so the files are never written; a missing file fails the
    /// test (never skips). Where they come from: <c>docs/qnx-2.md</c>.</para>
    /// <para>Explicit: an OS boot runs for minutes. Run by name. With the run setting
    /// <c>DocsPictures=1</c> they also write the pictures of the docs page.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtQnx2Tests
    {
        private const string Boot215 = "qnx-2.15c-boot.img";
        private const string Util215 = "qnx-2.15c-bootutil.img";
        private const string Disk221 = "qnx-2.21-at.img";

        /// <summary>
        /// QNX 2.15C boots from its 360 KB boot floppy on the 80286 PC/AT, logs in as <c>qnx</c>
        /// and runs <c>date</c> and, from the Boot Utilities disk, <c>files</c>.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the QNX 2.15C floppy images in the PC/AT Disks folder")]
        public void Qnx215c_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands()
        {
            Qnx215c(PcAtTestBios.New286(PcAtTestBios.Award286), "286");
        }

        /// <summary>
        /// The same on the 80386 PC/AT with the DTK BIOS.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the QNX 2.15C floppy images in the PC/AT Disks folder")]
        public void Qnx215c_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands()
        {
            Qnx215c(PcAtTestBios.New386(PcAtTestBios.Dtk386), "386");
        }

        /// <summary>
        /// QNX 2.21 for AT and PS/2 boots from its 1.44 MB floppy on the 80286 PC/AT, logs in as
        /// <c>qnx</c> and runs <c>date</c> and <c>files</c>.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the QNX 2.21 floppy image in the PC/AT Disks folder")]
        public void Qnx221_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands()
        {
            Qnx221(PcAtTestBios.New286(PcAtTestBios.Award286), "286");
        }

        /// <summary>
        /// The same on the 80386 PC/AT with the DTK BIOS.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the QNX 2.21 floppy image in the PC/AT Disks folder")]
        public void Qnx221_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands()
        {
            Qnx221(PcAtTestBios.New386(PcAtTestBios.Dtk386), "386");
        }

        /// <summary>
        /// QNX 2.21, installed by its own <c>install</c> program onto a 20 MB IDE disk with the
        /// protected-mode kernel chosen, starts from that disk on the 386 with no floppy, runs
        /// in protected mode, logs in as <c>qnx</c> and runs <c>date</c> and <c>files</c>.
        /// </summary>
        /// <remarks>
        /// The disk is <c>HardDisks/unittest-qnx-2.21-386-20MB.img</c> in the PC/AT media folder, made by
        /// <see cref="Diagnose_Qnx221_Install_On386"/> with the answers on the docs page
        /// (2026-11-20). The test boots a temp copy.
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the installed QNX 2.21 disk in the PC/AT HardDisks folder")]
        public void Qnx221_On386_BootsFromTheInstalledHardDisk_InProtectedMode()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-qnx-2.21-386-20MB.img");
            Assert.That(File.Exists(image), Is.True, "The installed QNX 2.21 disk must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-qnx2-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("installed hard disk (the run used a temp copy)", image);
            try
            {
                PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the QNX disk as C:");
                // The protected-mode kernel signs on as "QNX Version 3.21", where the floppy
                // (real-mode kernel) reads "QNX Version 2.21". That is what QNX itself calls it:
                // QNX's knowledge base says QNX2 and QNX3 are the same software, QNX3 being the
                // protected-mode version and QNX2 the real-mode one (qnx.com, QNX 4 knowledge base).
                string screen = BootAndLogIn(machine, "QNX Version 3.21", "at-386-221-hd");
                bool protectedMode = (machine.Cpu80x86.Registers.CR0 & 1u) != 0;
                OsTestReport.Current?.Measure("CPU mode at the shell (CR0 bit 0)", "protected mode", protectedMode ? "protected mode" : "real mode", protectedMode);
                Assert.That(protectedMode, Is.True, "the installed disk boots the protected-mode kernel os.2.21atp");
                Type(machine, "files /drivers\r");
                screen = RunUntil(machine, "Total files:", 100, "files /drivers");
                Shot(machine, "typed files /drivers and Enter", "the drivers, unpacked by the install", "at-386-221-hd-05-files-drivers");
                Assert.That(screen, Does.Contain("/drivers/disk.atc"), "files must list the caching AT disk driver. Screen:\n" + screen);
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Diagnostic: QNX 2.21's <c>install</c> on the 386 with an empty 20 MB disk (AT drive
        /// type 2), answering with the run setting <c>QnxAnswers</c> (answers split by <c>|</c>,
        /// <c>~</c> is Enter) and printing each screen the installer stops on.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: walks QNX 2.21's install with answers from the run settings")]
        public void Diagnose_Qnx221_Install_On386()
        {
            string disk = Image(Disk221);
            string hdd = Path.Combine(Path.GetTempPath(), "retrocore-qnx2-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
            {
                fs.SetLength(615L * 4 * 17 * 512);
            }
            try
            {
                PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
                Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount the empty disk as C:");
                Assert.That(machine.MountFloppy(0, File.ReadAllBytes(disk), Disk221), Is.True, "mount the QNX 2.21 floppy in A:");
                BootAndLogIn(machine, "QNX Version 2.21", "diag-221");
                string[] answers = TestContext.Parameters.Get("QnxAnswers", string.Empty).Split('|');
                Type(machine, "install\r");
                for (int a = 0; a <= answers.Length; a++)
                {
                    string screen = RunUntilStill(machine, 60, 3000);
                    TestContext.Progress.WriteLine("=== stop " + a + "\n" + screen);
                    if (a == answers.Length || answers[a].Length == 0)
                    {
                        break;
                    }
                    Answer(machine, answers[a]);
                }
                machine.UnmountHardDisk(0);
                // QnxKeepDiskAs: a file to copy the disk to at the end, to look at or boot later.
                string keep = TestContext.Parameters.Get("QnxKeepDiskAs", string.Empty);
                if (keep.Length > 0)
                {
                    File.Copy(hdd, keep, true);
                }
            }
            finally
            {
                try { File.Delete(hdd); } catch (IOException) { }
            }
        }

        // Types an answer: ~ is Enter, > the down arrow, < the up arrow, anything else the key
        // with that character.
        private static void Answer(PcAtMachineBase machine, string answer)
        {
            IInputMachine input = machine;
            for (int i = 0; i < answer.Length; i++)
            {
                char ch = answer[i];
                if (ch == '>' || ch == '<')
                {
                    HostKey key = ch == '>' ? HostKey.Down : HostKey.Up;
                    input.KeyDown(key);
                    machine.Run(300_000);
                    input.KeyUp(key);
                    machine.Run(300_000);
                    OsTestReport.Current?.Note("pressed the " + (ch == '>' ? "down" : "up") + " arrow");
                    continue;
                }
                Type(machine, ch == '~' ? "\r" : ch.ToString());
            }
        }

        // Runs until the text page has not changed for the given number of 2-million-instruction
        // chunks, or the budget of chunks is spent. Diagnostic use only: it finds where an
        // interactive program waits for input.
        private static string RunUntilStill(PcAtMachineBase machine, int still, int budget)
        {
            string last = ReadTextPage(machine);
            int same = 0;
            for (int c = 0; c < budget && same < still; c++)
            {
                machine.Run(2_000_000);
                string screen = ReadTextPage(machine);
                // The top line is left out: QNX's clock there changes every second.
                same = screen.Substring(81) == last.Substring(81) ? same + 1 : 0;
                last = screen;
            }
            return last;
        }

        private static void Qnx215c(PcAtMachineBase machine, string board)
        {
            string boot = Image(Boot215);
            string utilities = Image(Util215);
            OsTestReport.Current?.Media("boot floppy (mounted from memory; the file is never written)", boot);
            OsTestReport.Current?.Media("Boot Utilities floppy (mounted from memory)", utilities);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(boot), Boot215), Is.True, "mount the QNX 2.15C boot floppy in A:");
            string screen = BootAndLogIn(machine, "QNX Version 2.15C", "at-" + board + "-215c");

            // The Boot Utilities disk in the same drive: files and the drivers are on it.
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(utilities), Util215), Is.True, "put the Boot Utilities floppy in A:");
            OsTestReport.Current?.Step("took the boot floppy out of A: and put the Boot Utilities floppy in", "nothing on the screen yet", null);
            Type(machine, "files /drivers\r");
            screen = RunUntil(machine, "Total files: 12", 100, "files /drivers");
            Shot(machine, "typed files /drivers and Enter", "the twelve disk and graphics drivers", "at-" + board + "-215c-05-files-drivers");
            Assert.That(screen, Does.Contain("/drivers/disk.at"), "files must list the AT disk driver. Screen:\n" + screen);
            Assert.That(screen, Does.Contain("Total blocks: 220   Total files: 12"), "files must count the drivers. Screen:\n" + screen);
        }

        private static void Qnx221(PcAtMachineBase machine, string board)
        {
            string disk = Image(Disk221);
            OsTestReport.Current?.Media("QNX 2.21 floppy (mounted from memory; the file is never written)", disk);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(disk), Disk221), Is.True, "mount the QNX 2.21 floppy in A:");
            string screen = BootAndLogIn(machine, "QNX Version 2.21", "at-" + board + "-221");

            // On this disk files is packed, as /cmds/files.z (QNX 2.2 Installation Note, "some
            // of the utilities on the operating system disk are packed to conserve space"):
            // unpack it and let everyone run it, as the note says, then run it.
            Type(machine, "unpack /cmds/files.z\r");
            screen = RunUntilCount(machine, "$ ", Count(screen, "$ ") + 1, 100, "unpack");
            Type(machine, "chattr /cmds/files a=+e\r");
            screen = RunUntilCount(machine, "$ ", Count(screen, "$ ") + 1, 100, "chattr");
            Shot(machine, "typed unpack /cmds/files.z and chattr /cmds/files a=+e", "the shell prompt back after each", "at-" + board + "-221-05-unpack");
            Type(machine, "files /drivers\r");
            screen = RunUntil(machine, "Total files:", 100, "files /drivers");
            Shot(machine, "typed files /drivers and Enter", "the drivers on the floppy", "at-" + board + "-221-06-files-drivers");
            Assert.That(screen, Does.Contain("/drivers/disk.at"), "files must list the AT disk driver. Screen:\n" + screen);
        }

        // Boots from A:, answers the date prompt when QNX asks (it reads the clock chip on an AT
        // and asks only when the chip says the time is not valid), logs in as qnx, and runs
        // date. Returns the screen after date.
        private static string BootAndLogIn(PcAtMachineBase machine, string signOn, string pictures)
        {
            machine.Reset();
            string screen = string.Empty;
            bool dated = false;
            for (int c = 0; c < 400 && !screen.Contains("Login:"); c++)
            {
                screen = RunUntil(machine, "Login:", 1, "boot");
                if (!dated && screen.Contains("Please enter date"))
                {
                    Shot(machine, "power on, floppy in A:", "QNX asks for the date", pictures + "-00-date-prompt");
                    Type(machine, "20 nov 89 10 30 am\r");
                    dated = true;
                }
            }
            Shot(machine, dated ? "typed the date \"20 nov 89 10 30 am\" and Enter" : "power on, floppy in A:", "the sign-on and the Login: prompt", pictures + "-01-login");
            Assert.That(screen, Does.Contain(signOn), "QNX must print its sign-on. Screen:\n" + screen);
            Assert.That(screen, Does.Contain("Login:"), "QNX must reach its login prompt. Screen:\n" + screen);

            Type(machine, "qnx\r");
            screen = RunUntilCount(machine, "$ ", Count(screen, "$ ") + 1, 100, "login");
            Shot(machine, "typed qnx and Enter", "the $ prompt of the shell", pictures + "-02-shell");
            // Which mode the CPU is in at the shell: bit 0 of CR0 (the 286's MSW) is the
            // protection-enable bit.
            bool protectedMode = (machine.Cpu80x86.Registers.CR0 & 1u) != 0;
            OsTestReport.Current?.Option("CPU mode at the shell (CR0 bit 0)", protectedMode ? "protected mode" : "real mode");
            TestContext.Progress.WriteLine("CPU mode at the shell: " + (protectedMode ? "protected" : "real"));

            Type(machine, "date\r");
            screen = RunUntilCount(machine, "$ ", Count(screen, "$ ") + 1, 100, "date");
            Shot(machine, "typed date and Enter", "the date and time", pictures + "-03-date");
            if (dated)
            {
                Assert.That(screen, Does.Contain("20-Nov-89"), "date must print the date typed at boot. Screen:\n" + screen);
            }

            return screen;
        }

        private static string Image(string name)
        {
            string path = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", name);
            Assert.That(File.Exists(path), Is.True, "The QNX image must be at " + path);
            return path;
        }

        // Runs the machine until the text is on the screen or the budget (in chunks of 1 million
        // instructions) is spent; prints the screen each time it changes.
        private static string RunUntil(PcAtMachineBase machine, string text, int millions, string what)
        {
            return RunUntilCount(machine, text, 1, millions, what);
        }

        private static string RunUntilCount(PcAtMachineBase machine, string text, int times, int millions, string what)
        {
            string screen = ReadTextPage(machine);
            string last = screen;
            for (int c = 0; c < millions; c++)
            {
                machine.Run(1_000_000);
                screen = ReadTextPage(machine);
                if (screen != last)
                {
                    TestContext.Progress.WriteLine("--- " + what + ", CS:EIP " + machine.Cpu80x86.Registers.State.CS.ToString("X4") + ":"
                        + machine.Cpu80x86.Registers.State.EIP.ToString("X8") + "\n" + screen);
                    last = screen;
                }
                if (Count(screen, text) >= times)
                {
                    break;
                }
            }
            return screen;
        }

        private static void Shot(PcAtMachineBase machine, string sent, string seen, string name)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report != null)
            {
                report.Step(sent, seen, report.SaveScreen(machine.Video, name));
                report.ScreenText(name, ReadTextPage(machine));
            }
            GuestDesktopDriver.DocsPicture(machine, "qnx-2", name);
        }

        private static void Type(PcAtMachineBase machine, string text)
        {
            OsTestReport.Current?.Note("typed: " + text.Replace("\r", "<Enter>"));
            IInputMachine input = machine;
            input.SetTextInputMode(true);
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                machine.Run(300_000);
            }
        }

        private static int Count(string text, string word)
        {
            int n = 0;
            int at = text.IndexOf(word, System.StringComparison.Ordinal);
            while (at >= 0)
            {
                n++;
                at = text.IndexOf(word, at + word.Length, System.StringComparison.Ordinal);
            }
            return n;
        }

        private static string ReadTextPage(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
