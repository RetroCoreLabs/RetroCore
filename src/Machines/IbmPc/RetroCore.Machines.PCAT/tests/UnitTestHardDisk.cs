//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The 10 MB hard disk with PC-DOS 3.30 installed that the PC/AT tests start from.
    /// </summary>
    /// <remarks>
    /// The image is not kept in the repository. It is looked for in ONE place: the PC/AT's
    /// <c>HardDisks</c> folder in the data folder in use
    /// (<c>&lt;data folder&gt;/Machines/PCAT/Media/HardDisks/unittest-hd10.img</c>). A test that needs it
    /// FAILS when it is not there, and the message gives the full path.
    /// A mounted hard disk file is written to while the guest runs, so a test never mounts the kept
    /// file: it mounts a copy (<see cref="CopyOf"/>) and deletes that afterwards.
    /// </remarks>
    internal static class UnitTestHardDisk
    {
        /// <summary>The file name of the hard disk image.</summary>
        public const string FileName = "unittest-hd10.img";

        /// <summary>
        /// Gives the full path of the kept image, and fails the test when the file is not there.
        /// </summary>
        /// <returns>The full path of the image file. Not to be mounted: see <see cref="CopyOf"/>.</returns>
        public static string RequirePath()
        {
            string path = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", FileName);
            Assert.That(File.Exists(path), Is.True,
                "Disk image not installed. The PC-DOS hard disk is not at " + path + ". Put the file there to run this test.");
            return path;
        }

        /// <summary>
        /// Makes a temporary, writable copy of a disk image.
        /// </summary>
        /// <param name="image">The image to copy.</param>
        /// <returns>The full path of the copy; the caller deletes it with <see cref="TryDelete"/>.</returns>
        public static string CopyOf(string image)
        {
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-hd10-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            return copy;
        }

        /// <summary>
        /// Deletes a copy. One that is still held open is left in the temporary folder.
        /// </summary>
        /// <param name="path">The copy to delete.</param>
        public static void TryDelete(string path)
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}
