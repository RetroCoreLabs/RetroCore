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
    /// CP/M-86 1.10 (Digital Research, 1983) on the PC/XT with the default IBM BIOS: boots from
    /// its floppy in A:, lists the disk, shows the free space and copies a program to B:.
    /// </summary>
    /// <remarks>
    /// <para>The images are the user's, in the PCXT media folder: <c>Disks/unittest-cpm86-1.10-pcxt-320k.img</c>
    /// (the IBM PC and XT build, one 320 KB double-sided disk) and <c>Disks/unittest-cpm86-1.10-pc-160k.img</c>
    /// (the IBM PC build, 160 KB single-sided). Each run copies the image to its own temp folder and
    /// reads it from there, so the media file is never written; a missing file fails the test.
    /// Where they come from is on the docs page <c>docs/cpm-86.md</c>.</para>
    /// <para>These are the two early 5.25" formats (320 KB = 40 x 2 x 8, 160 KB = 40 x 1 x 8), so
    /// this also checks that the floppy controller places their sectors right.</para>
    /// <para>These CP/M builds stop if a hard-disk controller is fitted; the default PC/XT has none.</para>
    /// <para>Explicit: an OS boot runs for minutes. Run by name. With <c>DocsPictures=1</c> it also
    /// writes the pictures of the docs page.</para>
    /// </remarks>
    [TestFixture]
    public class XtCpm86Tests
    {
        private const int Chunk = 1_000_000;
        private const string XtDisk = "unittest-cpm86-1.10-pcxt-320k.img";
        private const string PcDisk = "unittest-cpm86-1.10-pc-160k.img";

        // The steps film of the running test, and the report it belongs to.
        private static RetroCore.Abstractions.Imaging.GifAnimationWriter? s_steps;
        private static OsTestReport? s_stepsReport;

        /// <summary>
        /// The PC/XT build on its 320 KB disk: A&gt; prompt, DIR shows PIP, STAT and SUBMIT, STAT
        /// shows the free space, PIP copies STAT.CMD to a blank 320 KB disk in B:, DIR B: lists
        /// it, and B:STAT runs from there.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the CP/M-86 1.10 floppy images in the PCXT Disks folder")]
        public void Cpm86_PcXt320k_Boots_ListsTheDisk_AndCopiesToB()
        {
            PcXtMachine machine = Boot(XtDisk, "cpm86-xt");
            byte[] blank = new byte[327680];
            for (int i = 0; i < blank.Length; i++)
            {
                // E5 is what an empty CP/M disk holds: every directory entry starts with E5 = unused.
                blank[i] = 0xE5;
            }
            Assert.That(machine.MountFloppy(1, blank, "blank-320k.img"), Is.True, "put a blank 320 KB disk in B:");
            OsTestReport.Current?.Step("put a blank 320 KB disk (every byte E5, an empty CP/M directory) in B:", "nothing on the screen yet", null);

            string screen = Command(machine, "DIR\r", "SUBMIT", "dir", "02-dir", "the files of the system disk");
            Assert.That(screen, Does.Contain("PIP").And.Contain("STAT").And.Contain("SUBMIT"), "DIR must list PIP, STAT and SUBMIT. Screen:\n" + screen);

            screen = Command(machine, "STAT\r", "Free Space:", "stat", "03-stat", "the free space on A:");
            Assert.That(screen, Does.Contain("Free Space:"), "STAT must show the free space. Screen:\n" + screen);

            int prompts = Count(screen, "A>");
            Type(machine, "PIP B:=A:STAT.CMD\r");
            screen = RunUntilCount(machine, "A>", prompts + 1, 200, "pip");
            Shot(machine, "typed PIP B:=A:STAT.CMD and Enter", "PIP done, back at A>", "04-pip", "cpm86-xt");
            Assert.That(screen, Does.Not.Contain("ERROR").And.Not.Contain("Error"), "PIP must copy without an error. Screen:\n" + screen);

            screen = Command(machine, "DIR B:\r", "STAT     CMD", "dir b", "05-dir-b", "STAT.CMD on B:");
            Assert.That(screen, Does.Contain("STAT     CMD"), "DIR B: must list STAT.CMD. Screen:\n" + screen);

            prompts = Count(screen, "Free Space:");
            Type(machine, "B:STAT\r");
            screen = RunUntilCount(machine, "Free Space:", prompts + 1, 200, "b:stat");
            Shot(machine, "typed B:STAT and Enter", "STAT run from B: shows the free space", "06-b-stat", "cpm86-xt");
            // STAT with no drive named lists every drive logged in; run from B: it shows B: too.
            // The blank disk is all E5h, not a disk CP/M formatted, and CP/M takes it as
            // single-sided (STAT B:DSK: gives 156 KB); DSKMAINT's "Format a Double Sided
            // Diskette" (F7) is not used by this test.
            Measure("STAT run from B: lists B: (times \"B: RW, Free Space:\" is on the screen)", 1, Count(screen, "B: RW, Free Space:"));
        }

        /// <summary>
        /// The IBM PC build on its 160 KB single-sided disk: A&gt; prompt, DIR, STAT.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the CP/M-86 1.10 floppy images in the PCXT Disks folder")]
        public void Cpm86_Pc160k_Boots_ListsTheDisk_AndShowsFreeSpace()
        {
            PcXtMachine machine = Boot(PcDisk, "cpm86-pc");
            string screen = Command(machine, "DIR\r", "STAT", "dir", "02-dir", "the files of the system disk", "cpm86-pc");
            Assert.That(screen, Does.Contain("PIP").And.Contain("STAT"), "DIR must list PIP and STAT. Screen:\n" + screen);
            screen = Command(machine, "STAT\r", "Free Space:", "stat", "03-stat", "the free space on A:", "cpm86-pc");
            Assert.That(screen, Does.Contain("Free Space:"), "STAT must show the free space. Screen:\n" + screen);
        }

        /// <summary>
        /// Diagnostic: lists every READ DATA command the floppy controller takes during the
        /// first instructions of a boot, and the ST1 status of the one before it, so a boot that
        /// falls back to ROM BASIC shows which read failed and why.
        /// </summary>
        [TestCase(XtDisk)]
        [TestCase(PcDisk)]
        [Explicit("diagnostic; needs the CP/M-86 1.10 floppy images in the PCXT Disks folder")]
        public void Diagnose_Cpm86_FloppyReadsDuringBoot(string diskName)
        {
            string source = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcXtMachine)), "Disks", diskName);
            Assert.That(File.Exists(source), Is.True, source);
            PcXtMachine machine = new PcXtMachine();
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(source), diskName), Is.True);
            int reads = 0;
            machine.Fdc.OnDebugCommand += parameters =>
            {
                reads++;
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < parameters.Length; i++)
                {
                    sb.Append(parameters[i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
                }
                TestContext.Progress.WriteLine("READ DATA #" + reads + ": " + sb + " (ST1 of the one before: "
                    + machine.Fdc.DebugStatusRegister1.ToString("X2", CultureInfo.InvariantCulture) + ")");
            };
            machine.Reset();
            bool reached7C00 = false;
            for (int c = 0; c < 20_000_000 / 50 && !reached7C00; c++)
            {
                machine.Run(50);
                ushort cs = machine.Intel8086.Registers.State.CS;
                ushort ip = machine.Intel8086.Registers.State.IP;
                if (cs == 0 && ip >= 0x7C00 && ip < 0x7E00)
                {
                    reached7C00 = true;
                    TestContext.Progress.WriteLine("the CPU runs the boot sector: CS:IP 0000:" + ip.ToString("X4", CultureInfo.InvariantCulture) + " after " + (c + 1) * 50 + " instructions");
                }
            }
            uint v19 = (uint)(machine.Bus.ReadMemory(0x64) | (machine.Bus.ReadMemory(0x65) << 8));
            uint s19 = (uint)(machine.Bus.ReadMemory(0x66) | (machine.Bus.ReadMemory(0x67) << 8));
            TestContext.Progress.WriteLine("INT 19 vector " + s19.ToString("X4", CultureInfo.InvariantCulture) + ":" + v19.ToString("X4", CultureInfo.InvariantCulture) + ", boot sector reached: " + reached7C00);
            for (int c = 0; c < 20; c++)
            {
                machine.Run(Chunk);
            }
            TestContext.Progress.WriteLine("last ST1 " + machine.Fdc.DebugStatusRegister1.ToString("X2", CultureInfo.InvariantCulture)
                + ", reads " + reads + "\n" + ReadScreenText(machine));

            // Is the boot sector in memory at 0000:7C00 as it is on the disk?
            byte[] image = File.ReadAllBytes(source);
            int differ = 0;
            StringBuilder mem = new StringBuilder();
            for (int i = 0; i < 512; i++)
            {
                byte b = machine.Bus.ReadMemory(0x7C00u + (uint)i);
                if (b != image[i]) differ++;
                if (i < 32) mem.Append(b.ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            }
            TestContext.Progress.WriteLine("0000:7C00 differs from the boot sector in " + differ + " of 512 bytes; first bytes " + mem);
            Assert.That(ReadScreenText(machine), Does.Contain("A>"), "boot reached A>");
        }

        /// <summary>
        /// Exploration: boots the PC/XT disk with a blank disk in B:, types the keys of the run
        /// setting <c>Cpm86Keys</c> (<c>|</c> between sends, <c>~</c> for Enter) and prints the
        /// screen after each, to learn a program's prompts before a test uses them.
        /// </summary>
        [Test]
        [Explicit("exploration; needs the CP/M-86 1.10 floppy images and the Cpm86Keys run setting")]
        public void Explore_Cpm86_Keys()
        {
            PcXtMachine machine = Boot(XtDisk, "cpm86-explore");
            byte[] blank = new byte[327680];
            for (int i = 0; i < blank.Length; i++)
            {
                blank[i] = 0xE5;
            }
            Assert.That(machine.MountFloppy(1, blank, "blank-320k.img"), Is.True);
            string[] sends = TestContext.Parameters.Get("Cpm86Keys", "DIR~").Split('|');
            for (int s = 0; s < sends.Length; s++)
            {
                Type(machine, sends[s].Replace('~', '\r'));
                for (int c = 0; c < 30; c++)
                {
                    machine.Run(Chunk);
                }
                TestContext.Progress.WriteLine("=== after send " + (s + 1) + " [" + sends[s] + "]\n" + ReadScreenText(machine));
            }
        }

        // Copies the image to a temp folder of its own, mounts it in A:, powers on and waits for A>.
        private static PcXtMachine Boot(string diskName, string pictures)
        {
            string source = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcXtMachine)), "Disks", diskName);
            Assert.That(File.Exists(source), Is.True, "The CP/M-86 floppy must be at " + source);
            string work = Path.Combine(Path.GetTempPath(), "retrocore-xt-cpm86-" + TestContext.CurrentContext.Test.ID);
            Directory.CreateDirectory(work);
            string disk = Path.Combine(work, diskName);
            File.Copy(source, disk, true);
            OsTestReport.Current?.Media("system floppy in A: (a temp copy; the media file is never written)", source);

            PcXtMachine machine = new PcXtMachine();
            RetroCore.Machines.PCAT.Tests.PcFamilyReport.Describe(machine);
            byte[] image = File.ReadAllBytes(disk);
            Directory.Delete(work, true);
            Assert.That(machine.MountFloppy(0, image, diskName), Is.True, "mount the CP/M-86 floppy in A:");
            machine.Reset();

            string screen = RunUntil(machine, "A>", 300, "boot");
            Shot(machine, "power on, CP/M-86 floppy in A:", "the sign-on and the A> prompt", "01-boot", pictures);
            Assert.That(screen, Does.Contain("A>"), "CP/M-86 must boot to the A> prompt. Screen:\n" + screen);
            return machine;
        }

        // Types a command and waits until the text appears on the screen once more than before.
        private static string Command(PcXtMachine machine, string command, string text, string what, string picture, string seen, string pictures = "cpm86-xt")
        {
            int before = Count(ReadScreenText(machine), text);
            Type(machine, command);
            string screen = RunUntilCount(machine, text, before + 1, 200, what);
            Shot(machine, "typed " + command.Replace("\r", string.Empty) + " and Enter", seen, picture, pictures);
            return screen;
        }

        private static string RunUntil(PcXtMachine machine, string text, int millions, string what)
        {
            return RunUntilCount(machine, text, 1, millions, what);
        }

        // Runs until the text is on the screen at least the given number of times or the budget
        // (millions of instructions) is spent; prints the screen each time it changes.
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

        // One report step (picture + screen text + the lit pixels of the frame) and, with
        // DocsPictures=1, the same picture as a PNG for the docs page.
        private static void Shot(PcXtMachine machine, string sent, string seen, string name, string pictures, [CallerFilePath] string callerFile = "")
        {
            uint[]? frame = machine.Video.GetDisplayBuffer();
            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            Assert.That(frame != null && width > 0 && height > 0 && frame.Length >= width * height, Is.True, "picture " + name + ": the display gave no whole frame");
            int lit = 0;
            int pixels = width * height;
            for (int i = 0; i < pixels; i++)
            {
                if ((frame![i] & 0x00FFFFFF) != 0)
                {
                    lit++;
                }
            }
            OsTestReport? report = OsTestReport.Current;
            if (report != null)
            {
                // steps.gif: every step picture in one film, one second a frame.
                if (s_steps == null || s_stepsReport != report)
                {
                    string film = Path.Combine(report.EnsureScreenshotFolder(), "steps.gif");
                    s_steps = new RetroCore.Abstractions.Imaging.GifAnimationWriter(film, width, height);
                    s_stepsReport = report;
                    report.Film(film, "every step picture, one second each");
                }
                s_steps.AddFrame(new System.ReadOnlySpan<uint>(frame, 0, pixels), width, height, 100);
                report.Step(sent, seen, report.SaveScreen(machine.Video, name));
                report.ScreenText(name, ReadScreenText(machine));
                report.Measure("lit pixels in " + name + " (" + width + "x" + height + ")", "more than 500", lit.ToString(CultureInfo.InvariantCulture), lit > 500);
            }
            TestContext.Progress.WriteLine("picture " + name + ": " + lit + " lit pixels of " + pixels);
            Assert.That(lit, Is.GreaterThan(500), "picture " + name + " must show text, not a black screen");
            if (TestContext.Parameters.Get("DocsPictures", string.Empty) != "1")
            {
                return;
            }
            string docs = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(callerFile)!)!, "docs", "images", "cpm-86");
            Directory.CreateDirectory(docs);
            string file = Path.Combine(docs, pictures + "-" + name + ".png");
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
