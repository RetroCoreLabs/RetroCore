//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Sun-3/60 boot tests with the SunOS 4.1.1 root disk attached to
    /// SCSI ID 0. The 1 GiB <c>HD0.sun360.sunos-4-1-1.img</c> lives at
    /// <c>test-fixtures/</c> (gitignored via <c>test-fixtures/.gitignore</c>);
    /// tests <see cref="Assert.Ignore(string)"/> when the file is absent so
    /// CI / fresh-clone environments without the local image don't fail.
    /// </summary>
    /// <remarks>
    /// <para>The master copy of this image (under
    /// <c>...\Media\Disks\org\</c>) is READ-ONLY and never referenced by
    /// any test. SunOS writes to the disk during boot (superblock, lastlog,
    /// utmp, swap) so the master would corrupt on the first run. The
    /// working copy at <c>test-fixtures/</c> is the only mount target.
    /// See the <c>reference_sun3_sunos_image</c> memory entry for the
    /// re-copy procedure after a corrupted boot run.</para>
    ///
    /// <para><b>Goals for this fixture (incremental):</b></para>
    /// <list type="number">
    ///   <item><description>Attaching an image must NOT break the PROM
    ///   cold-boot regression -- this is the regression gate version of
    ///   <c>Sun3_60_Boot_ReachesNormalEnableMode</c> with a real disk on
    ///   the bus.</description></item>
    ///   <item><description>(Future) Block 0 of the image reaches the
    ///   PROM via the NCR5380 boot-mode redirect when the monitor issues
    ///   <c>b sd()</c>. Currently parked under task #2 in the session
    ///   notes -- requires either EEPROM autoboot or monitor-prompt
    ///   keystroke injection.</description></item>
    ///   <item><description>(Future, Block B / C) SunOS kernel banner
    ///   reaches ttya. Depends on LANCE / RTC / mouse driver work that
    ///   the HANDOFF doc lists as not-yet-done.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class Sun3_60_BootWithSunosImageTests
    {
        /// <summary>SunOS 4.1.1 working-copy image path. Gitignored; absent on CI.</summary>
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        /// <summary>Enable=0xA8 (NOTBOOT|SDVMA|VIDEO) -- PROM cold boot complete.</summary>
        private const byte EnableNormalMode = 0xA8;

        /// <summary>
        /// 100 M instructions -- same budget the disk-less boot test uses.
        /// Attaching a SCSI target should NOT change the cold-boot timing
        /// materially (PROM's SCSI probe runs after Enable=0xA8 has already
        /// been set).
        /// </summary>
        private const int MaxBootInstructions = 100_000_000;

        /// <summary>
        /// Regression gate: PROM cold boot to Enable=0xA8 must still
        /// complete when a real SunOS root disk is mounted on SCSI ID 0.
        /// </summary>
        /// <remarks>
        /// <para>Catches breakage in the storage-attach path that would
        /// otherwise only surface during PROM SCSI probing later in boot.
        /// If this fails: the storage slot wiring, FileBackedScsiStorage
        /// hookup, or SCSI device creation broke the cold-boot timing.</para>
        /// </remarks>
        [Test]
        public void Sun3_60_Boot_WithImage_ReachesNormalEnableMode()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore(
                    "SunOS 4.1.1 disk image not present at " + imagePath
                    + " -- see reference_sun3_sunos_image memory entry for "
                    + "how to populate the working copy from the master.");
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // Mount BEFORE Reset() so the PROM's cold-boot SCSI probe (if it
            // runs during the budget) sees a populated target. The storage
            // slot is registered in the Sun3Machine ctor; Storage.MountFile
            // calls the mount handler which Sun3SIBoard.CreateSCSIDevice's
            // a Sun3Disk-preset target at ID 0 and binds the file stream.
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            bool mounted = disk.Mounted;
            Assert.That(mounted, Is.True,
                "Storage.MountFile failed -- precondition for the boot path. "
                + "Path was " + imagePath);
            Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True);

            machine.Reset();

            // Identical drive loop to Sun3_60_Boot_ReachesNormalEnableMode --
            // small batches via machine.Run() so the DeviceScheduler ticks
            // all chips, with promptly-detected halt + zero-progress guards.
            const int BatchSize = 1024;
            bool reached = false;
            uint lastPc = machine.M68K.State.PC;
            string failure = string.Empty;
            long retired = 0;
            long reachedAt = 0;

            try
            {
                while (retired < MaxBootInstructions && !reached)
                {
                    int remaining = (int)(MaxBootInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    lastPc = machine.M68K.State.PC;
                    if (machine.EnableRegister.Register == EnableNormalMode)
                    {
                        reached = true;
                        reachedAt = retired;
                        break;
                    }
                    if (machine.M68K.State.HaltedFlag != 0)
                    {
                        failure = "CPU halted after " + retired.ToString("N0")
                                + " retired instructions (double fault inside ExecuteOne)";
                        break;
                    }
                    if (thisBatch == 0)
                    {
                        failure = "Run() returned 0 retired instructions after "
                                + retired.ToString("N0") + " total -- aborting";
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                failure = "exception after " + retired.ToString("N0")
                        + " retired instructions: " + ex.GetType().Name + ": " + ex.Message;
            }

            string diag =
                "Sun-3/60 PROM boot diagnostic (SunOS disk attached at ID 0):\n"
                + "  image                     : " + imagePath + "\n"
                + "  reached Enable=0x" + EnableNormalMode.ToString("X2")
                + "      : " + reached + " (at instr " + reachedAt.ToString("N0") + ")\n"
                + "  instructions retired      : " + retired.ToString("N0")
                + " / " + MaxBootInstructions.ToString("N0") + "\n"
                + "  last PC                   : 0x" + lastPc.ToString("X8") + "\n"
                + "  SSP                       : 0x" + machine.M68K.State.SSP.ToString("X8") + "\n"
                + "  Enable register           : 0x" + machine.EnableRegister.Register.ToString("X2") + "\n"
                + "  hdd:0 still mounted       : " + machine.Storage.IsMounted("scsi", 0) + "\n"
                + "  failure                   : "
                + (string.IsNullOrEmpty(failure) ? "none" : failure);

            Assert.That(reached, Is.True,
                "PROM cold boot to Enable=0x" + EnableNormalMode.ToString("X2")
                + " must still complete when a SunOS disk is mounted on SCSI ID 0. "
                + "Attaching a target should not affect the cold-boot timing "
                + "(SCSI probing runs after the Enable register is set).\n" + diag);
        }
    }
}
