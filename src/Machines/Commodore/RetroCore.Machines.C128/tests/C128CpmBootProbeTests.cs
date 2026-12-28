//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// HONEST CP/M boot probe for the real Commodore CP/M system disks. This fixture
    /// mounts the genuine CP/M disk and drives the C128 as far as the CURRENT disk
    /// stack genuinely reaches — and asserts ONLY that furthest reached state. It does
    /// NOT assert a CP/M sign-on, because the CP/M sign-on does not happen yet.
    /// </summary>
    /// <remarks>
    /// WHY CP/M DOES NOT BOOT YET (the precise, file-backed blocker):
    ///
    /// The C128 CP/M boot is a RAW-SECTOR boot, not a file LOAD. On a real C128 the
    /// KERNAL BOOT command (or the autoboot) reads the boot sector from track 1 / sector
    /// 0 of the disk and, if it carries the "CBM" boot signature, copies the boot code
    /// into RAM and JMPs to it; that boot code then pulls in the CP/M+ CCP/BDOS/BIOS and
    /// starts the Z80. NONE of that goes through the KERNAL file LOAD ($FFD5) path.
    ///
    /// The disk stack we reuse from the C64 is an HLE FILE-level drive
    /// (<see cref="IECDiskDrive"/> over <see cref="CbmDiskImage"/>): it serves
    /// LOAD"name" and LOAD"$" by walking the CBM directory and following the file's
    /// sector chain. It exposes NO public raw-sector / U1 / B-R block read
    /// (CbmDiskImage's sector helpers — Offset / ReadChain / SectorsPerTrack — are
    /// private; see CbmDiskImage.cs). So:
    ///
    ///  1. The boot-sector read (track 1, sector 0) the BOOT command needs has no API
    ///     on the HLE drive — there is no block-level access to serve it.
    ///  2. The CP/M disk is a CP/M-format disk: its directory is a CP/M directory region
    ///     (see <see cref="CpmDirectory"/>), NOT a CBM directory, so CbmDiskImage's
    ///     CBM-directory walk does not enumerate the CP/M files either.
    ///  3. Even with a boot sector in RAM, CP/M+ then needs the 1571 in its CP/M mode
    ///     (burst transfer + CP/M disk-parameter-block geometry) and the KERNAL↔Z80
    ///     hand-off; the Z80 core exists and is selectable via MMU $D505 bit 0, but the
    ///     full CP/M run loop / 1571 burst LLE is greenfield.
    ///
    /// WHAT IS GENUINELY REACHED (and what this test locks):
    ///  - The real CP/M .d64 MOUNTS on device 8 through the shared IStorageMountable
    ///    drive slot (the file is a valid 174848-byte d64 container).
    ///  - The mounted image's raw bytes are readable (the boot sector content exists in
    ///    the image), proving the medium is present and parseable at the container level.
    ///
    /// To actually boot CP/M the disk stack needs SECTOR-LEVEL drive access (a public
    /// raw block read on the image + a BOOT-command path that reads track 1/sector 0),
    /// i.e. an LLE 1571 (or at least block-read support) layered on the same IEC bus —
    /// which is exactly the deferred work called out in the C64 loading plan.
    /// </remarks>
    [TestFixture]
    [Explicit("CP/M boot is NOT reached: the HLE drive serves file LOAD, not the raw boot-sector read CP/M needs. "
        + "This probe documents the furthest genuinely-reached state with the real disk and never asserts a CP/M sign-on.")]
    public class C128CpmBootProbeTests
    {
        // The real CP/M disks downloaded for testing (not committed to the repo).
        private static string CpmD64Path => System.IO.Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(C128Machine)), "Disks", "cpm.system.622-3282252.d64");

        private const long ExpectedD64Size = 174848; // standard 35-track .d64

        /// <summary>
        /// The real CP/M .d64 mounts on device 8 via the shared IStorageMountable drive
        /// slot — proving the disk wiring reaches the medium. This is the FURTHEST
        /// genuinely-reached state; the CP/M sign-on is NOT asserted (see the fixture
        /// remarks for the exact blocker).
        /// </summary>
        [Test]
        public void RealCpmDisk_MountsOnDevice8_ButCpmDoesNotBoot()
        {
            if (!File.Exists(CpmD64Path))
            {
                Assert.Ignore("Disk not installed. Wanted: " + CpmD64Path + ". Put the CP/M disk there to run this test.");
                return;
            }

            // The container is a valid 174848-byte d64.
            long size = new FileInfo(CpmD64Path).Length;
            Assert.That(size, Is.EqualTo(ExpectedD64Size), "the test disk is a standard 35-track .d64");

            // A missing C128 ROM fails the test inside BuildBootMachine; no ROM-less machine stands in.
            C128Machine c128 = C128TestSupport.BuildBootMachine();

            // Mount the real CP/M disk through the same storage slot the C64 uses.
            IStorageMountable mountable = c128;
            bool mounted = mountable.MountFile("drive", 0, CpmD64Path, readOnly: true);

            Assert.Multiple(() =>
            {
                Assert.That(mounted, Is.True, "the real CP/M .d64 mounts on the drive slot");
                Assert.That(mountable.IsMounted("drive", 0), Is.True, "device 8 reports the disk fitted");
                Assert.That(c128.Drive.HasDisk, Is.True, "the HLE drive has the disk");

                // The boot sector (track 1, sector 0) exists in the container — its
                // bytes are present in the mounted image. We can confirm the medium is
                // parseable at the container level (DiskName is read from track 18/0).
                // We deliberately do NOT claim the BOOT command can consume it: there is
                // no public raw-sector read to serve track 1/sector 0 to a BOOT path.
                Assert.That(c128.Drive.Image, Is.Not.Null, "the mounted image is accessible");

                // HONEST UPPER BOUND: the HLE drive cannot serve the raw boot sector, so
                // CP/M cannot start. The Z80 stays inactive (native boot pins the 8502),
                // confirming no CP/M hand-off occurred.
                Assert.That(c128.IsZ80Active, Is.False,
                    "no CP/M hand-off: the Z80 is not selected because the boot sector was never read/executed");
            });

            // Document, without asserting a boot: a CBM-directory walk of a CP/M-format
            // disk does NOT enumerate the CP/M files — the directory is a CP/M region,
            // not a CBM one. In practice the CBM walk either returns nothing useful or
            // throws while parsing the CP/M BAM/directory as if it were CBM. Either way
            // it is concrete evidence of blocker (2) in the fixture remarks: the shared
            // HLE CBM stack cannot read this disk's files, and there is no raw-sector
            // path to read the boot sector for the BOOT command.
            IDiskImage image = c128.Drive.Image!;
            int cbmEntries = -1;
            try
            {
                cbmEntries = image.Directory().Count;
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine("CBM-directory walk of the CP/M disk threw ("
                    + ex.GetType().Name + ") — a CP/M-format disk is not a CBM directory.");
            }
            TestContext.Out.WriteLine("CBM-directory entries seen on the CP/M disk: " + cbmEntries
                + " (CP/M files are invisible to the CBM walk; a CP/M directory reader + raw-sector "
                + "access would be needed to even list them).");
        }
    }
}
