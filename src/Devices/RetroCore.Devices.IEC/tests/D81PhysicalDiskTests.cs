//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The arithmetic between a <c>.d81</c> file offset, a DOS block (track 1-80, sector 0-39)
    /// and a physical sector (cylinder 0-79, side 0-1, sector 1-10, first or second half),
    /// and the write-through of <see cref="D81PhysicalDisk"/> to its file. No ROM is needed.
    /// </summary>
    /// <remarks>
    /// That the 1581 ROM uses the same arithmetic is proven with the real ROM in
    /// <see cref="Lle1581DiskTests"/> (block read and write on both sides).
    /// </remarks>
    [TestFixture]
    public class D81PhysicalDiskTests
    {
        [Test]
        public void EveryBlock_PhysicalPlaceAndFileOffsetAgree()
        {
            bool[] seen = new bool[D81PhysicalDisk.ImageBytes / D81PhysicalDisk.BlockSize];
            for (int track = 1; track <= 80; track++)
            {
                for (int sector = 0; sector < 40; sector++)
                {
                    D81PhysicalDisk.ToPhysical(track, sector, out int cylinder, out int side, out int physicalSector, out int half);
                    int viaPhysical = D81PhysicalDisk.PhysicalOffset(cylinder, side, physicalSector) + half * D81PhysicalDisk.BlockSize;
                    int logical = D81PhysicalDisk.LogicalOffset(track, sector);

                    Assert.That(viaPhysical, Is.EqualTo(logical), "track " + track + " sector " + sector);
                    Assert.That(logical, Is.EqualTo(((track - 1) * 40 + sector) * 256));
                    Assert.That(cylinder, Is.EqualTo(track - 1));
                    Assert.That(side, Is.EqualTo(sector < 20 ? 0 : 1));
                    Assert.That(physicalSector, Is.InRange(1, 10));
                    Assert.That(seen[logical / 256], Is.False, "two blocks at one offset");
                    seen[logical / 256] = true;
                }
            }
        }

        [Test]
        public void KnownPlaces()
        {
            // First block of the disk.
            D81PhysicalDisk.ToPhysical(1, 0, out int cylinder, out int side, out int physicalSector, out int half);
            Assert.That(new int[] { cylinder, side, physicalSector, half }, Is.EqualTo(new int[] { 0, 0, 1, 0 }));
            // Last block of the disk: second half of the last sector on side 1 of the last cylinder.
            D81PhysicalDisk.ToPhysical(80, 39, out cylinder, out side, out physicalSector, out half);
            Assert.That(new int[] { cylinder, side, physicalSector, half }, Is.EqualTo(new int[] { 79, 1, 10, 1 }));
            Assert.That(D81PhysicalDisk.LogicalOffset(80, 39), Is.EqualTo(819200 - 256));
            // The directory header, track 40 sector 0.
            Assert.That(D81PhysicalDisk.LogicalOffset(40, 0), Is.EqualTo(0x61800));
            // First sector of side 1 on cylinder 0 follows the ten sectors of side 0.
            Assert.That(D81PhysicalDisk.PhysicalOffset(0, 1, 1), Is.EqualTo(5120));
        }

        [Test]
        public void NewFormattedImage_IsAnEmptyDiskToTheFileLevelImageCode()
        {
            byte[] image = D81PhysicalDisk.NewFormattedImage("EMPTY DISK", "E1");

            D81DiskImage files = new D81DiskImage(image);
            Assert.That(image.Length, Is.EqualTo(819200));
            Assert.That(files.DiskName, Is.EqualTo("EMPTY DISK"));
            Assert.That(files.DiskId, Is.EqualTo("E1"));
            Assert.That(files.DosType, Is.EqualTo("3D"));
            Assert.That(files.Directory().Count, Is.EqualTo(0));
            Assert.That(files.BlocksFree, Is.EqualTo(3160));

            // And a file can be put on it and read back.
            byte[] data = SyntheticD81.Pattern(1000, 11);
            Assert.That(files.WriteFile("FILE", data), Is.True);
            Assert.That(new D81DiskImage(image).ReadFile("FILE"), Is.EqualTo(data));
        }

        [Test]
        public void IsImageLength_TakesThePlainSizeAndTheSizeWithErrorBytes()
        {
            Assert.That(D81PhysicalDisk.IsImageLength(819200), Is.True);
            Assert.That(D81PhysicalDisk.IsImageLength(819200 + 3200), Is.True);
            Assert.That(D81PhysicalDisk.IsImageLength(819199), Is.False);
            Assert.That(D81PhysicalDisk.IsImageLength(174848), Is.False);
        }

        [Test]
        public void Write_GoesToTheFileAtTheSameOffset_AtOnce()
        {
            string folder = NewWorkFolder();
            try
            {
                string path = Path.Combine(folder, "disk.d81");
                File.WriteAllBytes(path, new byte[D81PhysicalDisk.ImageBytes]);
                D81PhysicalDisk disk = D81PhysicalDisk.OpenFile(path);

                byte[] block = new byte[512];
                for (int i = 0; i < block.Length; i++)
                {
                    block[i] = (byte)(i * 7 + 3);
                }
                int offset = D81PhysicalDisk.PhysicalOffset(79, 1, 10);
                disk.Write(offset, block);

                // Fresh read of the file, with the disk object still alive and not flushed.
                byte[] file = File.ReadAllBytes(path);
                Assert.That(file.Length, Is.EqualTo(D81PhysicalDisk.ImageBytes));
                for (int i = 0; i < block.Length; i++)
                {
                    Assert.That(file[offset + i], Is.EqualTo(block[i]), "byte " + i);
                }
                Assert.That(file[offset - 1], Is.EqualTo(0), "the byte before the sector is untouched");
                Assert.That(disk.HasUnsavedChanges, Is.False);
                Assert.That(disk.Read(offset, 512), Is.EqualTo(block));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void ReadOnly_WriteChangesNothing()
        {
            string folder = NewWorkFolder();
            try
            {
                string path = Path.Combine(folder, "disk.d81");
                File.WriteAllBytes(path, new byte[D81PhysicalDisk.ImageBytes]);
                D81PhysicalDisk disk = D81PhysicalDisk.OpenFile(path, readOnly: true);
                Assert.That(disk.IsReadOnly, Is.True);

                byte[] block = new byte[512];
                block[0] = 0xAA;
                disk.Write(0, block);

                Assert.That(disk.Read(0, 1)[0], Is.EqualTo(0));
                Assert.That(File.ReadAllBytes(path)[0], Is.EqualTo(0));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void OpenFile_WrongSize_Throws()
        {
            string folder = NewWorkFolder();
            try
            {
                string path = Path.Combine(folder, "short.d81");
                File.WriteAllBytes(path, new byte[1000]);
                Assert.That(DelegateFor(path), Throws.Exception);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static TestDelegate DelegateFor(string path)
        {
            return new OpenAttempt(path).Run;
        }

        // A named holder instead of a lambda that captures the path.
        private sealed class OpenAttempt
        {
            private readonly string _path;

            public OpenAttempt(string path)
            {
                _path = path;
            }

            public void Run()
            {
                D81PhysicalDisk.OpenFile(_path);
            }
        }

        private static string NewWorkFolder()
        {
            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "d81-" + Path.GetRandomFileName());
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
