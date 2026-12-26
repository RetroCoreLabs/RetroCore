//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC-DOS 3.30 boot floppy (360 KB) the PC/AT boot tests put in drive A:.
    /// </summary>
    /// <remarks>
    /// The image is not kept in the repository. It is looked for in ONE place: the PC/AT's
    /// <c>Disks</c> folder in the data folder in use
    /// (<c>&lt;data folder&gt;/Machines/PCAT/Media/Disks/pcdos330.img</c>), the folder the machine's
    /// own floppy slot offers images from. A test that needs the floppy FAILS when it is not
    /// there, and the message gives the full path: a skipped test looks green and proves nothing.
    /// </remarks>
    internal static class PcDosFloppy
    {
        /// <summary>The file name of the PC-DOS 3.30 floppy image.</summary>
        public const string FileName = "pcdos330.img";

        /// <summary>
        /// Gives the full path of the PC-DOS 3.30 floppy image, and fails the test when the
        /// file is not there.
        /// </summary>
        /// <returns>The full path of the image file.</returns>
        public static string RequirePath()
        {
            string path = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt286Machine)), "Disks", FileName);
            Assert.That(File.Exists(path), Is.True,
                "Disk image not installed. The PC-DOS 3.30 floppy is not at " + path + ". Put the file there to run this test.");
            return path;
        }
    }
}
