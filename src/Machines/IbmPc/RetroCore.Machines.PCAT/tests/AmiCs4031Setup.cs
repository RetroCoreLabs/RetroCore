//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Drives the AMI BIOS setup program of the CS4031 board the way a person does with a new
    /// board: F1 at the blank-CMOS prompt, the drive types in STANDARD CMOS SETUP, F10 to save.
    /// </summary>
    /// <remarks>
    /// <para>The CMOS is battery-backed: <see cref="PcAtMachineBase.Reset"/> keeps it, so a
    /// machine that went through this setup boots with the saved drive types on every later
    /// reset, as a real board does.</para>
    /// <para>In STANDARD CMOS SETUP, Down moves one FIELD, not one row (measured 2026-11-09):
    /// month, day, year, hours, minutes, seconds, Hard Disk C:, Hard Disk D:, Floppy Drive A:.
    /// PgDn steps the selected field's value.</para>
    /// </remarks>
    internal static class AmiCs4031Setup
    {
        /// <summary>
        /// The AMI BIOS image of the CS4031 board, by file name in the PC/AT ROMs folder.
        /// </summary>
        public const string Bios = "CHIPS_1.AMI";

        /// <summary>
        /// The folder under the package's docs/images that the setup screens go to as
        /// documentation pictures (written only when the docs switch is on; see
        /// <see cref="GuestDesktopDriver.DocsPicture"/>).
        /// </summary>
        public const string DocsFolder = "board-486-ami/bios-setup";

        /// <summary>
        /// A CS4031 board with its AMI BIOS named explicitly (the machine folder's
        /// roms.override.json can choose another BIOS).
        /// </summary>
        /// <returns>
        /// The new machine.
        /// </returns>
        public static PcAt486Cs4031Machine NewBoard()
        {
            return PcAtTestBios.Use(new PcAt486Cs4031Machine(), Bios);
        }

        /// <summary>
        /// From power-on with a blank CMOS: F1 at the prompt, set the drive types in STANDARD
        /// CMOS SETUP, save, and run the restart until <paramref name="waitFor"/> is on the screen.
        /// </summary>
        /// <param name="machine">
        /// The CS4031 board with the AMI BIOS and the disks already mounted.
        /// </param>
        /// <param name="driveA">
        /// Text of the Floppy Drive A: value to stop at, such as 360 or 1.44.
        /// </param>
        /// <param name="hardDiskCType">
        /// The fixed-disk type for Hard Disk C: (a number from the BIOS's drive table), or 0 to
        /// leave it Not Installed.
        /// </param>
        /// <param name="waitFor">
        /// Text on the screen that ends the run after the restart.
        /// </param>
        /// <param name="millions">
        /// Most millions of instructions to run after the restart.
        /// </param>
        /// <returns>
        /// The screen when <paramref name="waitFor"/> appeared or the run ended.
        /// </returns>
        public static string SetDrivesAndRestart(PcAt486Cs4031Machine machine, string driveA, int hardDiskCType, string waitFor, int millions)
            => SetDrivesAndRestart(machine, driveA, hardDiskCType, false, waitFor, millions);

        /// <summary>
        /// The same, where <paramref name="floppyFirst"/> also sets System Boot Up Sequence in
        /// ADVANCED CMOS SETUP to "A:, C:".
        /// </summary>
        /// <remarks>
        /// <para>The BIOS's own default is "C:, A:" (read on the ADVANCED CMOS SETUP page,
        /// 2026-11-09): it tries the hard disk first and the floppy only when the hard disk's
        /// first sector does not end in 55h AAh. An installer that has written a partition table
        /// and restarts from its floppy, as MS-DOS 6.22 Setup does, needs the floppy first, as
        /// it would on the real board.</para>
        /// <para>On that page Down moves one field down the left column (measured 2026-11-09 by
        /// PgDn after each Down): twelve Downs reach System Boot Up Sequence, and one PgDn makes
        /// it "A:, C:".</para>
        /// </remarks>
        /// <param name="machine">
        /// The CS4031 board with the AMI BIOS and the disks already mounted.
        /// </param>
        /// <param name="driveA">
        /// Text of the Floppy Drive A: value to stop at, such as 360 or 1.44.
        /// </param>
        /// <param name="hardDiskCType">
        /// The fixed-disk type for Hard Disk C: (a number from the BIOS's drive table), or 0 to
        /// leave it Not Installed.
        /// </param>
        /// <param name="floppyFirst">
        /// True to start from A: before C:.
        /// </param>
        /// <param name="waitFor">
        /// Text on the screen that ends the run after the restart.
        /// </param>
        /// <param name="millions">
        /// Most millions of instructions to run after the restart.
        /// </param>
        /// <returns>
        /// The screen when <paramref name="waitFor"/> appeared or the run ended.
        /// </returns>
        public static string SetDrivesAndRestart(PcAt486Cs4031Machine machine, string driveA, int hardDiskCType, bool floppyFirst, string waitFor, int millions)
            => SetDrivesAndRestart(machine, driveA, hardDiskCType, 0, floppyFirst, waitFor, millions);

        /// <summary>
        /// The same, where <paramref name="hardDiskDType"/> also sets Hard Disk D: (the second
        /// drive on the first IDE channel).
        /// </summary>
        /// <param name="machine">
        /// The CS4031 board with the AMI BIOS and the disks already mounted.
        /// </param>
        /// <param name="driveA">
        /// Text of the Floppy Drive A: value to stop at, such as 360 or 1.44.
        /// </param>
        /// <param name="hardDiskCType">
        /// The fixed-disk type for Hard Disk C:, or 0 to leave it Not Installed.
        /// </param>
        /// <param name="hardDiskDType">
        /// The fixed-disk type for Hard Disk D:, or 0 to leave it Not Installed.
        /// </param>
        /// <param name="floppyFirst">
        /// True to start from A: before C:.
        /// </param>
        /// <param name="waitFor">
        /// Text on the screen that ends the run after the restart.
        /// </param>
        /// <param name="millions">
        /// Most millions of instructions to run after the restart.
        /// </param>
        /// <returns>
        /// The screen when <paramref name="waitFor"/> appeared or the run ended.
        /// </returns>
        public static string SetDrivesAndRestart(PcAt486Cs4031Machine machine, string driveA, int hardDiskCType, int hardDiskDType, bool floppyFirst, string waitFor, int millions)
        {
            string screen = RunUntil(machine, "Press <F1> to RESUME", 200);
            Assert.That(screen.Contains("Press <F1> to RESUME"), Is.True, "the blank-CMOS prompt. Screen:\n" + screen);
            GuestDesktopDriver.DocsPicture(machine, DocsFolder, "01-blank-cmos-prompt");

            screen = PressAndRunUntil(machine, HostKey.F1, "AMIBIOS SETUP PROGRAM", 100);
            Assert.That(screen.Contains("AMIBIOS SETUP PROGRAM"), Is.True, "F1 opens setup. Screen:\n" + screen);
            GuestDesktopDriver.DocsPicture(machine, DocsFolder, "02-setup-menu");

            // STANDARD CMOS SETUP is the first line of the menu and is selected when setup opens.
            // The BIOS first shows a WARNING INFORMATION page: "Hit ESC to Stop now, Any other Key
            // to Continue" (seen 2026-11-09).
            screen = PressAndRunUntil(machine, HostKey.Return, "Any other Key to Continue", 50);
            Assert.That(screen.Contains("Any other Key to Continue"), Is.True, "the setup warning page. Screen:\n" + screen);
            screen = PressAndRunUntil(machine, HostKey.Return, "Floppy", 50);
            TestContext.Progress.WriteLine("standard CMOS setup:\n" + screen);
            Assert.That(screen.Contains("Floppy"), Is.True, "Enter opens the standard CMOS setup. Screen:\n" + screen);

            // The defaults of a blank CMOS say Not Installed for every drive. The mounts wrote the
            // drive types into the CMOS, but with the checksum wrong the BIOS takes its defaults
            // instead, so they are set here, as a person would. Six Downs reach Hard Disk C:.
            for (int i = 0; i < 6; i++)
            {
                screen = Press(machine, HostKey.Down);
            }
            if (hardDiskCType != 0)
            {
                string hardDiskC = LineWith(screen, "Hard Disk C:");
                for (int i = 0; i < 50 && DriveTypeOnLine(hardDiskC) != hardDiskCType; i++)
                {
                    screen = Press(machine, HostKey.PageDown);
                    hardDiskC = LineWith(screen, "Hard Disk C:");
                    TestContext.Progress.WriteLine("after PgDn: " + hardDiskC);
                }
                Assert.That(DriveTypeOnLine(hardDiskC), Is.EqualTo(hardDiskCType), "Hard Disk C: set to type " + hardDiskCType + ". Screen:\n" + screen);
            }

            // One Down to Hard Disk D:, set the same way as C:, then one more to Floppy Drive A:.
            screen = Press(machine, HostKey.Down);
            if (hardDiskDType != 0)
            {
                string hardDiskD = LineWith(screen, "Hard Disk D:");
                for (int i = 0; i < 50 && DriveTypeOnLine(hardDiskD) != hardDiskDType; i++)
                {
                    screen = Press(machine, HostKey.PageDown);
                    hardDiskD = LineWith(screen, "Hard Disk D:");
                    TestContext.Progress.WriteLine("after PgDn: " + hardDiskD);
                }
                Assert.That(DriveTypeOnLine(hardDiskD), Is.EqualTo(hardDiskDType), "Hard Disk D: set to type " + hardDiskDType + ". Screen:\n" + screen);
            }
            screen = Press(machine, HostKey.Down);
            string floppyA = LineWith(screen, "Floppy Drive A:");
            for (int i = 0; i < 6 && !floppyA.Contains(driveA); i++)
            {
                screen = Press(machine, HostKey.PageDown);
                floppyA = LineWith(screen, "Floppy Drive A:");
                TestContext.Progress.WriteLine("after PgDn: " + floppyA);
            }
            Assert.That(floppyA.Contains(driveA), Is.True, "Floppy Drive A: set to " + driveA + ". Screen:\n" + screen);
            GuestDesktopDriver.DocsPicture(machine, DocsFolder, hardDiskCType != 0 ? "03-standard-cmos-setup-with-hard-disk" : "03-standard-cmos-setup");
            screen = PressAndRunUntil(machine, HostKey.Escape, "BIOS SETUP UTILITIES", 20);
            Assert.That(screen.Contains("BIOS SETUP UTILITIES"), Is.True, "ESC goes back to the setup menu. Screen:\n" + screen);

            if (floppyFirst)
            {
                // ADVANCED CMOS SETUP is the second line of the menu. The warning page may come
                // first again; any key goes past it.
                Press(machine, HostKey.Down);
                screen = PressAndRunUntil(machine, HostKey.Return, "SETUP", 50);
                if (screen.Contains("Any other Key to Continue"))
                {
                    screen = PressAndRunUntil(machine, HostKey.Return, "System Boot Up Sequence", 50);
                }
                Assert.That(screen.Contains("System Boot Up Sequence"), Is.True, "Enter opens the advanced CMOS setup. Screen:\n" + screen);
                for (int i = 0; i < 12; i++)
                {
                    screen = Press(machine, HostKey.Down);
                }
                screen = Press(machine, HostKey.PageDown);
                string sequence = LineWith(screen, "System Boot Up Sequence");
                Assert.That(sequence.Contains("A:, C:"), Is.True, "System Boot Up Sequence set to A:, C:. Screen:\n" + screen);
                GuestDesktopDriver.DocsPicture(machine, DocsFolder, "04-advanced-cmos-setup-floppy-first");
                screen = PressAndRunUntil(machine, HostKey.Escape, "BIOS SETUP UTILITIES", 20);
                Assert.That(screen.Contains("BIOS SETUP UTILITIES"), Is.True, "ESC goes back to the setup menu. Screen:\n" + screen);
            }

            // F10 is "Save and Exit" on the menu's help line; the BIOS asks before it writes.
            screen = PressAndRunUntil(machine, HostKey.F10, "(Y/N)", 50);
            Assert.That(screen.Contains("(Y/N)"), Is.True, "F10 asks before writing the CMOS. Screen:\n" + screen);

            // Y only types the answer: the question stays up as "(Y/N) ? Y" until Enter (seen
            // 2026-11-09).
            screen = PressAndRunUntil(machine, HostKey.Y, "(Y/N) ? Y", 20);
            Assert.That(screen.Contains("(Y/N) ? Y"), Is.True, "Y is typed as the answer. Screen:\n" + screen);
            GuestDesktopDriver.DocsPicture(machine, DocsFolder, "05-save-and-exit");
            screen = PressAndRunUntil(machine, HostKey.Return, waitFor, millions);
            return screen;
        }

        /// <summary>
        /// A CS4031 board whose CMOS was written by its own setup program for the given drives,
        /// ready for a test to mount its disks and reset.
        /// </summary>
        /// <remarks>
        /// <para>When <paramref name="hardDiskImage"/> is given, a temporary copy of it is mounted
        /// as C: for the setup run (so the restart that follows the save finds the drive), the
        /// type the machine chose for it is set in Hard Disk C:, and the copy is unmounted and
        /// deleted again. The test then mounts its own copy: the mount writes the same type into
        /// the CMOS, so the saved CMOS is unchanged.</para>
        /// <para>The board has no disk in A: during setup; the restart is run until the BIOS shows
        /// its configuration table ("Main Processor"), or a hard disk has already started.</para>
        /// </remarks>
        /// <param name="driveA">
        /// Text of the Floppy Drive A: value, such as 360, 1.2 or 1.44.
        /// </param>
        /// <param name="hardDiskImage">
        /// The hard disk image whose drive type goes into Hard Disk C:, or null for none.
        /// </param>
        /// <returns>
        /// The board, with nothing mounted.
        /// </returns>
        public static PcAt486Cs4031Machine PreparedBoard(string driveA, string? hardDiskImage)
            => PreparedBoard(driveA, hardDiskImage, false);

        /// <summary>
        /// The same, where <paramref name="floppyFirst"/> also sets the boot order to A: before
        /// C: (the BIOS's own default is C: first).
        /// </summary>
        /// <param name="driveA">
        /// Text of the Floppy Drive A: value, such as 360, 1.2 or 1.44.
        /// </param>
        /// <param name="hardDiskImage">
        /// The hard disk image whose drive type goes into Hard Disk C:, or null for none.
        /// </param>
        /// <param name="floppyFirst">
        /// True to start from A: before C:.
        /// </param>
        /// <returns>
        /// The board, with nothing mounted.
        /// </returns>
        public static PcAt486Cs4031Machine PreparedBoard(string driveA, string? hardDiskImage, bool floppyFirst)
        {
            PcAt486Cs4031Machine machine = NewBoard();
            OsTestReport.Current?.Option("Board", "486 board, CS4031 chipset, AMI BIOS; BIOS setup: drive A " + driveA
                + (hardDiskImage != null ? ", hard disk type of " + Path.GetFileName(hardDiskImage) : string.Empty)
                + (floppyFirst ? ", boot order A: then C:" : string.Empty));
            int type = 0;
            string copy = string.Empty;
            try
            {
                if (hardDiskImage != null)
                {
                    Assert.That(System.IO.File.Exists(hardDiskImage), Is.True, "The hard disk image must be at " + hardDiskImage);
                    copy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrocore-amisetup-" + Guid.NewGuid().ToString("N") + ".img");
                    System.IO.File.Copy(hardDiskImage, copy);
                    System.IO.File.SetAttributes(copy, System.IO.FileAttributes.Normal);
                    Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + hardDiskImage + " as C:");
                    // CMOS 12h holds drive C's type in its high nibble; 15 there means the type
                    // is in 19h (see PcAtMachineBase.WriteCmosDriveType).
                    int nibble = machine.Rtc.ReadRegisterDirect(0x12) >> 4;
                    type = nibble == 15 ? machine.Rtc.ReadRegisterDirect(0x19) : nibble;
                    TestContext.Progress.WriteLine("hard disk C: is type " + type);
                }
                // Not asserted: with a bootable hard disk the BIOS shows its configuration box
                // and starts the disk at once, so the box can be gone before the next screen
                // read (seen 2026-11-09 with MINIX). Every setup step above is checked, and the
                // caller's boot is the proof that the saved CMOS works.
                string screen = SetDrivesAndRestart(machine, driveA, type, floppyFirst, "Main Processor", 60);
                TestContext.Progress.WriteLine("screen after the setup restart:\n" + screen);
                if (hardDiskImage != null)
                {
                    machine.UnmountHardDisk(0);
                }
            }
            finally
            {
                if (copy.Length != 0)
                {
                    try { System.IO.File.Delete(copy); } catch (System.IO.IOException) { }
                }
            }
            return machine;
        }

        /// <summary>
        /// Runs the machine a million instructions at a time until <paramref name="text"/> is on
        /// the text screen.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="text">
        /// The text to wait for.
        /// </param>
        /// <param name="millions">
        /// Most millions of instructions to run.
        /// </param>
        /// <returns>
        /// The last screen read.
        /// </returns>
        public static string RunUntil(PcAtMachineBase machine, string text, int millions)
        {
            string screen = string.Empty;
            for (int chunk = 0; chunk < millions; chunk++)
            {
                machine.Run(1_000_000);
                screen = ReadScreen(machine);
                if (screen.Contains(text)) break;
            }
            return screen;
        }

        /// <summary>
        /// Presses and releases a key, then runs until <paramref name="text"/> is on the screen.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="text">
        /// The text to wait for.
        /// </param>
        /// <param name="millions">
        /// Most millions of instructions to run.
        /// </param>
        /// <returns>
        /// The last screen read.
        /// </returns>
        public static string PressAndRunUntil(PcAtMachineBase machine, HostKey key, string text, int millions)
        {
            IInputMachine input = machine;
            input.KeyDown(key);
            machine.Run(200_000);
            input.KeyUp(key);
            return RunUntil(machine, text, millions);
        }

        /// <summary>
        /// Presses and releases a key and runs three million instructions more.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// The screen afterwards.
        /// </returns>
        public static string Press(PcAtMachineBase machine, HostKey key)
        {
            IInputMachine input = machine;
            input.KeyDown(key);
            machine.Run(200_000);
            input.KeyUp(key);
            machine.Run(3_000_000);
            return ReadScreen(machine);
        }

        /// <summary>
        /// The rest of the screen line that starts at <paramref name="text"/>.
        /// </summary>
        /// <param name="screen">
        /// The screen text.
        /// </param>
        /// <param name="text">
        /// The text to find.
        /// </param>
        /// <returns>
        /// The line from <paramref name="text"/> on, or empty when it is not on the screen.
        /// </returns>
        public static string LineWith(string screen, string text)
        {
            int at = screen.IndexOf(text, StringComparison.Ordinal);
            if (at < 0) return string.Empty;
            int end = screen.IndexOf('\n', at);
            return end < 0 ? screen.Substring(at) : screen.Substring(at, end - at);
        }

        /// <summary>
        /// The 80 by 25 text screen at B8000, one line per row, printable characters only.
        /// </summary>
        /// <param name="m">
        /// The machine.
        /// </param>
        /// <returns>
        /// The screen text.
        /// </returns>
        public static string ReadScreen(PcAtMachineBase m)
        {
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < 25; r++)
            {
                for (int c = 0; c < 80; c++)
                {
                    byte ch = m.Bus.ReadMemory(0xB8000u + (uint)((r * 80 + c) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // The drive type on a setup line, the whole number after the colon that follows "Type",
        // or -1 when there is none. The BIOS shows "Hard Disk C: Type  : 36   1024  8 ..." for a
        // type, "Type  : 47 = USER TYPE" for the user type and "Type  : Not Installed" for none
        // (seen 2026-11-09).
        private static int DriveTypeOnLine(string line)
        {
            int type = line.IndexOf("Type", StringComparison.Ordinal);
            if (type < 0) return -1;
            int colon = line.IndexOf(':', type);
            if (colon < 0) return -1;
            int i = colon + 1;
            while (i < line.Length && !char.IsDigit(line[i]))
            {
                if (char.IsLetter(line[i])) return -1;
                i++;
            }
            int value = 0;
            bool any = false;
            while (i < line.Length && char.IsDigit(line[i]))
            {
                value = value * 10 + (line[i] - '0');
                any = true;
                i++;
            }
            return any ? value : -1;
        }
    }
}
