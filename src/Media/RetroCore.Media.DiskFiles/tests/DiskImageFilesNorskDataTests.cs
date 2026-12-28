//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Testing;
using RetroIO.Storage.Ndfs.Creation;
using RetroIO.Storage.Ndfs.Drivers;

namespace RetroCore.Media.DiskFiles.Tests
{
    /// <summary>
    /// Norsk Data (SINTRAN) disks through <see cref="DiskImageFiles"/>: listed and read, never
    /// changed. One disk is made by the test, the other is the real TPE test floppy.
    /// </summary>
    [TestFixture]
    public sealed class DiskImageFilesNorskDataTests
    {
        private static readonly byte[] Content = MakeContent(5000);

        private string _folder = string.Empty;
        private string _disk = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-nddisk-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _disk = Path.Combine(_folder, "nd.img");
            File.WriteAllBytes(_disk, NdfsImageCreator.CreateImageBytes(new NdfsImageCreationOptions
            {
                Template = NdfsImageTemplate.Floppy12MB,
                DirectoryName = "TEST-DISK",
                // User SYSTEM is always made; this is the second one.
                Users = new List<NdfsUserCreationInfo> { new NdfsUserCreationInfo { UserName = "GUEST", PageQuota = 100 } },
            }));
            using FileStream file = new FileStream(_disk, FileMode.Open, FileAccess.ReadWrite);
            using NdfsDriver driver = new NdfsDriver();
            driver.Mount(file, false);
            driver.WriteFile("/GUEST/HELLO:SYMB", Content);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [Test]
        public void TheRoot_ListsTheUsers_AndAUser_ItsFiles()
        {
            using DiskImageFiles files = DiskImageFiles.Open(_disk, false, null);

            Assert.That(files.FileSystemType, Is.EqualTo("NDFS"));
            IReadOnlyList<DiskImageEntry> users = files.List("");
            Assert.That(users, Has.Count.EqualTo(2));
            Assert.That(users[0].Name, Is.EqualTo("SYSTEM"));
            Assert.That(users[1].Name, Is.EqualTo("GUEST"));
            Assert.That(users[1].IsFolder, Is.True);
            Assert.That(files.List("SYSTEM"), Is.Empty);
            IReadOnlyList<DiskImageEntry> list = files.List("\\guest");
            Assert.That(list, Has.Count.EqualTo(1));
            Assert.That(list[0].Name, Is.EqualTo("HELLO:SYMB"));
            Assert.That(list[0].IsFolder, Is.False);
            Assert.That(list[0].Size, Is.EqualTo(Content.Length));
        }

        [TestCase("\\GUEST\\HELLO:SYMB")]
        [TestCase("(GUEST)HELLO:SYMB")]
        [TestCase("(guest)hello:symb")]
        public void AFile_IsReadByEitherFormOfItsName(string name)
        {
            using DiskImageFiles files = DiskImageFiles.Open(_disk, false, null);

            Assert.That(files.ReadFile(name), Is.EqualTo(Content));
        }

        [Test]
        public void AUserThatIsNotThere_IsNotFound()
        {
            using DiskImageFiles files = DiskImageFiles.Open(_disk, false, null);

            DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => files.List("NOBODY"))!;
            Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.NotFound));
        }

        [Test]
        public void AFileThatIsNotThere_IsNotFound()
        {
            using DiskImageFiles files = DiskImageFiles.Open(_disk, false, null);

            DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => files.ReadFile("(GUEST)NO-SUCH:SYMB"))!;
            Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.NotFound));
        }

        [Test]
        public void OpenedForChanges_IsRefused_AndTheDiskIsUnchanged()
        {
            byte[] before = File.ReadAllBytes(_disk);

            DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(_disk, true, null))!;

            Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.ReadOnly));
            Assert.That(File.ReadAllBytes(_disk), Is.EqualTo(before), "and the file is not held open");
        }

        [Test]
        public void APartitionNumber_IsRefused()
        {
            DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(_disk, false, 0))!;
            Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.NoSuchPartition));
        }

        // The floppy's first file is the TPE monitor, 56182 bytes long.
        [Test]
        public void TheTpeTestFloppy_GivesItsMonitorProgram()
        {
            string image = TestDataFiles.Require("NdFloppies", "Nd-210523I01-XX-01D.img");
            using DiskImageFiles files = DiskImageFiles.Open(image, false, null);

            IReadOnlyList<DiskImageEntry> list = files.List("FLOPPY-USER");

            Assert.That(list[0].Name, Is.EqualTo("TPE-MON-100-B01:BPUN"));
            Assert.That(list[0].Size, Is.EqualTo(56182));
            Assert.That(files.ReadFile("(FLOPPY-USER)TPE-MON-100-B01:BPUN"), Has.Length.EqualTo(56182));
        }

        private static byte[] MakeContent(int length)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = (byte)(i * 7);
            }
            return bytes;
        }
    }
}
