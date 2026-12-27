//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    /// <summary>
    /// What a TCP line built from TelnetServerV2 / TelnetClientV2 (both on NetworkIOThread) must do
    /// whatever the load: hand the bytes on in the order they were sent, and do no work while
    /// nothing is sent.
    /// </summary>
    [TestFixture]
    [Category("Telnet")]
    [NonParallelizable]
    public class TelnetV2LineBehaviourTests
    {
        private const string TEST_HOST = "127.0.0.1";
        private const int TEST_PORT = 6691;

        private static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs)
        {
            var waited = Stopwatch.StartNew();
            while (!condition())
            {
                if (waited.ElapsedMilliseconds > timeoutMs) return false;
                await Task.Delay(5);
            }
            return true;
        }

        /// <summary>
        /// A TCP connection is a byte stream: what the client sends must reach the server's
        /// listener in the same order. 4000 two-byte numbers are sent one by one and must come
        /// out as 0, 1, 2, ... 3999.
        /// </summary>
        [Test]
        public async Task BytesArriveInTheOrderTheyWereSent()
        {
            const int count = 4000;

            var server = new TelnetServerV2();
            var client = new TelnetClientV2(TEST_HOST, TEST_PORT);

            byte[] received = new byte[count * 2];
            int receivedLength = 0;
            object receivedLock = new object();

            server.OnReceivedData += (data, length) =>
            {
                lock (receivedLock)
                {
                    int room = received.Length - receivedLength;
                    int take = length < room ? length : room;
                    Array.Copy(data, 0, received, receivedLength, take);
                    receivedLength += take;
                }
            };

            try
            {
                Assert.That(server.StartServer(TEST_HOST, TEST_PORT), Is.True, "server should start");
                Assert.That(await client.TryConnectAsync(), Is.True, "client should connect");
                Assert.That(await WaitUntil(() => server.HasClient, 5000), Is.True, "server should have the client");

                for (int i = 0; i < count; i++)
                {
                    byte[] number = new byte[] { (byte)(i >> 8), (byte)i };
                    Assert.That(await client.SendBytesAsync(number), Is.True, $"send {i}");

                    // A short break now and then, so the bytes arrive in many separate pieces.
                    if ((i & 63) == 0) await Task.Delay(1);
                }

                bool all = await WaitUntil(() => { lock (receivedLock) { return receivedLength == received.Length; } }, 10_000);
                Assert.That(all, Is.True, $"the server got {receivedLength} of {received.Length} bytes");

                for (int i = 0; i < count; i++)
                {
                    int value = (received[i * 2] << 8) | received[i * 2 + 1];
                    if (value != i)
                    {
                        Assert.Fail($"number {i} arrived as {value}: the bytes are out of order");
                    }
                }
            }
            finally
            {
                client.Dispose();
                server.Dispose();
            }
        }

        /// <summary>
        /// An open connection on which nothing is sent must not use the processor. The threads of
        /// the two ends are named "NetworkIO-HighPerf"; their processor time over one idle second
        /// is read from the operating system.
        /// </summary>
        [Test]
        public async Task IdleConnection_UsesNoProcessorTime()
        {
            var server = new TelnetServerV2();
            var client = new TelnetClientV2(TEST_HOST, TEST_PORT + 1);

            try
            {
                Assert.That(server.StartServer(TEST_HOST, TEST_PORT + 1), Is.True, "server should start");
                Assert.That(await client.TryConnectAsync(), Is.True, "client should connect");
                Assert.That(await WaitUntil(() => server.HasClient, 5000), Is.True, "server should have the client");

                await Task.Delay(200); // let the connection work settle

                TimeSpan before = Process.GetCurrentProcess().TotalProcessorTime;
                await Task.Delay(1000);
                TimeSpan used = Process.GetCurrentProcess().TotalProcessorTime - before;

                Console.WriteLine($"Processor time used by the whole test process in one idle second: {used.TotalMilliseconds:F0} ms");

                Assert.That(used.TotalMilliseconds, Is.LessThan(500),
                    "an idle connection used processor time (a second of one processor is 1000 ms)");
            }
            finally
            {
                client.Dispose();
                server.Dispose();
            }
        }
    }
}
