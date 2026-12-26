//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;

using RetroCore.Machines.Base.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Storage
{
    /// <summary>
    /// Pins the fixed VHD reader and writer against Microsoft's "Virtual Hard Disk Image Format
    /// Specification" 1.0: the trailer layout, the checksum, the size check, refusal of dynamic and
    /// damaged files, the old 511-byte trailer, and the appendix's geometry calculation.
    /// </summary>
    [TestFixture]
    public sealed class FixedVhdTests
    {
        private string _folder = string.Empty;

        /// <summary>
        /// Creates an empty temporary folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreFixedVhd", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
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
        /// The trailer's fixed fields sit where the spec puts them, big-endian.
        /// </summary>
        [Test]
        public void Footer_HasTheSpecLayout()
        {
            Guid id = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
            byte[] f = FixedVhd.BuildFooter(306, 4, 17, id, new DateTime(2000, 1, 1, 0, 1, 40, DateTimeKind.Utc));

            Assert.That(f.Length, Is.EqualTo(512));
            Assert.That(System.Text.Encoding.ASCII.GetString(f, 0, 8), Is.EqualTo("conectix"));
            Assert.That(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(8)), Is.EqualTo(0x00000002u), "features: the reserved bit set");
            Assert.That(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(12)), Is.EqualTo(0x00010000u), "file format version");
            Assert.That(BinaryPrimitives.ReadUInt64BigEndian(f.AsSpan(16)), Is.EqualTo(ulong.MaxValue), "data offset of a fixed disk");
            Assert.That(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(24)), Is.EqualTo(100u), "seconds since 2000-01-01");
            Assert.That(BinaryPrimitives.ReadUInt64BigEndian(f.AsSpan(40)), Is.EqualTo(306UL * 4 * 17 * 512), "original size");
            Assert.That(BinaryPrimitives.ReadUInt64BigEndian(f.AsSpan(48)), Is.EqualTo(306UL * 4 * 17 * 512), "current size");
            Assert.That(BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(56)), Is.EqualTo((ushort)306));
            Assert.That(f[58], Is.EqualTo(4));
            Assert.That(f[59], Is.EqualTo(17));
            Assert.That(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(60)), Is.EqualTo(2u), "disk type fixed");
            Assert.That(f[68], Is.EqualTo(0x00), "unique id, big-endian, first byte");
            Assert.That(f[83], Is.EqualTo(0xFF), "unique id, big-endian, last byte");
            for (int i = 84; i < 512; i++)
            {
                Assert.That(f[i], Is.EqualTo(0), "saved state and reserved bytes are zero, byte " + i);
            }
        }

        /// <summary>
        /// The checksum is the spec's: every byte but the four checksum bytes, summed and inverted.
        /// Worked independently here from the bytes.
        /// </summary>
        [Test]
        public void Footer_ChecksumIsTheOnesComplementOfTheByteSum()
        {
            byte[] f = FixedVhd.BuildFooter(615, 4, 17, Guid.NewGuid(), DateTime.UtcNow);

            uint sum = 0;
            for (int i = 0; i < f.Length; i++)
            {
                if (i < 64 || i >= 68) sum += f[i];
            }

            Assert.That(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(64)), Is.EqualTo(~sum));
        }

        /// <summary>
        /// A new disk is made at its final size at once (the sectors plus the trailer), and reads back
        /// as a fixed VHD with the same geometry.
        /// </summary>
        [Test]
        public void Create_MakesTheFullSizeAndReadsBack()
        {
            string path = Path.Combine(_folder, "c.vhd");

            FixedVhd.Create(path, 977, 5, 17);

            long disk = 977L * 5 * 17 * 512;
            Assert.That(new FileInfo(path).Length, Is.EqualTo(disk + 512));
            using FileStream fs = File.OpenRead(path);
            Assert.That(FixedVhd.Probe(fs, out FixedVhdFooter footer, out string? problem), Is.EqualTo(VhdProbeResult.Fixed), problem);
            Assert.That(footer.DiskBytes, Is.EqualTo(disk));
            Assert.That(footer.FooterBytes, Is.EqualTo(512));
            Assert.That(footer.Cylinders, Is.EqualTo(977));
            Assert.That(footer.Heads, Is.EqualTo(5));
            Assert.That(footer.SectorsPerTrack, Is.EqualTo(17));
            Assert.That(fs.Position, Is.EqualTo(0), "the probe leaves the stream where it was");
        }

        /// <summary>
        /// Creating a disk never overwrites a file that is already there.
        /// </summary>
        [Test]
        public void Create_RefusesAnExistingFile()
        {
            string path = Path.Combine(_folder, "keep.img");
            File.WriteAllBytes(path, new byte[368640]);

            Assert.Throws<IOException>(() => FixedVhd.Create(path, 306, 4, 17));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(368640));
        }

        /// <summary>
        /// A raw image (no cookie at its end) is reported as not a VHD.
        /// </summary>
        [Test]
        public void RawImage_IsNotAVhd()
        {
            using MemoryStream ms = new MemoryStream(new byte[306 * 4 * 17 * 512]);

            Assert.That(FixedVhd.Probe(ms, out _, out _), Is.EqualTo(VhdProbeResult.NotVhd));
        }

        /// <summary>
        /// One flipped byte in the trailer makes the checksum fail, and the file is not used.
        /// </summary>
        [Test]
        public void DamagedTrailer_IsNotUsable()
        {
            byte[] image = Image(FixedVhd.BuildFooter(306, 4, 17, Guid.NewGuid(), DateTime.UtcNow));
            image[image.Length - 512 + 58] ^= 0x01;   // heads

            using MemoryStream ms = new MemoryStream(image);
            Assert.That(FixedVhd.Probe(ms, out _, out string? problem), Is.EqualTo(VhdProbeResult.NotUsable));
            Assert.That(problem, Does.Contain("checksum"));
        }

        /// <summary>
        /// A dynamic VHD is refused in plain words, not read as raw sectors.
        /// </summary>
        [Test]
        public void DynamicVhd_IsNotUsable()
        {
            byte[] f = FixedVhd.BuildFooter(306, 4, 17, Guid.NewGuid(), DateTime.UtcNow);
            BinaryPrimitives.WriteUInt32BigEndian(f.AsSpan(60), 3);
            Reseal(f, f.Length);

            using MemoryStream ms = new MemoryStream(Image(f));
            Assert.That(FixedVhd.Probe(ms, out _, out string? problem), Is.EqualTo(VhdProbeResult.NotUsable));
            Assert.That(problem, Does.Contain("dynamic"));
        }

        /// <summary>
        /// A trailer whose size does not match the data in front of it is refused.
        /// </summary>
        [Test]
        public void SizeMismatch_IsNotUsable()
        {
            byte[] f = FixedVhd.BuildFooter(306, 4, 17, Guid.NewGuid(), DateTime.UtcNow);
            byte[] image = new byte[306 * 4 * 17 * 512 - 512 + 512];   // one sector short
            Buffer.BlockCopy(f, 0, image, image.Length - 512, 512);

            using MemoryStream ms = new MemoryStream(image);
            Assert.That(FixedVhd.Probe(ms, out _, out string? problem), Is.EqualTo(VhdProbeResult.NotUsable));
            Assert.That(problem, Does.Contain("bytes"));
        }

        /// <summary>
        /// The 511-byte trailer of Virtual PC before 2004 is accepted, and the disk is everything in front
        /// of it.
        /// </summary>
        [Test]
        public void OldTrailer_Of511Bytes_IsAccepted()
        {
            byte[] f = FixedVhd.BuildFooter(306, 4, 17, Guid.NewGuid(), DateTime.UtcNow);
            byte[] old = new byte[511];
            Buffer.BlockCopy(f, 0, old, 0, 511);
            Reseal(old, 511);
            long disk = 306L * 4 * 17 * 512;
            byte[] image = new byte[disk + 511];
            Buffer.BlockCopy(old, 0, image, (int)disk, 511);

            using MemoryStream ms = new MemoryStream(image);
            Assert.That(FixedVhd.Probe(ms, out FixedVhdFooter footer, out string? problem), Is.EqualTo(VhdProbeResult.Fixed), problem);
            Assert.That(footer.DiskBytes, Is.EqualTo(disk));
            Assert.That(footer.FooterBytes, Is.EqualTo(511));
        }

        /// <summary>
        /// The spec's appendix geometry, worked by hand. 64 MB = 131072 sectors: 17 sectors per track,
        /// 131072 / 17 = 7710 cylinders times heads, heads = (7710 + 1023) / 1024 = 8, 7710 is under
        /// 8 * 1024, so cylinders = 7710 / 8 = 963.
        /// </summary>
        [Test]
        public void Geometry_64MB_Is963x8x17()
        {
            FixedVhd.ComputeGeometry(131072, out int c, out int h, out int s);

            Assert.That((c, h, s), Is.EqualTo((963, 8, 17)));
        }

        /// <summary>
        /// The appendix's second branch, worked by hand: 1 GB = 2097152 sectors. 2097152 / 17 = 123361,
        /// heads = 121 (over 16), so 31 sectors and 16 heads: 2097152 / 31 = 67650, still at least
        /// 16 * 1024, so 63 sectors: 2097152 / 63 = 33288, cylinders = 33288 / 16 = 2080.
        /// </summary>
        [Test]
        public void Geometry_1GB_Is2080x16x63()
        {
            FixedVhd.ComputeGeometry(2097152, out int c, out int h, out int s);

            Assert.That((c, h, s), Is.EqualTo((2080, 16, 63)));
        }

        /// <summary>
        /// The appendix's large-disk branch: from 65535 * 16 * 63 sectors on, 255 sectors and 16 heads.
        /// 66059280 / 255 = 259056, cylinders = 259056 / 16 = 16191.
        /// </summary>
        [Test]
        public void Geometry_LargeDisk_Uses255Sectors()
        {
            FixedVhd.ComputeGeometry(65535L * 16 * 63, out int c, out int h, out int s);

            Assert.That((c, h, s), Is.EqualTo((16191, 16, 255)));
        }

        private static byte[] Image(byte[] footer)
        {
            byte[] image = new byte[306 * 4 * 17 * 512 + footer.Length];
            Buffer.BlockCopy(footer, 0, image, image.Length - footer.Length, footer.Length);
            return image;
        }

        // Rewrites the checksum after a test changed a field, using the spec's rule.
        private static void Reseal(byte[] f, int length)
        {
            uint sum = 0;
            for (int i = 0; i < length; i++)
            {
                if (i < 64 || i >= 68) sum += f[i];
            }
            BinaryPrimitives.WriteUInt32BigEndian(f.AsSpan(64), ~sum);
        }
    }
}
