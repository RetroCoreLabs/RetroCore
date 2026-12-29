//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Testing
{
    /// <summary>
    /// The SunOS disk images the tests of the SPARC Suns start from.
    /// </summary>
    /// <remarks>
    /// The images are not kept in the repository. They are looked for in one place for each family,
    /// the folder the program's disk picker opens for its machines
    /// (<c>&lt;data folder&gt;/Machines/&lt;family&gt;/Media/HardDisks</c>), with the shared lookup
    /// <see cref="TestRoms.InstalledFolder"/>. A test that needs one FAILS when it is not there.
    /// A running SunOS writes to its disk, so a test never mounts the kept image: it mounts a copy
    /// (<see cref="CopyOf"/>) and deletes that afterwards.
    /// </remarks>
    internal static class SunDiskImages
    {
        // The folder the copies are made in, beside the test program: the images are 2 GB each,
        // and the system's temporary folder can be kept in memory.
        private const string CopyFolder = "DiskCopies";

        /// <summary>
        /// The folder a machine's images are kept in, whether it is there or not.
        /// </summary>
        /// <param name="machineType">
        /// The machine.
        /// </param>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string Folder(Type machineType) => Path.Combine(RetroCorePaths.GetRoot(), FolderUnderDataRoot(machineType));

        /// <summary>
        /// Gives the full path of a kept image, and fails the test when it is not there.
        /// </summary>
        /// <param name="machineType">
        /// A machine of the family the image is for.
        /// </param>
        /// <param name="fileName">
        /// The image's file name.
        /// </param>
        /// <returns>
        /// The full path. Not to be mounted for writing: see <see cref="CopyOf"/>.
        /// </returns>
        public static string Require(Type machineType, string fileName)
        {
            return Path.Combine(TestRoms.InstalledFolder(machineType.Name, FolderUnderDataRoot(machineType), fileName), fileName);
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
        private static string FolderUnderDataRoot(Type machineType)
        {
            return Path.GetRelativePath(
                RetroCorePaths.GetRoot(),
                RetroCorePaths.GetDeclaredMediaPath(machineType, MachineMediaType.HardDisks));
        }
    }
}
