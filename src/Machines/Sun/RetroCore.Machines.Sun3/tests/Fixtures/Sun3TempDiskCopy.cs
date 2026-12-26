//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Fixtures
{
    /// <summary>
    /// A temporary writable copy of a disk image, mounted on SCSI target 0 of a Sun-3, and
    /// removed again when the test is done.
    /// </summary>
    /// <remarks>
    /// <para>SunOS writes to its root disk while it boots. The tests stop the machine part way,
    /// so a disk that was booted is left as a filesystem that was never shut down cleanly; the
    /// next boot's fsck then stops in single-user mode. Booting the test-fixtures image itself
    /// damaged it that way after a few runs. Every test now boots its own copy, so the image in
    /// test-fixtures is only ever read, the same way the Sun-2 SunOS test does it.</para>
    /// <para>The storage layer keeps the image file open while it is mounted, so
    /// <see cref="Dispose"/> unmounts it before deleting the copy.</para>
    /// </remarks>
    internal sealed class Sun3TempDiskCopy : IDisposable
    {
        /// <summary>
        /// The machine the copy is mounted on.
        /// </summary>
        private readonly Sun3Machine _machine;

        /// <summary>
        /// Copy <paramref name="sourceImage"/> to a new temporary file.
        /// </summary>
        /// <param name="machine">
        /// The machine to mount the copy on.
        /// </param>
        /// <param name="sourceImage">
        /// The image to copy; it is only read.
        /// </param>
        private Sun3TempDiskCopy(Sun3Machine machine, string sourceImage)
        {
            _machine = machine;
            CopyPath = Path.Combine(Path.GetTempPath(), "sun3-disk-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(sourceImage, CopyPath);
        }

        /// <summary>
        /// Path of the temporary copy.
        /// </summary>
        public string CopyPath { get; }

        /// <summary>
        /// True when the copy was mounted on SCSI target 0.
        /// </summary>
        public bool Mounted { get; private set; }

        /// <summary>
        /// Copy <paramref name="sourceImage"/> to a temporary file and mount the copy
        /// read-write on SCSI target 0 of <paramref name="machine"/>.
        /// </summary>
        /// <param name="machine">
        /// The machine to mount the copy on.
        /// </param>
        /// <param name="sourceImage">
        /// The image to copy; it is only read.
        /// </param>
        /// <returns>
        /// The copy. Dispose it at the end of the test to unmount and delete it.
        /// </returns>
        public static Sun3TempDiskCopy Mount(Sun3Machine machine, string sourceImage)
        {
            Sun3TempDiskCopy copy = new Sun3TempDiskCopy(machine, sourceImage);
            copy.Mounted = machine.Storage.MountFile("scsi", 0, copy.CopyPath, readOnly: false);
            Assert.That(copy.Mounted, Is.True, "mount the temporary disk copy on SCSI target 0");
            return copy;
        }

        /// <summary>
        /// Unmount the copy and delete it.
        /// </summary>
        public void Dispose()
        {
            if (Mounted)
            {
                _machine.Storage.Unmount("scsi", 0);
                Mounted = false;
            }

            File.Delete(CopyPath);
        }
    }
}
