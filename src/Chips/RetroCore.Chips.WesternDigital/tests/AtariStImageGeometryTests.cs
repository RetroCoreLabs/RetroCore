//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The geometry of a raw Atari ST disk image, from its boot sector and from its size.
    /// </summary>
    /// <remarks>
    /// Sources: Atari ST Internals (Abacus 1985), pages 178-180, the boot sectors "protobt" makes; The Concise Atari ST
    /// Reference Guide, pages 2.32-2.33, the places of the fields.
    /// </remarks>
    [TestFixture]
    public sealed class AtariStImageGeometryTests
    {
        private sealed class Disk
        {
            public readonly WD17XXFDC Controller = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            public readonly bool Accepted;

            public Disk(byte[] image, string name)
            {
                BlockReadDelegate read = (controller, unit, position, count) =>
                {
                    byte[] bytes = new byte[count];
                    System.Array.Copy(image, position, bytes, 0, System.Math.Min(count, image.Length - position));
                    return bytes;
                };
                Controller.SetReady(true);
                Controller.Reset();
                Controller.WireStorageCallbacks("floppy0", read, (controller, unit, position, bytes) => { }, (controller, unit) => unit == 0,
                    (controller, unit) => new DeviceInfo { FilePath = name, Size = image.Length, IsReadOnly = true });
                Accepted = Controller.InsertMountedFloppy(true);
            }

            // Reads the sector and gives its number in the file, or -1 when the disk has no such sector.
            public int Read(int track, int side, int sector)
            {
                Controller.SetSide(side);
                Controller.Write(0, 0x08);
                Controller.Read(0);
                Controller.Write(3, (byte)track);
                Controller.Write(0, 0x1B);
                Controller.Read(0);
                Controller.Write(2, (byte)sector);
                Controller.Write(0, 0x80);
                if ((Controller.Read(0) & 0x10) != 0) return -1;
                int number = 0;
                for (int i = 0; i < 512; i++)
                {
                    byte value = Controller.Read(3);
                    if (i == 510) number = value << 8;
                    if (i == 511) number |= value;
                }

                return number;
            }
        }

        // An image whose sectors have their number in the last two bytes.
        private static byte[] Image(int sectors)
        {
            byte[] image = new byte[sectors * 512];
            for (int i = 0; i < sectors; i++)
            {
                image[i * 512 + 510] = (byte)(i >> 8);
                image[i * 512 + 511] = (byte)i;
            }

            return image;
        }

        private static byte[] WithBootSector(byte[] image, int bytesPerSector, int diskSectors, int sectorsPerTrack, int sides)
        {
            PutWord(image, 0x0B, bytesPerSector);
            PutWord(image, 0x13, diskSectors);
            PutWord(image, 0x18, sectorsPerTrack);
            PutWord(image, 0x1A, sides);
            return image;
        }

        private static void PutWord(byte[] image, int offset, int value)
        {
            image[offset] = (byte)value;
            image[offset + 1] = (byte)(value >> 8);
        }

        // The last sector of the last track of the last side is the last one of the file, and the sector, the
        // side and the track behind it do not exist.
        private static void CheckGeometry(Disk disk, int tracks, int sides, int sectors)
        {
            Assert.That(disk.Accepted, Is.True, "the image is a disk");
            int last = tracks * sides * sectors - 1;
            Assert.That(disk.Read(tracks - 1, sides - 1, sectors), Is.EqualTo(last), "last sector");
            Assert.That(disk.Read(1, 0, 1), Is.EqualTo(sides * sectors), "first sector of track 1");
            Assert.That(disk.Read(0, 0, sectors + 1), Is.EqualTo(-1), "one sector more");
            Assert.That(disk.Read(0, 1, 1), Is.EqualTo(sides == 2 ? sectors : -1), "side 1");
        }

        /// <summary>
        /// The four boot sectors of "protobt". The two with 720 sectors are only told apart by the boot sector.
        /// </summary>
        /// <param name="tracks">
        /// Tracks.
        /// </param>
        /// <param name="sides">
        /// Sides.
        /// </param>
        [TestCase(40, 1)]
        [TestCase(40, 2)]
        [TestCase(80, 1)]
        [TestCase(80, 2)]
        public void BootSector_OfAtarisFormats(int tracks, int sides)
        {
            int total = tracks * sides * 9;
            CheckGeometry(new Disk(WithBootSector(Image(total), 512, total, 9, sides), "a.st"), tracks, sides, 9);
        }

        /// <summary>
        /// The boot sector decides where the size alone would say something else.
        /// </summary>
        /// <param name="tracks">
        /// Tracks.
        /// </param>
        /// <param name="sides">
        /// Sides.
        /// </param>
        /// <param name="sectors">
        /// Sectors in a track.
        /// </param>
        [TestCase(80, 1, 21)]
        [TestCase(40, 2, 8)]
        [TestCase(77, 2, 9)]
        public void BootSector_WinsOverTheSize(int tracks, int sides, int sectors)
        {
            int total = tracks * sides * sectors;
            CheckGeometry(new Disk(WithBootSector(Image(total), 512, total, sectors, sides), "a.st"), tracks, sides, sectors);
        }

        /// <summary>
        /// A disk formatted further in than its boot sector says.
        /// </summary>
        [Test]
        public void BootSector_MayCountFewerTracksThanTheFileHas()
        {
            // 738 sectors could also be 82 tracks on one side.
            CheckGeometry(new Disk(WithBootSector(Image(41 * 2 * 9), 512, 720, 9, 2), "a.st"), 41, 2, 9);
        }

        /// <summary>
        /// Fields that do not agree with each other or with the size do not count: 720 sectors are then 80 tracks
        /// on one side.
        /// </summary>
        /// <param name="bytesPerSector">
        /// BPS.
        /// </param>
        /// <param name="diskSectors">
        /// SEC.
        /// </param>
        /// <param name="sectorsPerTrack">
        /// SPT.
        /// </param>
        /// <param name="sides">
        /// SIDE.
        /// </param>
        [TestCase(0, 720, 9, 2, TestName = "Bytes in a sector 0")]
        [TestCase(1024, 720, 9, 2, TestName = "Bytes in a sector 1024")]
        [TestCase(512, 1440, 9, 2, TestName = "More sectors than the file")]
        [TestCase(512, 208, 9, 2, TestName = "No whole number of tracks")]
        [TestCase(512, 719, 9, 2, TestName = "One sector short of a whole track")]
        [TestCase(512, 360, 9, 2, TestName = "20 tracks fewer than the file")]
        [TestCase(512, 720, 0, 2, TestName = "No sectors in a track")]
        [TestCase(512, 720, 9, 0, TestName = "No sides")]
        [TestCase(512, 720, 3, 3, TestName = "Three sides")]
        [TestCase(512, 720, 720, 1, TestName = "One track")]
        [TestCase(512, 0, 9, 2, TestName = "No sectors on the disk")]
        public void BootSector_ThatDoesNotAgree_IsNotUsed(int bytesPerSector, int diskSectors, int sectorsPerTrack, int sides)
        {
            CheckGeometry(new Disk(WithBootSector(Image(720), bytesPerSector, diskSectors, sectorsPerTrack, sides), "a.st"), 80, 1, 9);
        }

        /// <summary>
        /// Images without a boot sector.
        /// </summary>
        /// <param name="total">
        /// Sectors in the file.
        /// </param>
        /// <param name="tracks">
        /// Tracks.
        /// </param>
        /// <param name="sides">
        /// Sides.
        /// </param>
        /// <param name="sectors">
        /// Sectors in a track.
        /// </param>
        [TestCase(360, 40, 1, 9)]
        [TestCase(720, 80, 1, 9)]
        [TestCase(1440, 80, 2, 9)]
        [TestCase(1458, 81, 2, 9)]
        [TestCase(1640, 82, 2, 10)]
        [TestCase(1680, 84, 2, 10)]
        [TestCase(1760, 80, 2, 11)]
        [TestCase(1804, 82, 2, 11)]
        [TestCase(2880, 80, 2, 18)]
        [TestCase(5760, 80, 2, 36)]
        public void Size_GivesTheGeometry(int total, int tracks, int sides, int sectors)
        {
            CheckGeometry(new Disk(Image(total), "a.st"), tracks, sides, sectors);
        }

        /// <summary>
        /// A file that is no disk of this kind is refused.
        /// </summary>
        /// <param name="bytes">
        /// Length of the file.
        /// </param>
        [TestCase(1)]
        [TestCase(512)]
        [TestCase(240 * 512)]
        [TestCase(737_280 + 1)]
        [TestCase(737_280 - 512)]
        [TestCase(2_003 * 512)]
        [TestCase(20_000_000)]
        public void Size_ThatIsNoDisk_IsRefused(int bytes)
        {
            Assert.That(new Disk(new byte[bytes], "a.st").Accepted, Is.False);
        }

        /// <summary>
        /// An .img file is read in the same way.
        /// </summary>
        [Test]
        public void ImgFile_IsReadTheSameWay()
        {
            CheckGeometry(new Disk(WithBootSector(Image(720), 512, 720, 9, 2), "a.img"), 40, 2, 9);
        }
    }
}
