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

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    public class SimpleTelnetRunner
    {
        private const int TEST_PORT = 6670;
        private const string TEST_HOST = "127.0.0.1";

        public static async Task Main(string[] args)
        {
            Console.WriteLine("🚀 TELNET PERFORMANCE MEASUREMENT");
            Console.WriteLine("=================================");
            Console.WriteLine();

            string logFile = Path.Combine(Path.GetTempPath(), $"SimpleTelnetPerf_{DateTime.Now:yyyyMMdd_HHmmss}.log");

            try
            {
                await RunThroughputTest(logFile);
                Console.WriteLine();
                await RunLatencyTest(logFile);

                Console.WriteLine();
                Console.WriteLine($"📄 Complete performance log saved to:");
                Console.WriteLine($"    {logFile}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }

            Console.WriteLine("\nPress any key to exit...");
            Console.ReadKey();
        }

        private static void LogToFile(string logFile, string message)
        {
            try
            {
                File.AppendAllText(logFile, $"{message}\n");
                Console.WriteLine(message);
            }
            catch { /* Ignore logging errors */ }
        }

        public static async Task RunThroughputTest(string logFile)
        {
            LogToFile(logFile, "📊 THROUGHPUT TEST: Bytes Per Second");
            LogToFile(logFile, "===================================");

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
            if (!server.StartServer(TEST_HOST, TEST_PORT))
            {
                LogToFile(logFile, "❌ Failed to start server");
                return;
            }

            await Task.Delay(100);

            if (!client.TryConnect())
            {
                LogToFile(logFile, "❌ Failed to connect client");
                return;
            }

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

            LogToFile(logFile, $"Test duration: {testDurationMs}ms");
            LogToFile(logFile, $"Packet size: {packetSize} bytes");
            LogToFile(logFile, "");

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

            LogToFile(logFile, "THROUGHPUT RESULTS:");
            LogToFile(logFile, $"Actual duration: {elapsedSeconds:F2} seconds");
            LogToFile(logFile, $"Packets sent: {packetsSent:N0}");
            LogToFile(logFile, $"Events received: {eventCount:N0}");
            LogToFile(logFile, $"Total bytes received: {totalBytesReceived:N0}");
            LogToFile(logFile, $"Throughput: {bytesPerSecond:F0} bytes/sec");
            LogToFile(logFile, $"Throughput: {kbPerSecond:F1} KB/sec");
            LogToFile(logFile, $"Throughput: {mbPerSecond:F2} MB/sec");
            LogToFile(logFile, $"Packet rate: {(eventCount / elapsedSeconds):F1} packets/sec");
            LogToFile(logFile, $"Average packet size: {(totalBytesReceived / Math.Max(eventCount, 1)):F0} bytes/event");

            // Cleanup
            client.HangupConnection();
            client.Dispose();

            LogToFile(logFile, "");
        }

        public static async Task RunLatencyTest(string logFile)
        {
            LogToFile(logFile, "🏓 ROUND-TRIP LATENCY TEST: 20-byte packets");
            LogToFile(logFile, "==========================================");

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
            if (!server.StartServer(TEST_HOST, TEST_PORT))
            {
                LogToFile(logFile, "❌ Failed to start server");
                return;
            }

            await Task.Delay(100);

            if (!client.TryConnect())
            {
                LogToFile(logFile, "❌ Failed to connect client");
                return;
            }

            await Task.Delay(100);
            server.ClockTick();
            await Task.Delay(200);

            LogToFile(logFile, "Test#\tSend_Time\t\tOne_Way_Latency(ms)\tRound_Trip_Latency(ms)");
            LogToFile(logFile, "=======================================================================");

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
                    LogToFile(logFile, $"{test}\t{sendTimeStr}\t\t{oneWayMs:F3}\t\t\t{roundTripMs:F3}");
                }
                else
                {
                    LogToFile(logFile, $"{test}\t{DateTime.Now:HH:mm:ss.fff}\t\tTIMEOUT\t\t\tTIMEOUT");
                }

                // Brief pause between tests
                await Task.Delay(100);
            }

            // Summary statistics
            LogToFile(logFile, "");
            LogToFile(logFile, "LATENCY SUMMARY:");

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
                    double avgRoundTrip = roundTripLatencies.Sum() / roundTripLatencies.Count;
                    double minRoundTrip = roundTripLatencies.Min();
                    double maxRoundTrip = roundTripLatencies.Max();

                    LogToFile(logFile, $"Round-trip (20-byte packets):");
                    LogToFile(logFile, $"  Average: {avgRoundTrip:F3}ms");
                    LogToFile(logFile, $"  Minimum: {minRoundTrip:F3}ms");
                    LogToFile(logFile, $"  Maximum: {maxRoundTrip:F3}ms");
                }

                if (oneWayLatencies.Count > 0)
                {
                    double avgOneWay = oneWayLatencies.Sum() / oneWayLatencies.Count;
                    double minOneWay = oneWayLatencies.Min();
                    double maxOneWay = oneWayLatencies.Max();

                    LogToFile(logFile, $"One-way (20-byte packets):");
                    LogToFile(logFile, $"  Average: {avgOneWay:F3}ms");
                    LogToFile(logFile, $"  Minimum: {minOneWay:F3}ms");
                    LogToFile(logFile, $"  Maximum: {maxOneWay:F3}ms");
                }

                LogToFile(logFile, $"Completed tests: {completedRoundTrips}/{numTests}");
                double successRate = (double)completedRoundTrips / numTests * 100.0;
                LogToFile(logFile, $"Success rate: {successRate:F1}%");

                // Assessment
                if (roundTripLatencies.Count > 0)
                {
                    double avgRoundTrip = roundTripLatencies.Sum() / roundTripLatencies.Count;
                    LogToFile(logFile, "");
                    LogToFile(logFile, "PERFORMANCE ASSESSMENT:");
                    if (avgRoundTrip < 2.0)
                    {
                        LogToFile(logFile, $"✅ EXCELLENT: {avgRoundTrip:F3}ms round-trip is excellent for localhost");
                    }
                    else if (avgRoundTrip < 5.0)
                    {
                        LogToFile(logFile, $"✅ GOOD: {avgRoundTrip:F3}ms round-trip is acceptable");
                    }
                    else
                    {
                        LogToFile(logFile, $"⚠️  WARNING: {avgRoundTrip:F3}ms round-trip may need optimization");
                    }
                }
            }

            // Cleanup
            client.HangupConnection();
            client.Dispose();

            LogToFile(logFile, "");
        }
    }
}
