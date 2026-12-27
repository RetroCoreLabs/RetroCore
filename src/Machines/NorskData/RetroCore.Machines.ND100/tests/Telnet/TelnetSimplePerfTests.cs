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
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class TelnetSimplePerfTests
    {
        private const int TEST_PORT = 6671;
        private const string TEST_HOST = "127.0.0.1";
        private string logFileName;

        [SetUp]
        public void SetUp()
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            logFileName = Path.Combine(Path.GetTempPath(), $"TelnetSimplePerf_{timestamp}.log");
            LogToFile($"=== TELNET SIMPLE PERFORMANCE TEST ===");
            LogToFile($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
            LogToFile("");
        }

        [TearDown]
        public void TearDown()
        {
            LogToFile($"=== TEST COMPLETED ===");
            Console.WriteLine($"📄 Performance log: {logFileName}");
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
        [Category("Telnet")]
        public async Task LogThroughputBytesPerSecond()
        {
            LogToFile("📊 THROUGHPUT TEST: Bytes Per Second");
            LogToFile("===================================");

            var server = new TelnetServer();
            var client = new TelnetClient(TEST_HOST, TEST_PORT);

            int totalBytesReceived = 0;
            int eventCount = 0;

            client.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
                eventCount++;
            };

            // Setup connection
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT));
            await Task.Delay(100);
            Assert.IsTrue(client.TryConnect());
            await Task.Delay(100);
            server.ClockTick();
            await Task.Delay(200);

            // Test data - 1KB packets for good throughput measurement
            const int packetSize = 1024;
            const int testDurationMs = 5000; // 5 seconds
            byte[] testPacket = new byte[packetSize];
            for (int i = 0; i < packetSize; i++)
            {
                testPacket[i] = (byte)(i % 256);
            }

            LogToFile($"Test duration: {testDurationMs}ms");
            LogToFile($"Packet size: {packetSize} bytes");
            LogToFile("");

            var stopwatch = Stopwatch.StartNew();
            int packetsSent = 0;

            // Send data continuously
            while (stopwatch.ElapsedMilliseconds < testDurationMs)
            {
                server.SendBytes(testPacket);
                server.ClockTick();
                packetsSent++;

                client.Tick();
                await Task.Delay(1);
            }

            stopwatch.Stop();

            // Final receive processing
            for (int i = 0; i < 50; i++)
            {
                client.Tick();
                await Task.Delay(5);
            }

            // Calculate results
            double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
            double bytesPerSecond = totalBytesReceived / elapsedSeconds;
            double kbPerSecond = bytesPerSecond / 1024.0;
            double mbPerSecond = kbPerSecond / 1024.0;

            LogToFile($"THROUGHPUT RESULTS:");
            LogToFile($"Actual duration: {elapsedSeconds:F2} seconds");
            LogToFile($"Packets sent: {packetsSent:N0}");
            LogToFile($"Events received: {eventCount:N0}");
            LogToFile($"Total bytes received: {totalBytesReceived:N0}");
            LogToFile($"Throughput: {bytesPerSecond:F0} bytes/sec");
            LogToFile($"Throughput: {kbPerSecond:F1} KB/sec");
            LogToFile($"Throughput: {mbPerSecond:F2} MB/sec");
            LogToFile($"Packet rate: {(eventCount / elapsedSeconds):F1} packets/sec");
            LogToFile($"Average packet size: {(totalBytesReceived / Math.Max(eventCount, 1)):F0} bytes/event");

            // Cleanup
            client.HangupConnection();
            client.Dispose();

            LogToFile("");
        }

        [Test]
        [Category("Performance")]
        [Category("Telnet")]
        public async Task LogRoundTripLatency20BytePackets()
        {
            LogToFile("🏓 ROUND-TRIP LATENCY TEST: 20-byte packets");
            LogToFile("==========================================");

            var server = new TelnetServer();
            var client = new TelnetClient(TEST_HOST, TEST_PORT);

            var clientSendTimes = new List<long>();
            var serverReceiveTimes = new List<long>();
            var serverSendTimes = new List<long>();
            var clientReceiveTimes = new List<long>();

            // Server auto-responds with "OK:" + original data
            server.OnReceivedData += (data, length) =>
            {
                serverReceiveTimes.Add(Stopwatch.GetTimestamp());

                // Immediate response
                Task.Run(async () =>
                {
                    await Task.Delay(1); // Minimal processing delay
                    serverSendTimes.Add(Stopwatch.GetTimestamp());

                    byte[] response = Encoding.UTF8.GetBytes("OK:");
                    byte[] fullResponse = new byte[response.Length + length];
                    Array.Copy(response, 0, fullResponse, 0, response.Length);
                    Array.Copy(data, 0, fullResponse, response.Length, length);

                    server.SendBytes(fullResponse);
                    server.ClockTick();
                });
            };

            client.OnReceivedData += (data, length) =>
            {
                clientReceiveTimes.Add(Stopwatch.GetTimestamp());
            };

            // Setup connection
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT));
            await Task.Delay(100);
            Assert.IsTrue(client.TryConnect());
            await Task.Delay(100);
            server.ClockTick();
            await Task.Delay(200);

            LogToFile("Test#\tSend_Time\t\tOne_Way_Latency(ms)\tRound_Trip_Latency(ms)");
            LogToFile("=======================================================================");

            // Test 20-byte packets multiple times
            const int numTests = 10;
            const int packetSize = 20;

            for (int test = 1; test <= numTests; test++)
            {
                // Create 20-byte test packet
                byte[] testPacket = Encoding.UTF8.GetBytes($"Test{test:D2}:0123456789ABC"); // Exactly 20 bytes

                int initialServerReceives = serverReceiveTimes.Count;
                int initialClientReceives = clientReceiveTimes.Count;

                // Send packet
                long sendTime = Stopwatch.GetTimestamp();
                clientSendTimes.Add(sendTime);

                client.SendData(testPacket);
                client.Tick();

                // Wait for round-trip completion
                var timeout = Stopwatch.StartNew();
                while ((serverReceiveTimes.Count <= initialServerReceives ||
                        clientReceiveTimes.Count <= initialClientReceives) &&
                       timeout.ElapsedMilliseconds < 1000)
                {
                    server.ClockTick();
                    client.Tick();
                    await Task.Delay(1);
                }

                // Calculate latencies
                if (serverReceiveTimes.Count > initialServerReceives &&
                    clientReceiveTimes.Count > initialClientReceives)
                {
                    long serverReceiveTime = serverReceiveTimes[serverReceiveTimes.Count - 1];
                    long clientReceiveTime = clientReceiveTimes[clientReceiveTimes.Count - 1];

                    double oneWayMs = (double)(serverReceiveTime - sendTime) / Stopwatch.Frequency * 1000.0;
                    double roundTripMs = (double)(clientReceiveTime - sendTime) / Stopwatch.Frequency * 1000.0;

                    string sendTimeStr = DateTime.Now.ToString("HH:mm:ss.fff");
                    LogToFile($"{test}\t{sendTimeStr}\t\t{oneWayMs:F3}\t\t\t{roundTripMs:F3}");
                }
                else
                {
                    LogToFile($"{test}\t{DateTime.Now:HH:mm:ss.fff}\t\tTIMEOUT\t\t\tTIMEOUT");
                }

                // Brief pause between tests
                await Task.Delay(100);
            }

            // Summary statistics
            LogToFile("");
            LogToFile("LATENCY SUMMARY:");

            if (clientSendTimes.Count > 0 && clientReceiveTimes.Count > 0)
            {
                var roundTripLatencies = new List<double>();
                var oneWayLatencies = new List<double>();

                int completedRoundTrips = Math.Min(Math.Min(clientSendTimes.Count, clientReceiveTimes.Count), serverReceiveTimes.Count);

                for (int i = 0; i < completedRoundTrips; i++)
                {
                    double roundTripMs = (double)(clientReceiveTimes[i] - clientSendTimes[i]) / Stopwatch.Frequency * 1000.0;
                    double oneWayMs = (double)(serverReceiveTimes[i] - clientSendTimes[i]) / Stopwatch.Frequency * 1000.0;

                    roundTripLatencies.Add(roundTripMs);
                    oneWayLatencies.Add(oneWayMs);
                }

                if (roundTripLatencies.Count > 0)
                {
                    double avgRoundTrip = roundTripLatencies.Count > 0 ? roundTripLatencies.Sum() / roundTripLatencies.Count : 0;
                    double minRoundTrip = roundTripLatencies.Count > 0 ? roundTripLatencies.Min() : 0;
                    double maxRoundTrip = roundTripLatencies.Count > 0 ? roundTripLatencies.Max() : 0;

                    LogToFile($"Round-trip (20-byte packets):");
                    LogToFile($"  Average: {avgRoundTrip:F3}ms");
                    LogToFile($"  Minimum: {minRoundTrip:F3}ms");
                    LogToFile($"  Maximum: {maxRoundTrip:F3}ms");
                }

                if (oneWayLatencies.Count > 0)
                {
                    double avgOneWay = oneWayLatencies.Count > 0 ? oneWayLatencies.Sum() / oneWayLatencies.Count : 0;
                    double minOneWay = oneWayLatencies.Count > 0 ? oneWayLatencies.Min() : 0;
                    double maxOneWay = oneWayLatencies.Count > 0 ? oneWayLatencies.Max() : 0;

                    LogToFile($"One-way (20-byte packets):");
                    LogToFile($"  Average: {avgOneWay:F3}ms");
                    LogToFile($"  Minimum: {minOneWay:F3}ms");
                    LogToFile($"  Maximum: {maxOneWay:F3}ms");
                }

                LogToFile($"Completed tests: {completedRoundTrips}/{numTests}");
                double successRate = (double)completedRoundTrips / numTests * 100.0;
                LogToFile($"Success rate: {successRate:F1}%");
            }

            // Cleanup
            client.HangupConnection();
            client.Dispose();

            LogToFile("");
        }
    }
}
