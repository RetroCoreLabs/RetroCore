//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The PC-DOS 3.30 boot floppy (360 KB) the PC/XT boot tests put in drive A:.
    /// </summary>
    /// <remarks>
    /// The image is not kept in the repository. It is looked for in the PC/XT's <c>Disks</c> folder in
    /// the data folder in use (<c>&lt;data folder&gt;/Machines/PCXT/Media/Disks/pcdos330.img</c>), the
    /// folder the machine's own floppy slot offers images from, and then in the PC/AT's: the PC/AT tests
    /// use the same diskette, so one file serves both. A test that needs the floppy FAILS when it is in
    /// neither, and the message gives both full paths: a skipped test looks green and proves nothing.
    /// </remarks>
    internal static class PcDosFloppy
    {
        /// <summary>The file name of the PC-DOS 3.30 floppy image.</summary>
        public const string FileName = "pcdos330.img";

        // The PC/AT's folder in the data folder, by name: these tests do not use the PC/AT package.
        private const string PcAtFolder = "PCAT";

        /// <summary>
        /// Gives the full path of the PC-DOS 3.30 floppy image, and fails the test when the
        /// file is not there.
        /// </summary>
        /// <returns>The full path of the image file.</returns>
        public static string RequirePath()
        {
            string path = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcXtMachine)), "Disks", FileName);
            if (File.Exists(path))
            {
                return path;
            }

            string shared = Path.Combine(RetroCorePaths.GetMachineMediaRoot(PcAtFolder), "Disks", FileName);
            Assert.That(File.Exists(shared), Is.True,
                "Disk image not installed. The PC-DOS 3.30 floppy is not at " + path + " and not at " + shared
                + ". Put the file in one of the two to run this test.");
            return shared;
        }
    }
}
