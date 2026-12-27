//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The whole machine writing to disk through the real 1571 ROM: a C128 with its real
    /// KERNAL and BASIC and a real-ROM 1571 at device 8 formats an empty disk image file, saves
    /// a BASIC program to it, and a second, new machine loads the program back from the file.
    /// </summary>
    [TestFixture]
    public class C128RealRomDriveSaveLoadTests
    {
        // Screen codes of "READY." (R E A D Y .) on the 40-column screen at $0400.
        private static readonly byte[] s_ready = { 18, 5, 1, 4, 25, 46 };

        private const string ProgramLine = "10 REM RETROCORE";

        /// <summary>
        /// HEADER (format), SAVE, then LOAD and LIST on a new machine, all typed at the BASIC
        /// prompt. Explicit: it boots the C128 twice and the format alone is about 70 seconds
        /// of drive time.
        /// </summary>
        [Test]
        [Explicit("Boots the C128 twice with the real 1571 ROM and formats a disk: several minutes. Run by name.")]
        public void FormatSaveRestartLoad_ThroughTheRealRom1571()
        {
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-c128-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "work.d64");
            try
            {
                // An unformatted disk: a .d64-sized file of zero bytes.
                File.WriteAllBytes(path, new byte[174848]);
                OsTestReport.Current?.Media("disk in device 8 (made by the test, unformatted)", path);

                // ── First machine: format and save ──
                C128Machine first = BootWithDrive(path, "first machine");
                TypeAndWaitForReady(first, "HEADER\"WORK\",I01\rY\r", 2, 400, "HEADER\"WORK\",I01 then Y");
                Type(first, ProgramLine + "\r");
                RunInstructions(first, 2_000_000);
                TypeAndWaitForReady(first, "SAVE\"X\",8\r", 3, 120, "SAVE\"X\",8");

                // The C128 has the 1571 in 1571 mode, so HEADER formats both sides, and a .d64
                // file has no room for side two. From the first write to side two the drive
                // keeps the disk in a new .d71 file beside the .d64, leaves the .d64 as it was
                // (GcrImageWriteBack has the rule; Ronny's decision of 2026-12-26), and the
                // machine's drive slot shows the new file.
                string twoSided = Path.Combine(folder, "work.d71");
                bool made = File.Exists(twoSided);
                bool untouched = made && File.ReadAllBytes(path).AsSpan().SequenceEqual(new byte[174848]);
                string shown = ((IStorageMountable)first).GetMountInfo("drive", 0)!.Value.Name;
                OsTestReport.Current?.Measure("a .d71 file beside the .d64 after HEADER", "work.d71", made ? "work.d71" : "none", made);
                OsTestReport.Current?.Measure("the .d64 file after HEADER and SAVE", "as before (all zero bytes)", untouched ? "as before" : "changed", untouched);
                OsTestReport.Current?.Measure("file shown in the drive slot", "work.d71", shown, shown == "work.d71");
                Assert.That(made, Is.True, "HEADER on the C128 made work.d71 beside work.d64");
                Assert.That(untouched, Is.True, "work.d64 is byte for byte what it was before HEADER");
                Assert.That(shown, Is.EqualTo("work.d71"), "the drive slot shows the file the disk is kept in");
                Assert.That(Directory.GetFiles(folder).Length, Is.EqualTo(2), "one .d64 and one .d71");

                // The image FILE, read with new code while the first machine still exists: the
                // drive puts each written sector in the file at once.
                CbmDiskImage onDisk = new CbmDiskImage(File.ReadAllBytes(twoSided));
                Assert.That(onDisk.BlocksFree, Is.EqualTo(1328 - 1), "a two-sided disk less the one block of the saved program");
                byte[]? file = onDisk.ReadFile("X");
                OsTestReport.Current?.Measure("disk name in the image file", "WORK", onDisk.DiskName, onDisk.DiskName == "WORK");
                OsTestReport.Current?.Measure("file X in the image file", "present", file == null ? "missing" : file.Length + " bytes", file != null);
                Assert.That(onDisk.DiskName, Is.EqualTo("WORK"), "the disk the ROM formatted");
                Assert.That(file, Is.Not.Null, "file X is in the image file");
                Assert.That(Encoding.ASCII.GetString(file!), Does.Contain("RETROCORE"), "the saved program holds the REM text");
                ((IIecBusMachine)first).DetachIecDevice(8);

                // ── Second machine: load it back ──
                C128Machine second = BootWithDrive(twoSided, "second machine");
                TypeAndWaitForReady(second, "LOAD\"X\",8\r", 2, 120, "LOAD\"X\",8");
                TypeAndWaitForReady(second, "LIST\r", 3, 20, "LIST");
                string screen = ScreenText(second);
                bool listed = screen.Contains(ProgramLine, StringComparison.Ordinal);
                OsTestReport.Current?.Measure("LIST after LOAD on the second machine", ProgramLine, listed ? ProgramLine : "not on the screen", listed);
                Assert.That(listed, Is.True, "the program line is listed after LOAD. Screen:\n" + screen);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // Builds a C128 with its real ROMs and a real-ROM 1571 at device 8 with the image file
        // in it, set up for BASIC (8502 first, KERNAL talks to the drive ROM), and runs it to
        // the BASIC prompt.
        private static C128Machine BootWithDrive(string path, string name)
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Fail("ROM not installed. Machine: Commodore 128. Wanted: kernal.bin, basic-4000-lo-part.bin, "
                    + "basic-8000-hi-part.bin, characters.bin. Searched: the C128 ROM folder of the data folder. "
                    + "Put the file there to run this test.");
            }
            C128TestSupport.RequireDriveRom("1571");

            c128!.RealRomDriveAttach.StartWithZ80 = false;
            Assert.That(((IIecBusMachine)c128).AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True, "attach the real-ROM 1571");
            Assert.That(c128.MountDrive(0, path), Is.True, "mount the image file");
            OsTestReport.Current?.Option(name, "C128, real-ROM 1571 at device 8, 8502 first, KERNAL trap off, burst wired");

            bool ready = RunUntilReadyCount(c128, 1, 60);
            Shot(c128, name + " boot", "power on", ready ? "READY." : "no READY. within 60 x 500 000 instructions");
            Assert.That(ready, Is.True, "the C128 reaches the BASIC prompt. Screen:\n" + ScreenText(c128));
            return c128;
        }

        private static void Type(C128Machine c128, string text)
        {
            IMatrixKeyboardMachine keyboard = c128;
            for (int i = 0; i < text.Length; i++)
            {
                keyboard.QueueChar(text[i]);
            }
        }

        // Types a command and runs until the screen shows the given number of READY. prompts.
        private static void TypeAndWaitForReady(C128Machine c128, string text, int readyCount, int budget, string what)
        {
            Type(c128, text);
            bool ready = RunUntilReadyCount(c128, readyCount, budget);
            Shot(c128, what, what, ready ? "READY." : "no READY. in the budget");
            Assert.That(ready, Is.True, what + ": no READY. prompt number " + readyCount + ". Screen:\n" + ScreenText(c128));
            Assert.That(ScreenText(c128), Does.Not.Contain("ERROR"), what + " gave an error. Screen:\n" + ScreenText(c128));
        }

        // Runs in slices of 500 000 instructions until the screen holds the wanted number of
        // READY. prompts, or the budget of slices is used up.
        private static bool RunUntilReadyCount(C128Machine c128, int count, int budget)
        {
            for (int i = 0; i < budget; i++)
            {
                RunInstructions(c128, 500_000);
                if (CountOnScreen(c128, s_ready) >= count)
                {
                    return true;
                }
            }
            return false;
        }

        private static void RunInstructions(C128Machine c128, int instructions)
        {
            c128.Run(instructions);
        }

        private static int CountOnScreen(C128Machine c128, byte[] codes)
        {
            int found = 0;
            for (int address = 0x0400; address <= 0x0400 + 1000 - codes.Length; address++)
            {
                bool match = true;
                for (int j = 0; j < codes.Length; j++)
                {
                    if (c128.Peek((uint)(address + j)) != codes[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    found++;
                }
            }
            return found;
        }

        // The 40-column text screen at $0400 as text (screen codes 1-26 are A-Z, 32-63 are as ASCII).
        private static string ScreenText(C128Machine c128)
        {
            StringBuilder text = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int column = 0; column < 40; column++)
                {
                    int code = c128.Peek((uint)(0x0400 + row * 40 + column)) & 0x7F;
                    char c = code == 0 ? '@' : code <= 26 ? (char)('A' + code - 1) : code >= 32 && code < 64 ? (char)code : '?';
                    text.Append(c);
                }
                text.Append('\n');
            }
            return text.ToString();
        }

        private static void Shot(C128Machine c128, string name, string sent, string seen)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            string? picture = report.SaveScreen(((IGraphicsMachine)c128).Display, name);
            report.Step(sent, seen, picture);
            report.ScreenText(name, ScreenText(c128));
        }
    }
}
