//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


// The CMD HD with its DOS running, on a C128: partitions made with CMD's HD-TOOLS, a program
// saved to the hard disk and loaded back after everything was powered off and on, and the
// three front panel buttons (SWAP 8, SWAP 9, WRITE PROTECT) seen from the C128 over the
// serial bus.
//
// Every test needs a hard disk that has the system on it and two partitions. Making that takes
// LLFORMAT, CREATE SYS and HD-TOOLS (several emulated minutes), so it is made once in a test
// run, by the first test that needs it, and the later tests start from a copy of that file.

using System;
using System.Globalization;
using System.IO;

using NUnit.Framework;

using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    [TestFixture]
    public class C128CmdHdDosTests
    {
        // ── Fields ──

        // The partitioned hard disk file kept for the later tests of this run, and its folder.
        private static string? s_keptFolder;
        private static string? s_partitionedDisk;

        private C128CmdHdBench? _bench;

        // ── Constants ──

        private const string WhyExplicit = "Long: formats a CMD HD, installs its system and makes partitions with the CMD utilities disk. Needs the C128, 1571 and CMD HD ROMs and the disk Machines/C128/Disks/CMDHD/cmd-hard.d64 in the data folder.";

        // The M-W command the drive's DOS sends to device 8 when SWAP 8 is pressed, as the bus
        // log writes it: "M-W", address $0077, 2 bytes, $2C and $4C. $77 and $78 are where a
        // Commodore drive keeps its LISTEN and TALK address; $2C and $4C are those of device 12.
        // Seen on the serial bus of this emulation with HD DOS V1.92.
        private const string SwapTellsDevice8ToBe12 = "4D 2D 57 77 00 02 2C 4C";

        // The last line of every directory listing. With no drive 9 a DIRECTORY of device 9
        // gives no listing, so "the hard disk is not device 9" is checked as "no directory
        // came".
        private const string DirectoryEnd = "BLOCKS FREE";

        // "OPEN 1,n,15,"I":CLOSE 1:PRINT ST" shows whether a device answers as n: 0 when one
        // took the bytes. When nothing answers, BASIC stops the line at the OPEN with its own
        // error text, so that text is what follows the line on the screen. (Until the serial
        // bus fix of 2026-12-26 the drives without a processor answered every byte under ATN;
        // the OPEN then went through and PRINT ST gave -128, and a DIRECTORY of a missing
        // device 12 never came back.)
        private const string StOk = "0";

        private const string StNotPresent = "?DEVICE NOT PRESENT ERROR";

        // Emulated seconds the drive's DOS gets to act on a button.
        private const int ButtonSeconds = 5;

        private const int CommandSeconds = 60;

        // ── Tests ──

        /// <summary>
        /// HD-TOOLS makes a native and a 1581 partition and makes the 1581 one the default;
        /// then a BASIC program is saved in both, everything is powered off and on with the
        /// same hard disk file, and the program is loaded back, listed and run.
        /// </summary>
        [Test]
        [Order(1)]
        [Explicit(WhyExplicit)]
        public void HdTools_NativeAnd1581Partition_SaveAProgram_PowerOffAndOn_LoadItBack()
        {
            _bench = new C128CmdHdBench();
            C128CmdHdBench bench = _bench;
            OsTestReport? report = OsTestReport.Current;

            // Always made here, with every step in this test's report.
            MakePartitionedDisk(bench);
            bench.PowerOn(C128CmdHdBench.DriveStart.Normal);
            bench.WaitForDos();

            // The default partition is the 1581 one: 3160 blocks free on an empty 1581 disk.
            string screen = bench.Command("DIRECTORY U12", CommandSeconds);
            report?.Measure("directory of device 12, default partition", "2 \"EMU1581\", 3160 BLOCKS FREE", C128CmdHdBench.LineAfter(screen, "DIRECTORY U12"),
                screen.Contains(C128CmdHdBench.Emulation1581Name, StringComparison.Ordinal));
            Assert.That(screen, Does.Contain("2 \"" + C128CmdHdBench.Emulation1581Name).And.Contain("3160 BLOCKS FREE"), "The directory of the 1581 partition is not right.\n" + bench.Where());

            bench.Type("10 PRINT \"HELLO FROM THE HARD DISK\"\r");
            bench.Type("20 PRINT 6*7\r");
            bench.Command("SAVE \"HELLO81\",12", CommandSeconds);
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain("\"HELLO81\"").And.Contain("3159 BLOCKS FREE"), "HELLO81 is not in the 1581 partition.\n" + bench.Where());
            ExpectStatus(bench, "00, OK,00,00", "after SAVE into the 1581 partition");

            // Change to partition 1 (HD DOS command CP, manual section 6) and save there too.
            bench.Command("OPEN 15,12,15,\"CP1\":CLOSE 15", CommandSeconds);
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain("1 \"" + C128CmdHdBench.NativeName), "CP1 did not change to the native partition.\n" + bench.Where());
            bench.Command("SAVE \"HELLO\",12", CommandSeconds);
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain("\"HELLO\""), "HELLO is not in the native partition.\n" + bench.Where());

            // Power off and on: a new C128, a new 1571 and a new CMD HD on the same disk file.
            bench.PowerOn(C128CmdHdBench.DriveStart.Normal);
            bench.WaitForDos();

            bench.Command("LOAD \"HELLO81\",12", CommandSeconds);
            screen = bench.Command("LIST", CommandSeconds);
            Assert.That(screen, Does.Contain("10 PRINT \"HELLO FROM THE HARD DISK\"").And.Contain("20 PRINT 6*7"), "The program loaded from the 1581 partition is not the one saved.\n" + bench.Where());
            screen = bench.Command("RUN", CommandSeconds);
            report?.Measure("RUN of the program loaded from the hard disk", "HELLO FROM THE HARD DISK, then 42", C128CmdHdBench.LineAfter(screen, "RUN"),
                screen.Contains(" 42", StringComparison.Ordinal));
            Assert.That(screen, Does.Contain("HELLO FROM THE HARD DISK\n 42"), "The loaded program did not run right.\n" + bench.Where());

            // The same program from the native partition, by its number in the file name.
            bench.Command("NEW", CommandSeconds);
            bench.Command("LOAD \"1:HELLO\",12", CommandSeconds);
            screen = bench.Command("LIST", CommandSeconds);
            Assert.That(screen, Does.Contain("10 PRINT \"HELLO FROM THE HARD DISK\"").And.Contain("20 PRINT 6*7"), "The program loaded from the native partition is not the one saved.\n" + bench.Where());
        }

        /// <summary>
        /// SWAP 8 against the running DOS: the hard disk answers as device 8 and the 1571 that
        /// was device 8 answers as device 12; a second press puts both back.
        /// </summary>
        [Test]
        [Order(2)]
        [Explicit(WhyExplicit)]
        public void Swap8_TheHardDiskAnswersAsDevice8_AndThe1571AsDevice12_AndBack()
        {
            C128CmdHdBench bench = StartDos();

            // Before: the floppy with the utilities is device 8, the hard disk device 12.
            string screen = bench.Command("DIRECTORY \"LL*\"", CommandSeconds);
            Assert.That(screen, Does.Contain("\"LLFORMAT\""), "Before SWAP 8 device 8 is not the 1571 with the utilities disk.\n" + bench.Where());
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name), "Before SWAP 8 device 12 is not the hard disk.\n" + bench.Where());
            Assert.That(bench.Hd.Swap8Lamp, Is.False, "the SWAP 8 lamp before the button");

            bench.Hd.PressSwap8();
            bench.RunSeconds(ButtonSeconds);
            OsTestReport.Current?.Note("SWAP 8 pressed: lamp latch $" + bench.Hd.LampLatch.ToString("X2", CultureInfo.InvariantCulture));
            Assert.That(bench.Hd.Swap8Lamp, Is.True, "the SWAP 8 lamp after the button.\n" + bench.Where());
            Assert.That(bench.BusLogHas(SwapTellsDevice8ToBe12), Is.True, "The drive did not tell device 8 to become device 12 (M-W to $77).\n" + bench.Where());

            screen = bench.Command("DIRECTORY", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name), "After SWAP 8 device 8 is not the hard disk.\n" + bench.Where());
            screen = bench.Command("DIRECTORY U12,\"LL*\"", CommandSeconds);
            Assert.That(screen, Does.Contain("\"LLFORMAT\""), "After SWAP 8 device 12 is not the 1571.\n" + bench.Where());

            bench.Hd.PressSwap8();
            bench.RunSeconds(ButtonSeconds);
            Assert.That(bench.Hd.Swap8Lamp, Is.False, "the SWAP 8 lamp after the second press.\n" + bench.Where());

            screen = bench.Command("DIRECTORY \"LL*\"", CommandSeconds);
            Assert.That(screen, Does.Contain("\"LLFORMAT\""), "After the second SWAP 8 device 8 is not the 1571 again.\n" + bench.Where());
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name), "After the second SWAP 8 device 12 is not the hard disk again.\n" + bench.Where());
        }

        /// <summary>
        /// SWAP 9 against the running DOS, with no device 9 on the bus: the hard disk answers
        /// as device 9 and no longer as 12; a second press puts it back.
        /// </summary>
        [Test]
        [Order(3)]
        [Explicit(WhyExplicit)]
        public void Swap9_TheHardDiskAnswersAsDevice9_AndNotAs12_AndBack()
        {
            C128CmdHdBench bench = StartDos();

            string screen = bench.Command("DIRECTORY U9", CommandSeconds);
            Assert.That(screen, Does.Not.Contain(DirectoryEnd), "Before SWAP 9 a directory comes from device 9.\n" + bench.Where());
            Assert.That(StAfterOpen(bench, 12), Is.EqualTo(StOk), "Before SWAP 9 the hard disk does not answer as device 12.\n" + bench.Where());
            Assert.That(bench.Hd.Swap9Lamp, Is.False, "the SWAP 9 lamp before the button");

            bench.Hd.PressSwap9();
            bench.RunSeconds(ButtonSeconds);
            OsTestReport.Current?.Note("SWAP 9 pressed: lamp latch $" + bench.Hd.LampLatch.ToString("X2", CultureInfo.InvariantCulture));
            Assert.That(bench.Hd.Swap9Lamp, Is.True, "the SWAP 9 lamp after the button.\n" + bench.Where());

            screen = bench.Command("DIRECTORY U9", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name), "After SWAP 9 device 9 is not the hard disk.\n" + bench.Where());
            string st = StAfterOpen(bench, 12);
            OsTestReport.Current?.Measure("ST after OPEN to device 12 while the hard disk is swapped to 9", StNotPresent, st, st == StNotPresent);
            Assert.That(st, Is.EqualTo(StNotPresent), "After SWAP 9 the hard disk still answers as device 12.\n" + bench.Where());

            bench.Hd.PressSwap9();
            bench.RunSeconds(ButtonSeconds);
            Assert.That(bench.Hd.Swap9Lamp, Is.False, "the SWAP 9 lamp after the second press.\n" + bench.Where());

            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name), "After the second SWAP 9 device 12 is not the hard disk again.\n" + bench.Where());
            screen = bench.Command("DIRECTORY U9", CommandSeconds);
            Assert.That(screen, Does.Not.Contain(DirectoryEnd), "After the second SWAP 9 a directory still comes from device 9.\n" + bench.Where());
        }

        /// <summary>
        /// WRITE PROTECT against the running DOS: with the lamp lit a SAVE is refused with
        /// status 26 and the file is not there; after a second press the same SAVE works.
        /// </summary>
        [Test]
        [Order(4)]
        [Explicit(WhyExplicit)]
        public void WriteProtect_ASaveIsRefusedWithStatus26_AndWorksAfterTheSecondPress()
        {
            C128CmdHdBench bench = StartDos();
            Assert.That(bench.Hd.WriteProtectLamp, Is.False, "the WRITE PROTECT lamp before the button");

            bench.Hd.PressWriteProtect();
            bench.RunSeconds(ButtonSeconds);
            OsTestReport.Current?.Note("WRITE PROTECT pressed: lamp latch $" + bench.Hd.LampLatch.ToString("X2", CultureInfo.InvariantCulture));
            Assert.That(bench.Hd.WriteProtectLamp, Is.True, "the WRITE PROTECT lamp after the button.\n" + bench.Where());

            bench.Type("10 REM PROTECTED\r");
            bench.Command("SAVE \"WP\",12", CommandSeconds);
            string screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain(C128CmdHdBench.Emulation1581Name).And.Not.Contain("\"WP\""), "The file was written although WRITE PROTECT is on.\n" + bench.Where());
            bench.Command("SAVE \"WP\",12", CommandSeconds);
            // The two numbers after the text are the track and sector the DOS wanted to write.
            ExpectStatus(bench, "26,WRITE PROTECT ON,", "after SAVE with WRITE PROTECT on");

            bench.Hd.PressWriteProtect();
            bench.RunSeconds(ButtonSeconds);
            Assert.That(bench.Hd.WriteProtectLamp, Is.False, "the WRITE PROTECT lamp after the second press.\n" + bench.Where());

            bench.Command("SAVE \"WP\",12", CommandSeconds);
            screen = bench.Command("DIRECTORY U12", CommandSeconds);
            Assert.That(screen, Does.Contain("\"WP\""), "The file was not written after WRITE PROTECT was switched off.\n" + bench.Where());
        }

        /// <summary>Closes the hard disk file and removes the test's temporary folder.</summary>
        [TearDown]
        public void TearDownBench()
        {
            _bench?.Dispose();
            _bench = null;
        }

        /// <summary>Removes the partitioned hard disk file kept for the tests of this run.</summary>
        [OneTimeTearDown]
        public void RemoveKeptDisk()
        {
            string? folder = s_keptFolder;
            s_keptFolder = null;
            s_partitionedDisk = null;
            if (folder == null)
            {
                return;
            }
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // ── Private methods ──

        // A bench with the DOS running from a partitioned disk: device 8 the 1571 with the
        // utilities disk, device 12 the hard disk with the 1581 partition as its default.
        private C128CmdHdBench StartDos()
        {
            _bench = new C128CmdHdBench();
            C128CmdHdBench bench = _bench;
            string? kept = s_partitionedDisk;
            if (kept != null && File.Exists(kept))
            {
                bench.UseDisk(kept);
                OsTestReport.Current?.Note("Hard disk: a copy of the partitioned disk an earlier test of this run made (LLFORMAT, CREATE SYS and HD-TOOLS not run again).");
            }
            else
            {
                MakePartitionedDisk(bench);
            }
            bench.PowerOn(C128CmdHdBench.DriveStart.Normal);
            bench.WaitForDos();
            return bench;
        }

        // Install mode: LLFORMAT and CREATE SYS. Power off and on into configuration mode:
        // HD-TOOLS makes the two partitions. Then power off, and the disk file is kept for the
        // later tests of this run.
        private static void MakePartitionedDisk(C128CmdHdBench bench)
        {
            C128CmdHdBench.InstallAndMakePartitions(bench);

            if (s_keptFolder == null)
            {
                s_keptFolder = Path.Combine(Path.GetTempPath(), "rc-cmdhd-kept-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(s_keptFolder);
            }
            string kept = Path.Combine(s_keptFolder, "partitioned.dhd");
            bench.KeepDisk(kept);
            s_partitionedDisk = kept;
        }

        // Opens and closes the command channel of a device with the DOS command I (initialise,
        // changes nothing on the disk) and gives what PRINT ST then shows.
        private static string StAfterOpen(C128CmdHdBench bench, int device)
        {
            string line = "OPEN 1," + device.ToString(CultureInfo.InvariantCulture) + ",15,\"I\":CLOSE 1:PRINT ST";
            string screen = bench.Command(line, CommandSeconds);
            return C128CmdHdBench.LineAfter(screen, line);
        }

        // PRINT DS$ gives the status of the drive the last BASIC disk command went to; the
        // DIRECTORY U12 before it makes that device 12.
        private static void ExpectStatus(C128CmdHdBench bench, string expected, string when)
        {
            string screen = bench.Command("PRINT DS$", CommandSeconds);
            string status = C128CmdHdBench.LineAfter(screen, "PRINT DS$");
            bool right = status.StartsWith(expected, StringComparison.Ordinal);
            OsTestReport.Current?.Measure("status of device 12 " + when + " (PRINT DS$)", "starts with " + expected, status, right);
            Assert.That(status, Does.StartWith(expected), "Status of device 12 " + when + ".\n" + bench.Where());
        }
    }
}
