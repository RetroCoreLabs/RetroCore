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

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// <see cref="StreamBytes"/> gives a machine the whole image, whatever kind of stream it comes in.
    /// </summary>
    [TestFixture]
    public class StreamBytesTests
    {
        private static readonly byte[] s_image = { 1, 2, 3, 4, 5, 6, 7 };

        /// <summary>A stream in memory that has been read before still gives all of it, and is not closed.</summary>
        [Test]
        public void AMemoryStreamReadBefore_GivesAllOfIt()
        {
            using MemoryStream stream = new MemoryStream(s_image);
            stream.Position = 5;
            byte[] read = StreamBytes.ReadWhole(stream);
            Assert.That(read, Is.EqualTo(s_image));
            Assert.That(read, Is.Not.SameAs(s_image));
            Assert.That(stream.CanRead, Is.True);
        }

        /// <summary>Another stream that can seek is read from its start too.</summary>
        [Test]
        public void ASeekableStreamReadBefore_GivesAllOfIt()
        {
            using BufferedStream stream = new BufferedStream(new MemoryStream(s_image));
            stream.Position = 5;
            Assert.That(StreamBytes.ReadWhole(stream), Is.EqualTo(s_image));
            Assert.That(stream.CanRead, Is.True);
        }

        /// <summary>A stream that cannot seek, such as one being unpacked, is read to its end.</summary>
        [Test]
        public void AStreamThatCannotSeek_IsReadToItsEnd()
        {
            using MemoryStream packed = new MemoryStream();
            using (GZipStream pack = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            {
                pack.Write(s_image, 0, s_image.Length);
            }
            packed.Position = 0;
            using GZipStream unpack = new GZipStream(packed, CompressionMode.Decompress);
            Assert.That(StreamBytes.ReadWhole(unpack), Is.EqualTo(s_image));
        }

        /// <summary>No stream is a mistake of the caller, not an empty image.</summary>
        [Test]
        public void NoStream_IsRefused()
        {
            Assert.Throws<ArgumentNullException>(() => StreamBytes.ReadWhole(null!));
        }
    }
}
