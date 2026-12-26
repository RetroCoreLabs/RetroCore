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
    /// Pins how the file storage backend opens a fixed VHD: the guest sees only the disk bytes in front
    /// of the trailer and can never write over the trailer, a VHD that cannot be used is refused, and a
    /// raw image is shown whole as before. No file ever changes size.
    /// </summary>
    [TestFixture]
    public sealed class FileSystemStorageBackendVhdTests
    {
        private const long DiskBytes = 306L * 4 * 17 * 512;

        private string _folder = string.Empty;

        /// <summary>
        /// Creates an empty temporary folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreBackendVhd", Guid.NewGuid().ToString("N"));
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
        /// A fixed VHD's handle is the size of the disk, not of the file.
        /// </summary>
        [Test]
        public void FixedVhd_ShowsOnlyTheDiskBytes()
        {
            string path = Path.Combine(_folder, "c.vhd");
            FixedVhd.Create(path, 306, 4, 17);

            IStorageHandle handle = new FileSystemStorageBackend().Open(path, readOnly: false);
            try
            {
                Assert.That(handle.Size, Is.EqualTo(DiskBytes));
            }
            finally
            {
                ((IDisposable)handle).Dispose();
            }
        }

        /// <summary>
        /// The last disk sector can be written; the next one, where the trailer starts, cannot, and the
        /// trailer and the file size are unchanged afterwards.
        /// </summary>
        [Test]
        public void FixedVhd_TheTrailerCannotBeWritten()
        {
            string path = Path.Combine(_folder, "c.vhd");
            FixedVhd.Create(path, 306, 4, 17);
            byte[] trailerBefore = Tail(path);
            byte[] sector = new byte[512];
            sector[0] = 0xAA;

            IStorageHandle handle = new FileSystemStorageBackend().Open(path, readOnly: false);
            try
            {
                handle.WriteBlock(DiskBytes - 512, sector);
                Assert.Throws<ArgumentOutOfRangeException>(() => handle.WriteBlock(DiskBytes, sector));
            }
            finally
            {
                ((IDisposable)handle).Dispose();
            }

            Assert.That(new FileInfo(path).Length, Is.EqualTo(DiskBytes + 512));
            Assert.That(Tail(path), Is.EqualTo(trailerBefore));
            using FileStream fs = File.OpenRead(path);
            fs.Position = DiskBytes - 512;
            Assert.That(fs.ReadByte(), Is.EqualTo(0xAA), "the last disk sector was written");
        }

        /// <summary>
        /// A dynamic VHD is refused with the reason, not read as raw sectors.
        /// </summary>
        [Test]
        public void DynamicVhd_IsRefused()
        {
            string path = Path.Combine(_folder, "d.vhd");
            FixedVhd.Create(path, 306, 4, 17);
            byte[] f = Tail(path);
            BinaryPrimitives.WriteUInt32BigEndian(f.AsSpan(60), 3);
            uint sum = 0;
            for (int i = 0; i < f.Length; i++)
            {
                if (i < 64 || i >= 68) sum += f[i];
            }
            BinaryPrimitives.WriteUInt32BigEndian(f.AsSpan(64), ~sum);
            using (FileStream w = new FileStream(path, FileMode.Open, FileAccess.Write))
            {
                w.Position = w.Length - 512;
                w.Write(f, 0, f.Length);
            }

            IOException? ex = Assert.Throws<IOException>(() => new FileSystemStorageBackend().Open(path, readOnly: true));
            Assert.That(ex!.ToString(), Does.Contain("dynamic"));
        }

        /// <summary>
        /// A raw image (no trailer) is shown whole, as before.
        /// </summary>
        [Test]
        public void RawImage_IsShownWhole()
        {
            string path = Path.Combine(_folder, "c.img");
            File.WriteAllBytes(path, new byte[DiskBytes]);

            IStorageHandle handle = new FileSystemStorageBackend().Open(path, readOnly: true);
            try
            {
                Assert.That(handle.Size, Is.EqualTo(DiskBytes));
            }
            finally
            {
                ((IDisposable)handle).Dispose();
            }
        }

        private static byte[] Tail(string path)
        {
            using FileStream fs = File.OpenRead(path);
            byte[] b = new byte[512];
            fs.Position = fs.Length - 512;
            int done = 0;
            while (done < 512)
            {
                int n = fs.Read(b, done, 512 - done);
                if (n <= 0) break;
                done += n;
            }
            return b;
        }
    }
}
