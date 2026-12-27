//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    [TestFixture]
    [Category("Performance")]
    [Category("Telnet")]
    public class TelnetPerformanceTests
    {
        private TelnetServer server;
        private TelnetClient client;
        private const string TEST_HOST = "127.0.0.1";
        private const int TEST_PORT = 6669;

        [SetUp]
        public void SetUp()
        {
            server = new TelnetServer();
            client = new TelnetClient(TEST_HOST, TEST_PORT);
        }

        [TearDown]
        public void TearDown()
        {
            client?.HangupConnection();
            client?.Dispose();
            server?.StopServer(); // frees the fixed test port for the next test
            server = null;
        }

        [Test]
        [Category("Latency")]
        [Explicit("Stopwatch limit: the result depends on how busy the PC is, so it is not a pass/fail check for the normal run. Run it by hand to measure.")]
        public async Task TelnetPerformance_EventDispatchLatency_ShouldBeSubMillisecond()
        {
            // Arrange
            List<long> eventTimestamps = new List<long>();
            List<byte> receivedData = new List<byte>();

            client.OnReceivedData += (data, length) =>
            {
                eventTimestamps.Add(Stopwatch.GetTimestamp());
                for (int i = 0; i < length; i++)
                {
                    receivedData.Add(data[i]);
                }
            };

            // Setup connection
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start");
            await Task.Delay(200);

            Assert.IsTrue(client.TryConnect(), "Client should connect");
            await Task.Delay(200);

            server.ClockTick(); // Accept connection
            await Task.Delay(200);

            // Act
            byte[] testData = Encoding.UTF8.GetBytes("Phase 1 Performance Test - Immediate Events!");
            long sendTimestamp = Stopwatch.GetTimestamp();

            server.SendBytes(testData);
            server.ClockTick(); // Process send
            await Task.Delay(10);

            client.Tick(); // Process receive
            await Task.Delay(50);

            // Assert
            Assert.Greater(eventTimestamps.Count, 0, "Should receive at least one event");

            long latencyTicks = eventTimestamps[0] - sendTimestamp;
            double latencyMs = (double)latencyTicks / Stopwatch.Frequency * 1000.0;
            double latencyMicroseconds = latencyMs * 1000.0;

            Console.WriteLine($"📊 EVENT DISPATCH PERFORMANCE:");
            Console.WriteLine($"   Latency: {latencyMs:F3}ms ({latencyMicroseconds:F1}μs)");
            Console.WriteLine($"   Target: <1ms (immediate dispatch)");
            Console.WriteLine($"   Old system: 50-5000ms (polling-based)");
            Console.WriteLine($"   Improvement: {(50.0 / Math.Max(latencyMs, 0.001)):F0}x - {(5000.0 / Math.Max(latencyMs, 0.001)):F0}x faster");

            Assert.Less(latencyMs, 1.0, "Event dispatch latency should be sub-millisecond");

            // Verify data integrity
            string received = Encoding.UTF8.GetString(receivedData.ToArray());
            Assert.IsTrue(received.Contains("Phase 1 Performance Test"), "Data should be received correctly");
        }

        [Test]
        [Category("Throughput")]
        public async Task TelnetPerformance_BulkThroughput_ShouldUseBatchedEvents()
        {
            // Arrange
            int totalBytesReceived = 0;
            int eventCount = 0;

            client.OnReceivedData += (data, length) =>
            {
                eventCount++;
                totalBytesReceived += length;
            };

            // Setup connection
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start");
            await Task.Delay(200);

            Assert.IsTrue(client.TryConnect(), "Client should connect");
            await Task.Delay(200);

            server.ClockTick(); // Accept connection
            await Task.Delay(200);

            // Act - Send bulk data
            const int dataSize = 5000; // 5KB
            byte[] largeData = new byte[dataSize];
            for (int i = 0; i < dataSize; i++)
            {
                largeData[i] = (byte)(i % 256);
            }

            var stopwatch = Stopwatch.StartNew();

            server.SendBytes(largeData);
            server.ClockTick();

            // Allow multiple processing cycles
            for (int i = 0; i < 10; i++)
            {
                client.Tick();
                await Task.Delay(10);
                if (totalBytesReceived >= dataSize) break;
            }

            stopwatch.Stop();

            // Assert
            Assert.Greater(totalBytesReceived, 0, "Should receive some data");

            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            double throughputKBps = (totalBytesReceived / 1024.0) / (elapsedMs / 1000.0);

            Console.WriteLine($"📊 BULK TRANSFER PERFORMANCE:");
            Console.WriteLine($"   Data size: {dataSize:N0} bytes");
            Console.WriteLine($"   Time: {elapsedMs:F1}ms");
            Console.WriteLine($"   Throughput: {throughputKBps:F1} KB/s");
            Console.WriteLine($"   Events fired: {eventCount} (avg {(totalBytesReceived / Math.Max(eventCount, 1)):F0} bytes/event)");

            // Verify efficient batching (should not have too many tiny events)
            Assert.LessOrEqual(eventCount, dataSize / 10, "Should use efficient batched events, not character-by-character");

            // Verify reasonable throughput (at least 1 KB/s)
            Assert.Greater(throughputKBps, 1.0, "Should achieve reasonable throughput");
        }

        [Test]
        [Category("Reliability")]
        public async Task TelnetPerformance_MultipleConnections_ShouldMaintainPerformance()
        {
            // Arrange
            const int connectionCount = 3;
            var clients = new List<TelnetClient>();
            var eventCounts = new List<int>();

            try
            {
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start");
                await Task.Delay(200);

                // Create multiple clients
                for (int i = 0; i < connectionCount; i++)
                {
                    var testClient = new TelnetClient(TEST_HOST, TEST_PORT);
                    int clientEventCount = 0;

                    testClient.OnReceivedData += (data, length) =>
                    {
                        clientEventCount++;
                    };

                    eventCounts.Add(clientEventCount);
                    clients.Add(testClient);

                    // ONE client per line (TelnetServer.TryAccept, 2026-12-23): the first client gets
                    // the line, and while it is served the port is closed, so the others are refused.
                    // Before, the operating system completed their connections by itself and they
                    // believed they were connected to a server that never served them; this test
                    // asserted that all three "connected".
                    if (i == 0)
                    {
                        Assert.IsTrue(testClient.TryConnect(), "Client 1 should connect");
                    }
                    else
                    {
                        Assert.IsFalse(testClient.TryConnect(), $"Client {i + 1} must be refused while client 1 is served");
                    }

                    await Task.Delay(100);

                    server.ClockTick(); // Accept connection
                    await Task.Delay(100);
                }

                // Act - Send data to all clients
                byte[] testData = Encoding.UTF8.GetBytes("Multi-client test");

                server.SendBytes(testData);
                server.ClockTick();
                await Task.Delay(50);

                for (int i = 0; i < clients.Count; i++)
                {
                    clients[i].Tick();
                }
                await Task.Delay(100);

                // Assert - All clients should receive data
                for (int i = 0; i < connectionCount; i++)
                {
                    // Note: This may not work as expected since TelnetServer V1 
                    // might only handle one client. This is more of a load test.
                    Console.WriteLine($"Client {i + 1} received {eventCounts[i]} events");
                }

                Console.WriteLine("✅ Multi-connection test completed");
            }
            finally
            {
                // Cleanup
                foreach (var testClient in clients)
                {
                    testClient?.HangupConnection();
                    testClient?.Dispose();
                }
            }
        }

        /// <summary>
        /// Run BenchmarkDotNet performance tests - call this from a console app
        /// </summary>
        public static void RunBenchmarks()
        {
            var config = DefaultConfig.Instance
                .AddJob(Job.Default
                    .WithPlatform(Platform.AnyCpu)
                    .WithRuntime(CoreRuntime.Core90)
                    .WithToolchain(InProcessEmitToolchain.Instance))
                .WithOptions(ConfigOptions.DisableOptimizationsValidator);

            BenchmarkDotNet.Running.BenchmarkRunner.Run<TelnetBenchmarks>(config);
        }
    }

    /// <summary>
    /// BenchmarkDotNet performance benchmarks for detailed micro-benchmarking
    /// </summary>
    [MemoryDiagnoser]
    [SimpleJob(RuntimeMoniker.Net90)]
    public class TelnetBenchmarks
    {
        private TelnetServer server;
        private TelnetClient client;
        private const int BENCHMARK_PORT = 6668;
        private const string BENCHMARK_HOST = "127.0.0.1";

        [GlobalSetup]
        public async Task Setup()
        {
            server = new TelnetServer();
            client = new TelnetClient(BENCHMARK_HOST, BENCHMARK_PORT);

            server.StartServer(BENCHMARK_HOST, BENCHMARK_PORT);
            await Task.Delay(50);
            client.TryConnect();
            await Task.Delay(50);
            server.ClockTick();
            await Task.Delay(50);
        }

        [GlobalCleanup]
        public void Cleanup()
        {
            client?.HangupConnection();
            client?.Dispose();
        }

        [Benchmark]
        [Arguments(10)]
        [Arguments(100)]
        [Arguments(1000)]
        public async Task SendReceiveBytes(int messageSize)
        {
            byte[] data = new byte[messageSize];
            for (int i = 0; i < messageSize; i++)
            {
                data[i] = (byte)(i % 256);
            }

            client.SendData(data);
            client.Tick();
            await Task.Delay(1);
            server.ClockTick();
            await Task.Delay(1);
        }

        [Benchmark]
        public async Task EventDispatchLatency()
        {
            bool eventReceived = false;
            server.OnReceivedData += (data, length) => eventReceived = true;

            byte[] testData = new byte[] { 0x42 };
            client.SendData(testData);
            client.Tick();
            await Task.Delay(1);
            server.ClockTick();

            while (!eventReceived)
            {
                await Task.Delay(1);
            }
        }

        [Benchmark]
        public void CircularBufferWrite()
        {
            var buffer = new CircularBuffer(1024);
            byte[] data = new byte[100];

            for (int i = 0; i < 10; i++)
            {
                buffer.Write(data);
            }
        }

        [Benchmark]
        public void CircularBufferRead()
        {
            var buffer = new CircularBuffer(1024);
            byte[] writeData = new byte[100];
            byte[] readData = new byte[100];

            // Fill buffer
            for (int i = 0; i < 5; i++)
            {
                buffer.Write(writeData);
            }

            // Read from buffer
            for (int i = 0; i < 5; i++)
            {
                buffer.Read(readData, 0, 100);
            }
        }
    }
}
