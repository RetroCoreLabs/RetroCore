//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SunOS disk images the Sun-4m tests start from.
    /// </summary>
    /// <remarks>
    /// The images are not kept in the repository. They are looked for in one place, the folder
    /// the program's disk picker opens for a Sun-4m
    /// (<c>&lt;data folder&gt;/Machines/Sun4m/Media/HardDisks</c>), with the shared lookup
    /// <see cref="TestRoms.InstalledFolder"/>. A test that needs one FAILS when it is not there.
    /// A running SunOS writes to its disk, so a test never mounts the kept image: it mounts a copy
    /// (<see cref="CopyOf"/>) and deletes that afterwards.
    /// </remarks>
    internal static class Sun4mDiskImages
    {
        /// <summary>
        /// SunOS 4.1.4 on the LX, configured, saved while it was running: a boot repairs it.
        /// </summary>
        public const string LxConfigured = "LX_SunOS-4-1-4_configured.img";

        // The folder the copies are made in, beside the test program: the images are 2 GB each,
        // and the system's temporary folder can be kept in memory.
        private const string CopyFolder = "DiskCopies";

        /// <summary>
        /// The folder the images are kept in, whether it is there or not.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string Folder() => Path.Combine(RetroCorePaths.GetRoot(), FolderUnderDataRoot());

        /// <summary>
        /// Gives the full path of a kept image, and fails the test when it is not there.
        /// </summary>
        /// <param name="fileName">
        /// The image's file name.
        /// </param>
        /// <returns>
        /// The full path. Not to be mounted for writing: see <see cref="CopyOf"/>.
        /// </returns>
        public static string Require(string fileName)
        {
            return Path.Combine(TestRoms.InstalledFolder("Sun-4m", FolderUnderDataRoot(), fileName), fileName);
        }

        /// <summary>
        /// Makes a writable copy of an image, on the same disk as the test program.
        /// </summary>
        /// <param name="image">
        /// The full path of the image to copy.
        /// </param>
        /// <returns>
        /// The full path of the copy; the caller deletes it.
        /// </returns>
        public static string CopyOf(string image)
        {
            string folder = Path.Combine(AppContext.BaseDirectory, CopyFolder);
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(folder, Path.GetFileNameWithoutExtension(image) + "-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            return copy;
        }

        // The folder the program's own disk picker opens for this machine, seen from the data folder.
        private static string FolderUnderDataRoot()
        {
            return Path.GetRelativePath(
                RetroCorePaths.GetRoot(),
                RetroCorePaths.GetDeclaredMediaPath(typeof(Sun4mLxMachine), MachineMediaType.HardDisks));
        }
    }
}
