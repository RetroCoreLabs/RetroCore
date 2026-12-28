//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The raw sector side of <see cref="CbmDiskImage"/>: writing one sector straight into the
    /// image file, the read-only state, and the sector counts of a 40-track image.
    /// </summary>
    [TestFixture]
    public class CbmDiskImageRawSectorTests
    {
        private string _tempDir = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-rawsector-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                string[] files = Directory.GetFiles(_tempDir);
                for (int i = 0; i < files.Length; i++)
                {
                    File.SetAttributes(files[i], FileAttributes.Normal);
                }
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void ImageFromAReadOnlyFile_IsAWriteProtectedDisk()
        {
            string path = Path.Combine(_tempDir, "locked.d64");
            File.WriteAllBytes(path, SyntheticD64.Build(out _, out _));
            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(path), path);
            Assert.That(image.IsReadOnly, Is.False);

            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.That(image.IsReadOnly, Is.True);
            Assert.Throws<InvalidOperationException>(() => image.WriteRawSector(1, 0, new byte[256]));
        }

        [Test]
        public void WriteRawSector_PutsThe256BytesInTheFileAtOnce()
        {
            string path = Path.Combine(_tempDir, "raw.d64");
            File.WriteAllBytes(path, SyntheticD64.Build(out _, out _));
            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(path), path);

            byte[] sector = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                sector[i] = (byte)(255 - i);
            }
            Assert.That(image.WriteRawSector(35, 16, sector), Is.True);

            byte[] back = new byte[256];
            CbmDiskImage reopened = new CbmDiskImage(File.ReadAllBytes(path));
            reopened.ReadRawSector(35, 16, back);
            Assert.That(back, Is.EqualTo(sector));
            // Only that sector changed: the file is the old image with 256 bytes replaced.
            reopened.ReadRawSector(35, 15, back);
            Assert.That(back[0], Is.EqualTo((byte)((35 + 15 * 3) & 0xFF)));
        }

        [Test]
        public void FortyTrackImage_HasSeventeenSectorsOnTracks36To40()
        {
            // 40 tracks: 683 sectors of tracks 1-35 plus 5 tracks of 17 = 768 sectors.
            byte[] d64 = new byte[196608];
            for (int i = 0; i < 256; i++)
            {
                d64[196608 - 256 + i] = (byte)i;   // the last sector of the file: track 40 sector 16
            }
            CbmDiskImage image = new CbmDiskImage(d64);
            Assert.That(image.SectorsOnImageTrack(36), Is.EqualTo(17));
            Assert.That(image.SectorsOnImageTrack(40), Is.EqualTo(17));

            byte[] sector = new byte[256];
            image.ReadRawSector(40, 16, sector);
            Assert.That(sector[255], Is.EqualTo((byte)255), "track 40 sector 16 is the last 256 bytes of the file");
            Assert.Throws<ArgumentOutOfRangeException>(() => image.ReadRawSector(40, 17, sector));
        }

        /// <summary>
        /// 42 tracks: 768 sectors of tracks 1-40 plus two tracks of 17, with or without the byte for each
        /// sector's error. The disk for the drive with its own ROM has the tracks too.
        /// </summary>
        /// <param name="errorBytes">Bytes after the sectors.</param>
        [TestCase(0)]
        [TestCase(802)]
        public void FortyTwoTrackImage_IsReadToItsLastSector(int errorBytes)
        {
            byte[] d64 = new byte[802 * 256 + errorBytes];
            for (int i = 0; i < 256; i++)
            {
                d64[801 * 256 + i] = (byte)i;
            }
            CbmDiskImage image = new CbmDiskImage(d64);
            Assert.That(image.TrackCount, Is.EqualTo(42));

            byte[] sector = new byte[256];
            image.ReadRawSector(42, 16, sector);
            Assert.That(sector[255], Is.EqualTo((byte)255));
            Assert.That(GcrDisk.FromCbmImage(image).TrackCount, Is.EqualTo(42));
        }
    }
}
