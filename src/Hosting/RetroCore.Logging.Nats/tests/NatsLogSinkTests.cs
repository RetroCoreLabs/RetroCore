//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Common;
using NATS.Client.Core;
using NATS.Net;
using NUnit.Framework;

namespace RetroCore.Logging.Nats.Tests
{
    /// <summary>
    /// The NATS log sink queues lines, publishes them in order from its own thread, and drops and
    /// counts lines instead of making the logging thread wait.
    /// </summary>
    [TestFixture]
    public class NatsLogSinkTests
    {
        [Test]
        public void LinesArePublishedInOrderOnTheSubject()
        {
            FakePublisher fake = new FakePublisher();
            using (NatsLogSink sink = new NatsLogSink(fake, "nats://fake", "EMU", 16, 10))
            {
                sink.WriteLine(Logger.LogLevel.Information, "one");
                sink.WriteLine(Logger.LogLevel.Warning, "two");
                sink.WriteLine(Logger.LogLevel.Error, "three");
            }

            Assert.That(fake.Lines, Is.EqualTo(new[] { "EMU|one", "EMU|two", "EMU|three" }),
                "Dispose must send what is queued, in the order it was logged.");
        }

        [Test]
        public void AFullQueueDropsTheOldestLineAndCountsIt()
        {
            FakePublisher fake = new FakePublisher();
            fake.Gate.Reset();   // the "server" holds the first publish, so the queue fills

            NatsLogSink sink = new NatsLogSink(fake, "nats://fake", "EMU", 2, 10);
            sink.WriteLine(Logger.LogLevel.Information, "first");
            Assert.That(fake.Entered.Wait(5000), Is.True, "The sender never took the first line.");

            // "first" is in the publisher; the queue holds 2, so the third queued line pushes out
            // the oldest queued one.
            sink.WriteLine(Logger.LogLevel.Information, "a");
            sink.WriteLine(Logger.LogLevel.Information, "b");
            sink.WriteLine(Logger.LogLevel.Information, "c");

            Assert.That(sink.Dropped, Is.EqualTo(1));

            fake.Gate.Set();
            sink.Dispose();

            Assert.That(fake.Lines, Is.EqualTo(new[] { "EMU|first", "EMU|b", "EMU|c" }));
            Assert.That(sink.Sent, Is.EqualTo(3));
        }

        [Test]
        public void WriteLineDoesNotWaitForASlowServer()
        {
            FakePublisher fake = new FakePublisher();
            fake.Gate.Reset();

            NatsLogSink sink = new NatsLogSink(fake, "nats://fake", "EMU", 4, 10);
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < 1000; i++)
            {
                sink.WriteLine(Logger.LogLevel.Opcodes, "line " + i);
            }
            watch.Stop();

            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(2000),
                "Logging must not wait for the server; the publisher was blocked the whole time.");
            Assert.That(sink.Dropped, Is.GreaterThanOrEqualTo(1000 - 4 - 1));

