//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Machines.Base.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Storage
{
    /// <summary>
    /// Pins that a disk image has at most one writer: a second writable mount of an image that is
    /// already mounted writable is refused with a plain message, while readers may still open it.
    /// </summary>
    /// <remarks>
    /// Ronny's decision 2026-12-10, after two Sun-3 runs wrote one disk at the same time. On Windows the
    /// refusal comes from the file share mode; on Linux from a lock over the whole file, which a writable
    /// mount takes (the share mode alone let a second writer in, measured on Linux the same day). Native
    /// macOS has no such lock in .NET and is not covered.
    /// </remarks>
    [TestFixture]
    [Platform("Win,Linux")]
    public sealed class FileSystemStorageBackendSharingTests
    {
        private string _folder = string.Empty;
        private string _image = string.Empty;

        /// <summary>
        /// Creates a temporary folder with a small raw image.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreBackendSharing", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _image = Path.Combine(_folder, "disk.img");
            File.WriteAllBytes(_image, new byte[4096]);
        }

        /// <summary>
        /// Removes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        /// <summary>
        /// A second writable mount is refused, and the message says the image is already open for writing.
        /// </summary>
        [Test]
        public void SecondWriter_IsRefused()
        {
            FileSystemStorageBackend backend = new FileSystemStorageBackend();
            IStorageHandle first = backend.Open(_image, readOnly: false);
            try
            {
                // Any IOException: since 2026-12-10 it is DiskImageInUseException, so the storage manager can keep the reason.
                IOException? refused = Assert.Catch<IOException>(() => backend.Open(_image, readOnly: false));
                Assert.That(refused!.Message, Does.Contain("already open for writing"));
            }
            finally
            {
                backend.Close(first);
            }
        }

        /// <summary>
        /// A read-only mount still opens while a writer holds the image.
        /// </summary>
        [Test]
        public void Reader_OpensBesideAWriter()
        {
            FileSystemStorageBackend backend = new FileSystemStorageBackend();
            IStorageHandle writer = backend.Open(_image, readOnly: false);
            try
            {
                IStorageHandle reader = backend.Open(_image, readOnly: true);
                backend.Close(reader);
            }
            finally
            {
                backend.Close(writer);
            }
        }

        /// <summary>
        /// Once the writer is closed, the image can be mounted writable again.
        /// </summary>
        [Test]
        public void ClosedWriter_AllowsANewWriter()
        {
            FileSystemStorageBackend backend = new FileSystemStorageBackend();
            backend.Close(backend.Open(_image, readOnly: false));

            IStorageHandle again = backend.Open(_image, readOnly: false);
            backend.Close(again);
        }

        /// <summary>
        /// The open the slot registry uses for stream-only slots follows the same rule: a second writer is
        /// refused with the plain message, a reader still opens.
        /// </summary>
        [Test]
        public void DiskImageFile_SecondWriter_IsRefused_ReaderOpens()
        {
            using FileStream writer = DiskImageFile.Open(_image, readOnly: false);
            DiskImageInUseException? refused = Assert.Throws<DiskImageInUseException>(() => DiskImageFile.Open(_image, readOnly: false));
            Assert.That(refused!.Message, Does.Contain("already open for writing"));
            using FileStream reader = DiskImageFile.Open(_image, readOnly: true);
            Assert.That(reader.CanRead, Is.True);
        }

        /// <summary>
        /// A mount refused because another writer has the image keeps the reason, so the machine can say why
        /// its drive is empty (MachineBase.MediaProblem); a later good mount clears nothing it should not.
        /// </summary>
        [Test]
        public void StorageManager_RefusedMount_KeepsTheReason()
        {
            FileSystemStorageBackend backend = new FileSystemStorageBackend();
            IStorageHandle other = backend.Open(_image, readOnly: false);
            try
            {
                MachineStorageManager manager = new MachineStorageManager(new FileSystemStorageBackend());
                Assert.That(manager.Mount("scsi0", 0, _image, readOnly: false), Is.False);
                Assert.That(manager.OpenProblem(_image), Does.Contain("already open for writing"));
                Assert.That(manager.OpenProblem(Path.Combine(_folder, "other.img")), Is.Null);
            }
            finally
            {
                backend.Close(other);
            }
        }

        /// <summary>
        /// A file another program keeps wholly to itself is refused in plain words, for writing and
        /// for reading, not with the system's own error.
        /// </summary>
        /// <param name="readOnly">Whether the image is opened read-only.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Open_ImageHeldWithoutSharing_IsRefusedAsInUse(bool readOnly)
        {
            using FileStream holder = new FileStream(_image, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            Assert.Throws<DiskImageInUseException>(() => DiskImageFile.Open(_image, readOnly).Dispose());
        }
    }
}
