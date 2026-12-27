//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    [TestFixture]
    [Category("Performance")]
    [Category("Telnet")]
    [Category("Phase2")]
    public class TelnetPhase2PerformanceTests
    {
        private const int TEST_PORT_V1 = 6680;
        private const int TEST_PORT_V2 = 6681;
        private const string TEST_HOST = "127.0.0.1";
        private string logFileName;

        [SetUp]
        public void SetUp()
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            logFileName = Path.Combine(Path.GetTempPath(), $"TelnetPhase2Perf_{timestamp}.log");
            LogToFile($"=== TELNET PHASE 2 PERFORMANCE COMPARISON ===");
            LogToFile($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
            LogToFile("");
        }

        [TearDown]
        public void TearDown()
        {
            LogToFile($"=== TEST COMPLETED ===");
            Console.WriteLine($"📄 Phase 2 Performance log: {logFileName}");
        }

        private void LogToFile(string message)
        {
            try
            {
                File.AppendAllText(logFileName, $"{message}\n");
                Console.WriteLine(message);
            }
            catch { /* Ignore logging errors */ }
        }

        [Test]
        [Category("Performance")]
        [Category("Comparison")]
        public async Task CompareThroughputPhase1VsPhase2()
        {
            LogToFile("🔥 THROUGHPUT COMPARISON: Phase 1 vs Phase 2");
            LogToFile("============================================");

            // Test Phase 1 (Original with immediate events)
            var phase1Results = await MeasurePhase1Throughput();

            await Task.Delay(1000); // Brief pause between tests

            // Test Phase 2 (Dedicated threads)
            var phase2Results = await MeasurePhase2Throughput();

            // Compare results
            LogToFile("");
            LogToFile("📊 THROUGHPUT COMPARISON RESULTS:");
            LogToFile("================================");
            LogToFile($"Phase 1 Throughput: {phase1Results.BytesPerSecond:F0} bytes/sec ({phase1Results.KBPerSecond:F1} KB/sec)");
            LogToFile($"Phase 2 Throughput: {phase2Results.BytesPerSecond:F0} bytes/sec ({phase2Results.KBPerSecond:F1} KB/sec)");

            double improvement = (phase2Results.BytesPerSecond / phase1Results.BytesPerSecond) * 100.0 - 100.0;
            LogToFile($"Improvement: {improvement:+F1}%");

            if (improvement > 10.0)
            {
                LogToFile("✅ SIGNIFICANT IMPROVEMENT: Phase 2 provides substantial throughput gains");
            }
            else if (improvement > 0.0)
            {
                LogToFile("✅ IMPROVEMENT: Phase 2 provides measurable throughput gains");
            }
            else
            {
                LogToFile("ℹ️  STABLE: Phase 2 maintains throughput with better architecture");
            }

            // Assertions
            Assert.Greater(phase2Results.BytesPerSecond, 1000, "Phase 2 should achieve at least 1KB/sec");
            Assert.GreaterOrEqual(phase2Results.BytesPerSecond, phase1Results.BytesPerSecond * 0.8,
                "Phase 2 should not significantly degrade throughput");
        }

        [Test]
        [Category("Performance")]
        [Category("Latency")]
        public async Task CompareLatencyPhase1VsPhase2()
        {
            LogToFile("⚡ LATENCY COMPARISON: Phase 1 vs Phase 2");
            LogToFile("=======================================");

            // Test Phase 1 latency
            var phase1Latency = await MeasurePhase1Latency();

            await Task.Delay(1000); // Brief pause between tests

            // Test Phase 2 latency
            var phase2Latency = await MeasurePhase2Latency();

            // Compare results
            LogToFile("");
            LogToFile("⚡ LATENCY COMPARISON RESULTS:");
            LogToFile("============================");
            LogToFile($"Phase 1 Average Latency: {phase1Latency.AverageMs:F3}ms");
            LogToFile($"Phase 2 Average Latency: {phase2Latency.AverageMs:F3}ms");

            double improvement = ((phase1Latency.AverageMs - phase2Latency.AverageMs) / phase1Latency.AverageMs) * 100.0;
            LogToFile($"Latency Reduction: {improvement:+F1}%");

            if (improvement > 20.0)
            {
                LogToFile("✅ MAJOR IMPROVEMENT: Phase 2 significantly reduces latency");
            }
            else if (improvement > 5.0)
            {
                LogToFile("✅ IMPROVEMENT: Phase 2 provides measurable latency reduction");
            }
            else
            {
                LogToFile("ℹ️  STABLE: Phase 2 maintains low latency with better architecture");
            }

            // Assertions
            Assert.Less(phase2Latency.AverageMs, 50.0, "Phase 2 should maintain sub-50ms latency");
            Assert.LessOrEqual(phase2Latency.AverageMs, phase1Latency.AverageMs * 1.2,
                "Phase 2 should not significantly increase latency");
        }

        [Test]
        [Category("Architecture")]
        public async Task TestConcurrentConnections()
        {
            LogToFile("🔀 CONCURRENT CONNECTIONS TEST: Phase 2");
            LogToFile("======================================");

            var server = new TelnetServerV2();

            // TelnetServerV2 serves ONE client: each new connection replaces the one before
            // (HandleNewConnection), and it never sends anything back. So the only data that can
            // arrive is what the last client sends to the server. This test used to check bytes
            // the clients received, which nothing ever sends, so it could never pass.
            var serverReceived = new System.Text.StringBuilder();
            var serverReceivedLock = new object();
            server.OnReceivedData += (data, length) =>
            {
                lock (serverReceivedLock)
                {
                    serverReceived.Append(Encoding.UTF8.GetString(data, 0, length));
                }
            };

            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT_V2), "Phase 2 server should start");

            await Task.Delay(100);

            // Create multiple concurrent clients
            const int numClients = 3;
            var clients = new List<TelnetClientV2>();
            var receiveCounts = new List<int>();

            try
            {
                // Initialize clients and counters
                for (int i = 0; i < numClients; i++)
                {
                    var client = new TelnetClientV2(TEST_HOST, TEST_PORT_V2);
                    int clientIndex = i;
                    receiveCounts.Add(0); // Initialize with 0

                    client.OnReceivedData += (data, length) =>
                    {
                        receiveCounts[clientIndex] += length; // Update the list directly
                    };

                    clients.Add(client);
                }

                // Connect all clients
                for (int i = 0; i < numClients; i++)
                {
                    Assert.IsTrue(await clients[i].TryConnectAsync(), $"Client {i} should connect");
                    await Task.Delay(200);
                }

                // Send data from each client concurrently
                var sendTasks = new List<Task>();
                const int messagesPerClient = 5;

                for (int clientId = 0; clientId < numClients; clientId++)
                {
                    int id = clientId;
                    sendTasks.Add(Task.Run(async () =>
                    {
                        for (int msg = 0; msg < messagesPerClient; msg++)
                        {
                            byte[] data = Encoding.UTF8.GetBytes($"Client{id:D2}Msg{msg:D2}:TestData");
                            await clients[id].SendDataAsync(data);
                            await Task.Delay(50);
                        }
                    }));
                }

                // Wait for all sends to complete
                await Task.WhenAll(sendTasks);

                // Wait until the last client's last message has reached the server (or give up
                // after 10 s), instead of sleeping a fixed time and hoping.
                string lastMessage = $"Client{numClients - 1:D2}Msg{messagesPerClient - 1:D2}:TestData";
                var waited = Stopwatch.StartNew();
                string received;
                while (true)
                {
                    lock (serverReceivedLock)
                    {
                        received = serverReceived.ToString();
                    }
                    if (received.Contains(lastMessage) || waited.ElapsedMilliseconds > 10_000)
                        break;
                    await Task.Delay(10);
                }

                LogToFile($"Concurrent connections test completed:");
                LogToFile($"  Clients: {numClients}");
                LogToFile($"  Messages per client: {messagesPerClient}");
                LogToFile($"  Total messages sent: {numClients * messagesPerClient}");

                LogToFile($"  Bytes the server received: {received.Length}");

                Assert.That(received, Does.Contain(lastMessage), "the server did not receive the connected client's data");
            }
            finally
            {
                // Cleanup
                foreach (var client in clients)
                {
                    client.Dispose();
                }
                server.StopListening();
            }
        }

        private async Task<ThroughputResult> MeasurePhase1Throughput()
        {
            LogToFile("📊 Testing Phase 1 (Immediate Events) Throughput...");

            var server = new TelnetServer();
            var client = new TelnetClient(TEST_HOST, TEST_PORT_V1);

            int totalBytesReceived = 0;
            int eventCount = 0;

            client.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
                eventCount++;
            };

            try
            {
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT_V1));
                await Task.Delay(100);
                Assert.IsTrue(client.TryConnect());
                await Task.Delay(100);
                server.ClockTick();
                await Task.Delay(200);

                // Test parameters
                const int packetSize = 1024;
                const int testDurationMs = 2000; // 2 seconds for faster testing
                byte[] testPacket = new byte[packetSize];
                for (int i = 0; i < packetSize; i++)
                {
                    testPacket[i] = (byte)(i % 256);
                }

                var stopwatch = Stopwatch.StartNew();
                int packetsSent = 0;

                while (stopwatch.ElapsedMilliseconds < testDurationMs)
                {
                    server.SendBytes(testPacket);
                    server.ClockTick();
                    packetsSent++;
                    client.Tick();
                    await Task.Delay(1);
                }

                stopwatch.Stop();

                // Final processing
                for (int i = 0; i < 20; i++)
                {
                    client.Tick();
                    await Task.Delay(5);
                }

                double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
                double bytesPerSecond = totalBytesReceived / elapsedSeconds;
                double kbPerSecond = bytesPerSecond / 1024.0;

                LogToFile($"Phase 1 Results: {totalBytesReceived:N0} bytes in {elapsedSeconds:F2}s = {bytesPerSecond:F0} bytes/sec");

                return new ThroughputResult
                {
                    BytesPerSecond = bytesPerSecond,
                    KBPerSecond = kbPerSecond,
                    EventCount = eventCount,
                    PacketsSent = packetsSent
                };
            }
            finally
            {
                client.HangupConnection();
                client.Dispose();
                server.StopServer();
            }
        }

        private async Task<ThroughputResult> MeasurePhase2Throughput()
        {
            LogToFile("🚀 Testing Phase 2 (Dedicated Threads) Throughput...");

            var server = new TelnetServerV2();
            var client = new TelnetClientV2(TEST_HOST, TEST_PORT_V2);

            int totalBytesReceived = 0;
            int eventCount = 0;

            client.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
                eventCount++;
            };

            try
            {
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT_V2));
                await Task.Delay(100);
                Assert.IsTrue(await client.TryConnectAsync());
                await Task.Delay(200);

                // Test parameters
                const int packetSize = 1024;
                const int testDurationMs = 2000; // 2 seconds for faster testing
                byte[] testPacket = new byte[packetSize];
                for (int i = 0; i < packetSize; i++)
                {
                    testPacket[i] = (byte)(i % 256);
                }

                var stopwatch = Stopwatch.StartNew();
                int packetsSent = 0;

                // Phase 2: No need for ClockTick() or Tick() - fully async
                while (stopwatch.ElapsedMilliseconds < testDurationMs)
                {
                    await server.SendBytesAsync(testPacket);
                    packetsSent++;
                    await Task.Delay(1);
                }

                stopwatch.Stop();

                // Allow processing time
                await Task.Delay(500);

                double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
                double bytesPerSecond = totalBytesReceived / elapsedSeconds;
                double kbPerSecond = bytesPerSecond / 1024.0;

                LogToFile($"Phase 2 Results: {totalBytesReceived:N0} bytes in {elapsedSeconds:F2}s = {bytesPerSecond:F0} bytes/sec");

                return new ThroughputResult
                {
                    BytesPerSecond = bytesPerSecond,
                    KBPerSecond = kbPerSecond,
                    EventCount = eventCount,
                    PacketsSent = packetsSent
                };
            }
            finally
            {
                client.Dispose();
                server.StopListening();
            }
        }

        private async Task<LatencyResult> MeasurePhase1Latency()
        {
            LogToFile("⚡ Testing Phase 1 Latency...");

            var server = new TelnetServer();
            var client = new TelnetClient(TEST_HOST, TEST_PORT_V1);

            var latencies = new List<double>();
            var sendTimes = new List<long>();
            var receiveTimes = new List<long>();

            server.OnReceivedData += (data, length) =>
            {
                // Echo back immediately
                server.SendBytes(data);
            };

            client.OnReceivedData += (data, length) =>
            {
                receiveTimes.Add(Stopwatch.GetTimestamp());
            };

            try
            {
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT_V1));
                await Task.Delay(100);
                Assert.IsTrue(client.TryConnect());
                await Task.Delay(100);
                server.ClockTick();
                await Task.Delay(200);

                // Measure round-trip latency
                const int numTests = 5;
                for (int test = 0; test < numTests; test++)
                {
                    byte[] testData = Encoding.UTF8.GetBytes($"LatencyTest{test:D2}");

                    long sendTime = Stopwatch.GetTimestamp();
                    sendTimes.Add(sendTime);

                    client.SendData(testData);
                    client.Tick();
                    server.ClockTick();

                    // Wait for response
                    await Task.Delay(100);
                    client.Tick();
                }

                // Calculate latencies
                int validTests = Math.Min(sendTimes.Count, receiveTimes.Count);
                for (int i = 0; i < validTests; i++)
                {
                    double latencyMs = (double)(receiveTimes[i] - sendTimes[i]) / Stopwatch.Frequency * 1000.0;
                    latencies.Add(latencyMs);
                }

                double averageMs = latencies.Count > 0 ? latencies.Average() : 0;
                LogToFile($"Phase 1 Latency: {averageMs:F3}ms average ({validTests}/{numTests} successful)");

                return new LatencyResult
                {
                    AverageMs = averageMs,
                    MinMs = latencies.Count > 0 ? latencies.Min() : 0,
                    MaxMs = latencies.Count > 0 ? latencies.Max() : 0,
                    SuccessfulTests = validTests
                };
            }
            finally
            {
                client.HangupConnection();
                client.Dispose();
                server.StopServer();
            }
        }

        private async Task<LatencyResult> MeasurePhase2Latency()
        {
            LogToFile("🚀 Testing Phase 2 Latency...");

            var server = new TelnetServerV2();
            var client = new TelnetClientV2(TEST_HOST, TEST_PORT_V2);

            var latencies = new List<double>();
            var sendTimes = new List<long>();
            var receiveTimes = new List<long>();

            server.OnReceivedData += async (data, length) =>
            {
                // Echo back immediately
                await server.SendBytesAsync(data);
            };

            client.OnReceivedData += (data, length) =>
            {
                receiveTimes.Add(Stopwatch.GetTimestamp());
            };

            try
            {
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT_V2));
                await Task.Delay(100);
                Assert.IsTrue(await client.TryConnectAsync());
                await Task.Delay(200);

                // Measure round-trip latency
                const int numTests = 5;
                for (int test = 0; test < numTests; test++)
                {
                    byte[] testData = Encoding.UTF8.GetBytes($"LatencyTest{test:D2}");

                    long sendTime = Stopwatch.GetTimestamp();
                    sendTimes.Add(sendTime);

                    await client.SendDataAsync(testData);

                    // Wait for response
                    await Task.Delay(100);
                }

                // Calculate latencies
                int validTests = Math.Min(sendTimes.Count, receiveTimes.Count);
                for (int i = 0; i < validTests; i++)
                {
                    double latencyMs = (double)(receiveTimes[i] - sendTimes[i]) / Stopwatch.Frequency * 1000.0;
                    latencies.Add(latencyMs);
                }

                double averageMs = latencies.Count > 0 ? latencies.Average() : 0;
                LogToFile($"Phase 2 Latency: {averageMs:F3}ms average ({validTests}/{numTests} successful)");

                return new LatencyResult
                {
                    AverageMs = averageMs,
                    MinMs = latencies.Count > 0 ? latencies.Min() : 0,
                    MaxMs = latencies.Count > 0 ? latencies.Max() : 0,
                    SuccessfulTests = validTests
                };
            }
            finally
            {
                client.Dispose();
                server.StopListening();
            }
        }

        private struct ThroughputResult
        {
            public double BytesPerSecond;
            public double KBPerSecond;
            public int EventCount;
            public int PacketsSent;
        }

        private struct LatencyResult
        {
            public double AverageMs;
            public double MinMs;
            public double MaxMs;
            public int SuccessfulTests;
        }
    }
}
