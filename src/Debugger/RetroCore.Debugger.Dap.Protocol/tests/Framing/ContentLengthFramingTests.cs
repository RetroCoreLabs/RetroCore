//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Debugger.Dap.Protocol.Framing;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Framing
{
    /// <summary>
    /// Validates the Content-Length message framer against the LSP/DAP spec —
    /// single message, multiple concatenated messages, partial reads, malformed
    /// headers, zero-length body, and UTF-8 multi-byte payload.
    /// </summary>
    [TestFixture]
    public class ContentLengthFramingTests
    {
        [Test]
        public void Write_Then_Read_RoundTripsExactBytes()
        {
            byte[] body = Encoding.UTF8.GetBytes("{\"hello\":\"world\"}");
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, body);
            ms.Position = 0;
            byte[] readBack = ContentLengthReader.Read(ms);
            Assert.That(readBack, Is.EqualTo(body));
        }

        [Test]
        public void Read_ParsesTwoConcatenatedMessages()
        {
            byte[] m1 = Encoding.UTF8.GetBytes("{\"seq\":1}");
            byte[] m2 = Encoding.UTF8.GetBytes("{\"seq\":2,\"x\":true}");

            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, m1);
            ContentLengthWriter.Write(ms, m2);
            ms.Position = 0;

            byte[] got1 = ContentLengthReader.Read(ms);
            byte[] got2 = ContentLengthReader.Read(ms);

            Assert.That(got1, Is.EqualTo(m1));
            Assert.That(got2, Is.EqualTo(m2));
        }

        [Test]
        public void Read_SplitAcrossBufferBoundaries_StillWorks()
        {
            // Simulate a stream that returns one byte per Read() call — proves the
            // reader correctly loops until it has Content-Length bytes.
            byte[] body = Encoding.UTF8.GetBytes("{\"seq\":42,\"type\":\"request\",\"command\":\"pause\"}");
            byte[] framed = FrameOne(body);

            using MemoryStream backing = new MemoryStream(framed);
            OneByteStream stream = new OneByteStream(backing);

            byte[] readBack = ContentLengthReader.Read(stream);
            Assert.That(readBack, Is.EqualTo(body));
        }

        [Test]
        public void Read_ZeroLengthBody_ReturnsEmptyArray()
        {
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, Array.Empty<byte>());
            ms.Position = 0;
            byte[] readBack = ContentLengthReader.Read(ms);
            Assert.That(readBack.Length, Is.EqualTo(0));
        }

        [Test]
        public void Read_Utf8MultibyteBody_RoundTrips()
        {
            byte[] body = Encoding.UTF8.GetBytes("{\"ø\":\"Ëßå ñ 💥 ñ\"}");
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, body);
            ms.Position = 0;
            byte[] readBack = ContentLengthReader.Read(ms);
            Assert.That(readBack, Is.EqualTo(body));
        }

        [Test]
        public void Read_MalformedHeaderMissingColon_Throws()
        {
            byte[] bogus = Encoding.ASCII.GetBytes("BadHeaderWithoutColon\r\n\r\n");
            using MemoryStream ms = new MemoryStream(bogus);
            Assert.That(() => ContentLengthReader.Read(ms), Throws.InstanceOf<IOException>());
        }

        [Test]
        public void Read_MalformedContentLength_Throws()
        {
            byte[] bogus = Encoding.ASCII.GetBytes("Content-Length: notanumber\r\n\r\n");
            using MemoryStream ms = new MemoryStream(bogus);
            Assert.That(() => ContentLengthReader.Read(ms), Throws.InstanceOf<IOException>());
        }

        [Test]
        public void Read_MissingContentLength_Throws()
        {
            byte[] bogus = Encoding.ASCII.GetBytes("Other-Header: value\r\n\r\n");
            using MemoryStream ms = new MemoryStream(bogus);
            Assert.That(() => ContentLengthReader.Read(ms), Throws.InstanceOf<IOException>());
        }

        [Test]
        public void Read_BodyShorterThanHeaderClaims_Throws()
        {
            byte[] framed = Encoding.ASCII.GetBytes("Content-Length: 100\r\n\r\nshort");
            using MemoryStream ms = new MemoryStream(framed);
            Assert.That(() => ContentLengthReader.Read(ms), Throws.InstanceOf<IOException>());
        }

        private static byte[] FrameOne(byte[] body)
        {
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, body);
            return ms.ToArray();
        }

        /// <summary>
        /// Wrapper that returns at most one byte per <see cref="Read(byte[], int, int)"/>
        /// call — simulates an adversarial stream split across reads.
        /// </summary>
        private sealed class OneByteStream : Stream
        {
            private readonly Stream _inner;
            public OneByteStream(Stream inner) { _inner = inner; }
            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (count <= 0) return 0;
                return _inner.Read(buffer, offset, 1);
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
