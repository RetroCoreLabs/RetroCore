//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// The AWS and HET file layout: six-byte headers, little-endian lengths, flags 0x80 start,
    /// 0x40 tape mark, 0x20 end, HET compression in the low bits of flags byte 1.
    /// </summary>
    [TestFixture]
    public sealed class AwsTapeImageTests
    {
        /// <summary>
        /// How the other program holds the file so that opening it for writing is refused. Windows
        /// refuses a writer when the holder shares reading only. Linux and macOS refuse it only when
        /// the holder shares nothing: .NET keeps to FileShare there with an advisory lock that is
        /// shared for every value but None (measured on Linux, 2026-12-27).
        /// </summary>
        private static readonly FileShare s_holderShares = OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None;

        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-tape-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        /// <summary>
        /// A new tape image another program still holds without write sharing (as a virus scanner can,
        /// right after the file is written) is opened writable once that program lets go.
        /// </summary>
        [Test]
        public void Open_WaitsForAnotherProgramToLetGoOfANewImage()
        {
            string path = Path.Combine(_folder, "held.aws");
            using (AwsTapeImage.Create(path))
            {
            }

            FileStream holder = new FileStream(path, FileMode.Open, FileAccess.Read, s_holderShares);
            using System.Threading.Timer release = new System.Threading.Timer(_ => holder.Dispose(), null, 300, System.Threading.Timeout.Infinite);
            long started = Environment.TickCount64;
            using AwsTapeImage image = AwsTapeImage.Open(path, true);
            long took = Environment.TickCount64 - started;
            Assert.That(image.IsWritable, Is.True);
            Assert.That(took, Is.GreaterThanOrEqualTo(250), "the open waited for the other program");
            Assert.That(took, Is.LessThan(AwsTapeImage.InUseWaitMilliseconds), "the open came as soon as the file was free");
        }

        /// <summary>A tape image held for longer than the wait still fails with the system's own file-in-use error.</summary>
        [Test]
        public void Open_GivesTheFileInUseErrorWhenTheImageStaysHeld()
        {
            string path = Path.Combine(_folder, "kept.aws");
            using (AwsTapeImage.Create(path))
            {
            }

            using (FileStream holder = new FileStream(path, FileMode.Open, FileAccess.Read, s_holderShares))
            {
                long started = Environment.TickCount64;
                IOException? error = Assert.Throws<IOException>(() => AwsTapeImage.Open(path, true));
                long took = Environment.TickCount64 - started;
                // ERROR_SHARING_VIOLATION on Windows; EWOULDBLOCK on Linux (11) and macOS (35).
                int inUse = OperatingSystem.IsWindows() ? 32 : OperatingSystem.IsMacOS() ? 35 : 11;
                Assert.That(error!.HResult & 0xFFFF, Is.EqualTo(inUse), error.Message);
                Assert.That(took, Is.GreaterThanOrEqualTo(AwsTapeImage.InUseWaitMilliseconds - 50));
            }
        }

        [Test]
        public void Written_block_and_tape_mark_have_the_published_header_layout()
        {
            string path = Path.Combine(_folder, "a.aws");
            using (AwsTapeImage image = AwsTapeImage.Create(path))
            {
                image.AppendBlock(new byte[] { 0xC1, 0xC2, 0xC3 });
                image.AppendTapeMark();
            }

            byte[] file = File.ReadAllBytes(path);
            Assert.That(file, Is.EqualTo(new byte[]
            {
                0x03, 0x00, 0x00, 0x00, 0xA0, 0x00, 0xC1, 0xC2, 0xC3,
                0x00, 0x00, 0x03, 0x00, 0x40, 0x00,
            }));
        }

        [Test]
        public void A_block_longer_than_one_header_is_split_and_read_back_whole()
        {
            string path = Path.Combine(_folder, "b.aws");
            byte[] data = TapeTestRig.Fill(7, 70000);
            using (AwsTapeImage image = AwsTapeImage.Create(path))
            {
                image.AppendBlock(data);
            }

            byte[] file = File.ReadAllBytes(path);
            Assert.That(file[4], Is.EqualTo(0x80), "first piece: start only");
            int second = 6 + 65535;
            Assert.That(file[second + 4], Is.EqualTo(0x20), "second piece: end only");
            Assert.That(file[second + 2] | (file[second + 3] << 8), Is.EqualTo(65535), "previous length");

            using AwsTapeImage again = AwsTapeImage.Open(path, false);
            Assert.That(again.BlockCount, Is.EqualTo(1));
            Assert.That(again.BlockLength(0), Is.EqualTo(70000));
            Assert.That(again.ReadBlock(0), Is.EqualTo(data));
        }

        [TestCase((byte)0x80, false)]
        [TestCase((byte)0x81, true)]
        public void A_block_marked_zlib_in_flags_byte_2_is_decompressed(byte flags1Extra, bool bothMarks)
        {
            byte[] data = TapeTestRig.Fill(1, 5000);
            using MemoryStream ms = new MemoryStream();
            using (ZLibStream z = new ZLibStream(ms, CompressionLevel.Optimal, true))
            {
                z.Write(data);
            }

            byte[] packed = ms.ToArray();
            string path = Path.Combine(_folder, "z2.aws");
            using (FileStream f = File.Create(path))
            {
                f.Write(new byte[] { (byte)packed.Length, (byte)(packed.Length >> 8), 0, 0, (byte)(flags1Extra | 0x20), 0x80 });
                f.Write(packed);
                f.Write(new byte[] { 0, 0, (byte)packed.Length, (byte)(packed.Length >> 8), 0x40, 0 });
            }

            if (bothMarks)
            {
                Assert.Throws<InvalidDataException>(() => AwsTapeImage.Open(path, false).Dispose(), "marked compressed twice");
                return;
            }

            using AwsTapeImage image = AwsTapeImage.Open(path, false);
            Assert.That(image.BlockCount, Is.EqualTo(2));
            Assert.That(image.ReadBlock(0), Is.EqualTo(data));
        }

        [Test]
        public void A_het_zlib_block_is_decompressed()
        {
            byte[] data = TapeTestRig.Fill(1, 5000);
            byte[] packed;
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZLibStream z = new ZLibStream(ms, CompressionLevel.Optimal, true))
                {
                    z.Write(data);
                }

                packed = ms.ToArray();
            }

            string path = Path.Combine(_folder, "c.het");
            using (FileStream f = File.Create(path))
            {
                f.Write(new byte[] { (byte)packed.Length, (byte)(packed.Length >> 8), 0, 0, 0xA1, 0 });
                f.Write(packed);
                f.Write(new byte[] { 0, 0, (byte)packed.Length, (byte)(packed.Length >> 8), 0x40, 0 });
            }

            using AwsTapeImage image = AwsTapeImage.Open(path, false);
            Assert.That(image.BlockCount, Is.EqualTo(2));
            Assert.That(image.BlockLength(0), Is.EqualTo(5000));
            Assert.That(image.ReadBlock(0), Is.EqualTo(data));
            Assert.That(image.IsTapeMark(1), Is.True);
        }

        [Test]
        public void A_damaged_het_bzip2_block_is_rejected()
        {
            // bzip2 blocks are decoded now (S370TapeMaintenanceTests); two bytes "BZ" are not a
            // whole bzip2 stream.
            string path = Path.Combine(_folder, "d.het");
            File.WriteAllBytes(path, new byte[] { 2, 0, 0, 0, 0xA2, 0, 0x42, 0x5A });
            Assert.Throws<InvalidDataException>(() => AwsTapeImage.Open(path, false));
        }

        [Test]
        public void A_wrong_previous_length_is_rejected()
        {
            string path = Path.Combine(_folder, "e.aws");
            File.WriteAllBytes(path, new byte[] { 1, 0, 0, 0, 0xA0, 0, 0x11, 0, 0, 5, 0, 0x40, 0 });
            Assert.Throws<InvalidDataException>(() => AwsTapeImage.Open(path, false));
        }

        [Test]
        public void Truncate_removes_the_rest_of_the_tape()
        {
            string path = Path.Combine(_folder, "f.aws");
            using AwsTapeImage image = AwsTapeImage.Create(path);
            image.AppendBlock(new byte[] { 1 });
            image.AppendBlock(new byte[] { 2, 2 });
            image.AppendTapeMark();
            image.Truncate(1);
            image.AppendBlock(new byte[] { 9, 9, 9 });
            Assert.That(image.BlockCount, Is.EqualTo(2));
            Assert.That(image.ReadBlock(1), Is.EqualTo(new byte[] { 9, 9, 9 }));
            Assert.That(image.BytesBefore(2), Is.EqualTo(4));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(6 + 1 + 6 + 3));
        }
    }
}
