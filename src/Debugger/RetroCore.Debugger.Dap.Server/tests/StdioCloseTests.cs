//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server.Transport;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// Closing the stdio transports of both sides.
    /// </summary>
    [TestFixture]
    public class StdioCloseTests
    {
        /// <summary>
        /// The other side neither writes nor closes: closing a transport must not wait for it.
        /// </summary>
        [Test]
        public void Close_WithASilentPeer_DoesNotWait([Values] bool server)
        {
            SilentInput input = new SilentInput();
            using MemoryStream output = new MemoryStream();
            Thread closing;
            if (server)
            {
                StdioServerTransport transport = new StdioServerTransport(input, output);
                transport.Start((request, writer) => { });
                closing = new Thread(transport.Dispose);
            }
            else
            {
                StdioTransport transport = new StdioTransport(input, output);
                transport.Open();
                closing = new Thread(transport.Dispose);
            }
            closing.IsBackground = true;
            Assert.That(input.ReadStarted.Wait(5000), Is.True, "the transport reads");
            closing.Start();
            bool closed = closing.Join(5000);
            input.PeerCloses.Set();
            Assert.That(closed, Is.True, "Dispose waited for the other side");
        }

        // An input whose other side stays silent. Close waits for a read under way, as closing a
        // pipe does on Linux.
        private sealed class SilentInput : Stream
        {
            public readonly ManualResetEventSlim ReadStarted = new ManualResetEventSlim();
            public readonly ManualResetEventSlim PeerCloses = new ManualResetEventSlim();

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                ReadStarted.Set();
                PeerCloses.Wait();
                return 0;
            }

            public override void Close() => PeerCloses.Wait();

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