            fake.Gate.Set();
            sink.Dispose();
        }

        [Test]
        public void NoServer_LinesAreDroppedAndTheErrorIsReported()
        {
            FakePublisher fake = new FakePublisher { FailConnect = true };
            NatsLogSink sink = new NatsLogSink(fake, "nats://nowhere", "EMU", 16, 10);
            sink.WriteLine(Logger.LogLevel.Error, "lost");

            SpinWait.SpinUntil(() => sink.Dropped == 1, 5000);
            Assert.That(sink.Dropped, Is.EqualTo(1));
            Assert.That(sink.IsConnected, Is.False);
            Assert.That(sink.LastError, Does.Contain("nats://nowhere"));

            sink.Dispose();
            Assert.That(fake.Lines, Is.Empty);
        }

        [Test]
        public void APublishFailureReconnectsAndCarriesOn()
        {
            FakePublisher fake = new FakePublisher { FailPublishOnce = true };
            using (NatsLogSink sink = new NatsLogSink(fake, "nats://fake", "EMU", 16, 10))
            {
                sink.WriteLine(Logger.LogLevel.Information, "broken");
                SpinWait.SpinUntil(() => sink.Dropped == 1, 5000);
                sink.WriteLine(Logger.LogLevel.Information, "after");
            }

            Assert.That(fake.Lines, Is.EqualTo(new[] { "EMU|after" }));
            Assert.That(fake.Connects, Is.EqualTo(2), "A failed publish must drop the connection and connect again.");
        }

        [Test]
        public void TheLoggerSendsToTheSinkOnlyWhileTheNatsDestinationIsOn()
        {
            FakePublisher fake = new FakePublisher();
            Logger.LogDestination savedDst = Logger.GetDestination();
            Logger.LogLevel savedLevel = Logger.GetLogLevel();
            NatsLogSink sink = new NatsLogSink(fake, "nats://fake", "EMU", 16, 10);
            try
            {
                Logger.SetNatsSink(sink);
                Logger.SetLogLevel(Logger.LogLevel.Information);

                Logger.SetDestination(Logger.LogDestination.Disabled);
                Logger.Log("not sent", Logger.LogLevel.Warning);

                Logger.SetDestination(Logger.LogDestination.Nats | Logger.LogDestination.Event);
                Logger.Log("sent", Logger.LogLevel.Warning);
            }
            finally
            {
                Logger.SetDestination(savedDst);
                Logger.SetLogLevel(savedLevel);
                sink.Dispose();
            }

            Assert.That(fake.Lines, Has.Count.EqualTo(1));
            Assert.That(fake.Lines[0], Does.StartWith("EMU|Warning; ").And.EndWith("sent"),
                "The line keeps the legacy shape: level, semicolon, time-stamped message.");
            Assert.That(Logger.GetNatsSink(), Is.Null, "Dispose must take the sink out of the logger.");
        }

        /// <summary>
        /// Starts the nats-server program on a free port and checks a logged line arrives there.
        /// </summary>
        [Test]
        [Explicit("Needs the nats-server program on PATH.")]
        public void ARealServerReceivesTheLine()
        {
            int port = FreePort();
            using Process server = Process.Start(new ProcessStartInfo("nats-server", "-a 127.0.0.1 -p " + port)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            })!;
            try
            {
                string url = "nats://127.0.0.1:" + port;
                NatsClient reader = WaitForServer(url);
                INatsSub<byte[]> sub = reader.Connection.SubscribeCoreAsync<byte[]>("EMU.TEST").AsTask().GetAwaiter().GetResult();
                reader.PingAsync().AsTask().GetAwaiter().GetResult();

                using (NatsLogSink sink = new NatsLogSink(url, "EMU.TEST"))
                {
                    sink.WriteLine(Logger.LogLevel.Information, "hello nats");
                }

                using CancellationTokenSource timeout = new CancellationTokenSource(5000);
                NatsMsg<byte[]> msg = sub.Msgs.ReadAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
                Assert.That(Encoding.UTF8.GetString(msg.Data!), Is.EqualTo("hello nats"));

                sub.DisposeAsync().AsTask().GetAwaiter().GetResult();
                reader.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            finally
            {
                server.Kill(true);
                server.WaitForExit(5000);
            }
        }

        private static NatsClient WaitForServer(string url)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (true)
            {
                NatsClient client = new NatsClient(url);
                try
                {
                    client.ConnectAsync().AsTask().GetAwaiter().GetResult();
                    return client;
                }
                catch (Exception) when (watch.ElapsedMilliseconds < 10000)
                {
                    client.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    SpinWait.SpinUntil(() => false, 100);
                }
            }
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>
        /// A publisher with no server: records lines and can hold, or fail, on request.
        /// </summary>
        private sealed class FakePublisher : INatsLinePublisher
        {
            private readonly object _lock = new object();
            private readonly List<string> _lines = new List<string>();

            public ManualResetEventSlim Gate { get; } = new ManualResetEventSlim(true);

            public ManualResetEventSlim Entered { get; } = new ManualResetEventSlim(false);

            public bool FailConnect { get; set; }

            public bool FailPublishOnce { get; set; }

            public int Connects { get; private set; }

            public List<string> Lines
            {
                get { lock (_lock) { return new List<string>(_lines); } }
            }

            public void Connect()
            {
                if (FailConnect) throw new InvalidOperationException("no server");
                Connects++;
            }

            public void Publish(string subject, byte[] payload)
            {
                Entered.Set();
                Gate.Wait();
                if (FailPublishOnce)
                {
                    FailPublishOnce = false;
                    throw new InvalidOperationException("connection lost");
                }
                lock (_lock) { _lines.Add(subject + "|" + Encoding.UTF8.GetString(payload)); }
            }

            public void Disconnect()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
