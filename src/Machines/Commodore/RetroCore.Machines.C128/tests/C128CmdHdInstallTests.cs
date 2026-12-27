//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Installing the CMD HD system from CMD's own utilities disk, on a C128 with a real-ROM 1571
// as device 8 and the CMD HD (real boot ROM, SCSI disk) in install mode.
//
// The steps are those of the CMD HD user's manual: LLFORMAT (low-level format), then CREATE
// SYS, which goes on into REWRITE DOS, then RESET on the drive, which then starts the DOS from
// the disk and answers as device 12.
//
// The run writes down every step (what was typed, what the screen showed, a picture) in the
// test report, and when a step does not come it fails saying where both processors are, what
// the drive's SCSI disk was last asked and what was last on the serial bus.

using System.Globalization;

using NUnit.Framework;

using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    [TestFixture]
    public class C128CmdHdInstallTests
    {
        // ── Fields ──

        private C128CmdHdBench? _bench;

        // ── Constants ──

        private const string WhyExplicit = "Long: formats a CMD HD and installs its system from the CMD utilities disk. Needs the C128, 1571 and CMD HD ROMs and the disk Machines/C128/Disks/CMDHD/cmd-hard.d64 in the data folder.";

        // ── Tests ──

        /// <summary>
        /// LLFORMAT, CREATE SYS (with REWRITE DOS), RESET on the drive, then a directory of
        /// device 12.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void ToolsDisk_LowLevelFormat_CreateSys_ThenTheDriveBootsItsDosAsDevice12()
        {
            _bench = new C128CmdHdBench();
            C128CmdHdBench bench = _bench;
            bench.PowerOn(C128CmdHdBench.DriveStart.Install);
            OsTestReport? report = OsTestReport.Current;

            bench.InstallSystem();

            // ── RESET on the drive: it starts the DOS from the disk ──
            bench.Hd.PressReset();
            bench.RunSeconds(20);
            string after = "after RESET the drive's ROM is " + (bench.Hd.RomSwitchedIn ? "still switched in" : "switched out (the DOS runs from RAM)")
                + ", drive CPU at $" + bench.Hd.ProgramCounter.ToString("X4", CultureInfo.InvariantCulture);
            report?.Note(after);
            Assert.That(bench.Hd.RomSwitchedIn, Is.False, "The drive did not start a DOS from the disk: " + after + "\n" + bench.Where());

            // CREATE SYS makes no partition (its own text: "YOU WILL HAVE TO USE HD-TOOLS TO
            // CREATE NEW PARTITIONS"), so there is no directory to list yet. What can be
            // shown is that device 12 is there and gives its status: the KERNAL prints
            // "DEVICE NOT PRESENT" when nothing answers, and DS$ is read from the device.
            bench.Type("DIRECTORY U12\r");
            bench.Step("DIRECTORY U12", "READY.", 60, afterText: "DIRECTORY U12");
            bench.Type("PRINT DS$\r");
            bench.Step("PRINT DS$", "READY.", 60, afterText: "PRINT DS$");

            string screen = bench.ScreenText();
            string status = C128CmdHdBench.LineAfter(screen, "PRINT DS$");
            report?.Measure("status of device 12 after DIRECTORY U12 (PRINT DS$)", "two digits, a comma, a text from the drive", status,
                C128CmdHdBench.StatusLooksRight(status));
            Assert.That(screen, Does.Not.Contain("DEVICE NOT PRESENT"), "device 12 did not answer.\n" + bench.Where());
            Assert.That(C128CmdHdBench.StatusLooksRight(status), Is.True, "PRINT DS$ gave no drive status but \"" + status + "\".\n" + bench.Where());
        }

        /// <summary>Closes the hard disk file and removes the temporary folder.</summary>
        [TearDown]
        public void TearDownBench()
        {
            _bench?.Dispose();
            _bench = null;
        }
    }
}
