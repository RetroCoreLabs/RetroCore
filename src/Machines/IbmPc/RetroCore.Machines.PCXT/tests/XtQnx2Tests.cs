//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// QNX 2.15C (Quantum Software Systems, 1989, four 360 KB floppies) on the PC/XT: boots from
    /// its boot floppy, logs in as <c>qnx</c> and runs commands at the shell, from the boot disk
    /// and from the Boot Utilities disk put in the same drive.
    /// </summary>
    /// <remarks>
    /// <para>The images are the user's, in the PCXT media folder as <c>Disks/qnx-2.15c-boot.img</c>
    /// and <c>Disks/qnx-2.15c-bootutil.img</c>. They are read into memory and mounted from there,
    /// so the files are never written; a missing file fails the test (never skips). Where they
    /// come from is on the PC/AT docs page <c>docs/qnx-2.md</c>.</para>
    /// <para>QNX 2 runs its own floppy, keyboard, timer and screen drivers, so this checks the
    /// machine's floppy controller, DMA, timer and keyboard far more than a DOS boot does.</para>
    /// <para>Explicit: an OS boot runs for minutes. Run by name. With the run setting
    /// <c>DocsPictures=1</c> it also writes the pictures of the docs page.</para>
    /// </remarks>
    [TestFixture]
    public class XtQnx2Tests
    {
        private const int Chunk = 1_000_000;
        private const string BootDisk = "qnx-2.15c-boot.img";
        private const string UtilitiesDisk = "qnx-2.15c-bootutil.img";

        /// <summary>
        /// QNX 2.15C boots from its boot floppy in A:, takes the date, logs in as <c>qnx</c>; the
        /// shell runs <c>date</c>, and, with the Boot Utilities disk in A:,
        /// <c>files</c> lists its drivers and commands.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the QNX 2.15C floppy images in the PCXT Disks folder")]
        public void Qnx215c_BootsFromTheFloppy_LogsIn_AndRunsCommands()
        {
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcXtMachine)), "Disks");
            string boot = Path.Combine(disks, BootDisk);
            string utilities = Path.Combine(disks, UtilitiesDisk);
            Assert.That(File.Exists(boot), Is.True, "The QNX 2.15C boot floppy must be at " + boot);
            Assert.That(File.Exists(utilities), Is.True, "The QNX 2.15C Boot Utilities floppy must be at " + utilities);
            OsTestReport.Current?.Media("boot floppy (mounted from memory; the file is never written)", boot);
            OsTestReport.Current?.Media("Boot Utilities floppy (mounted from memory)", utilities);

            PcXtMachine machine = new PcXtMachine();
            RetroCore.Machines.PCAT.Tests.PcFamilyReport.Describe(machine);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(boot), BootDisk), Is.True, "mount the QNX boot floppy in A:");
            machine.Reset();

            // On a PC QNX asks for the date (QNX 2.1 manual, "Booting QNX": "On a PC, QNX will
            // prompt you for today's date").
            string screen = RunUntil(machine, "Please enter date", 200, "boot");
            Shot(machine, "power on, boot floppy in A:", "QNX asks for the date", "01-date-prompt");
            Assert.That(screen, Does.Contain("Please enter date"), "QNX must start and ask for the date. Screen:\n" + screen);

            // The date in the form the prompt shows: dd mon yy hh mm am|pm.
            Type(machine, "20 nov 89 10 30 am\r");
            screen = RunUntil(machine, "Login:", 200, "after the date");
            Shot(machine, "typed the date \"20 nov 89 10 30 am\" and Enter", "the sign-on and the Login: prompt", "02-login");
            Assert.That(screen, Does.Contain("QNX Version 2.15C"), "QNX must print its sign-on. Screen:\n" + screen);
            Assert.That(screen, Does.Contain("Login:"), "QNX must reach its login prompt. Screen:\n" + screen);

            Type(machine, "qnx\r");
            screen = RunUntilCount(machine, "$ ", Count(screen, "$ ") + 1, 100, "login");
            Shot(machine, "typed qnx and Enter", "the $ prompt of the shell", "03-shell");

            Type(machine, "date\r");
            screen = RunUntil(machine, "20-Nov-89", 100, "date");
            Shot(machine, "typed date and Enter", "the date given at boot, with the time run on", "04-date");
            Assert.That(screen, Does.Contain("20-Nov-89"), "date must print the date typed at boot. Screen:\n" + screen);

            // The second disk in the same drive, as the manual's install does. The boot disk
            // holds only the core commands; files, install and the drivers are on this one.
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(utilities), UtilitiesDisk), Is.True, "put the Boot Utilities floppy in A:");
            OsTestReport.Current?.Step("took the boot floppy out of A: and put the Boot Utilities floppy in", "nothing on the screen yet", null);

            Type(machine, "files /drivers\r");
            screen = RunUntil(machine, "Total files: 12", 100, "files /drivers");
            Shot(machine, "typed files /drivers and Enter", "the twelve disk and graphics drivers", "05-files-drivers");
            Assert.That(screen, Does.Contain("/drivers/disk.bios"), "files must list the BIOS disk driver. Screen:\n" + screen);
            Assert.That(screen, Does.Contain("Total blocks: 220   Total files: 12"), "files must count the drivers. Screen:\n" + screen);

            Type(machine, "files /cmds\r");
            screen = RunUntil(machine, "Total files: 44", 100, "files /cmds");
            Shot(machine, "typed files /cmds and Enter", "the commands on the Boot Utilities disk", "06-files-cmds");
            Assert.That(screen, Does.Contain("Total blocks: 434   Total files: 44"), "files must list the 44 commands. Screen:\n" + screen);
        }

        // Runs the machine until the text is on the screen or the budget (in millions of
        // instructions) is spent; prints the screen each time it changes, so a stuck run shows
        // where it stopped.
        private static string RunUntil(PcXtMachine machine, string text, int millions, string what)
        {
            return RunUntilCount(machine, text, 1, millions, what);
        }

        // The same, until the text is on the screen at least the given number of times.
        private static string RunUntilCount(PcXtMachine machine, string text, int times, int millions, string what)
        {
            string screen = string.Empty;
            string last = string.Empty;
            for (int c = 0; c < millions; c++)
            {
                machine.Run(Chunk);
                screen = ReadScreenText(machine);
                if (screen != last)
                {
                    TestContext.Progress.WriteLine("--- " + what + " after " + (c + 1) + " M instructions, CS:IP "
                        + machine.Intel8086.Registers.State.CS.ToString("X4") + ":" + machine.Intel8086.Registers.State.IP.ToString("X4") + "\n" + screen);
                    last = screen;
                }
                if (Count(screen, text) >= times)
                {
                    break;
                }
            }
            return screen;
        }

        private static void Measure(string what, int expected, int found)
        {
            OsTestReport.Current?.Measure(what, expected.ToString(CultureInfo.InvariantCulture), found.ToString(CultureInfo.InvariantCulture), found == expected);
            Assert.That(found, Is.EqualTo(expected), what);
        }

        // One step for the report (a picture of the screen and its text) and, with
        // DocsPictures=1, the same picture as a PNG for the docs page.
        private static void Shot(PcXtMachine machine, string sent, string seen, string name, [CallerFilePath] string callerFile = "")
        {
            OsTestReport? report = OsTestReport.Current;
            if (report != null)
            {
                report.Step(sent, seen, report.SaveScreen(machine.Video, name));
                report.ScreenText(name, ReadScreenText(machine));
            }
            if (TestContext.Parameters.Get("DocsPictures", string.Empty) != "1")
            {
                return;
            }
            uint[]? frame = machine.Video.GetDisplayBuffer();
            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            Assert.That(frame != null && width > 0 && height > 0 && frame.Length >= width * height, Is.True, "docs picture " + name + ": the display gave no whole frame");
            string docs = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(callerFile)!)!, "docs", "images", "qnx-2");
            Directory.CreateDirectory(docs);
            string file = Path.Combine(docs, "xt-" + name + ".png");
            RetroCore.Machines.Sun4m.Tests.FrameProof.WriteIndexedPng(file, frame!, width, height);
            TestContext.Progress.WriteLine("docs picture " + file);
        }

        private static void Type(PcXtMachine machine, string text)
        {
            OsTestReport.Current?.Note("typed: " + text.Replace("\r", "<Enter>"));
            IInputMachine input = machine;
            input.SetTextInputMode(true);
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                machine.Run(200_000);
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

        private static string ReadScreenText(PcXtMachine machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
