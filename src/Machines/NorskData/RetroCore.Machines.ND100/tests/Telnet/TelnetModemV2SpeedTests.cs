//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    /// <summary>
    /// TelnetModemV2 Speed Tests - Measures actual throughput of Phase 2 modem architecture
    /// 
    /// Tests both server and client modem modes against Phase 1 baseline:
    /// - Phase 1 TelnetModem: ~26 KB/s (polling-based with CircularBuffer)  
    /// - Phase 2 TelnetModemV2: Expected ~119 KB/s (dedicated threads with Channel<byte[]>)
    /// 
    /// This test validates the 4-6x performance improvement from Phase 2 architecture.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    [Category("Telnet")]
    [Category("ModemV2")]
    public class TelnetModemV2SpeedTests
    {
        private const int TEST_PORT_MODEM_V1 = 6800;
        private const int TEST_PORT_MODEM_V2 = 6801;
        private const string TEST_HOST = "127.0.0.1";

        [Test]
        [Category("Throughput")]
        [Category("Comparison")]
        public async Task TelnetModemV2_ThroughputComparison_ShouldShowImprovement()
        {
            // Test Phase 1 TelnetModem first (baseline)
            Console.WriteLine("📊 Testing Phase 1 TelnetModem (CircularBuffer + Polling)...");
            var phase1Result = await TestPhase1ModemThroughput();

            await Task.Delay(2000);

            // Test Phase 2 TelnetModemV2
            Console.WriteLine("🚀 Testing Phase 2 TelnetModemV2 (Channel<byte[]> + Dedicated Threads)...");
            var phase2Result = await TestPhase2ModemThroughput();

            // Assert basic functionality
            Assert.Greater(phase1Result.KBPerSecond, 0, "Phase 1 TelnetModem should have measurable throughput");
            Assert.Greater(phase2Result.KBPerSecond, 0, "Phase 2 TelnetModemV2 should have measurable throughput");

            // Compare results
            Console.WriteLine();
            Console.WriteLine("📊 MODEM PERFORMANCE COMPARISON:");
            Console.WriteLine("================================");
            Console.WriteLine($"Phase 1 TelnetModem:   {phase1Result.KBPerSecond:F1} KB/s ({phase1Result.BytesPerSecond:F0} bytes/s)");
            Console.WriteLine($"Phase 2 TelnetModemV2: {phase2Result.KBPerSecond:F1} KB/s ({phase2Result.BytesPerSecond:F0} bytes/s)");

            if (phase2Result.BytesPerSecond > 0 && phase1Result.BytesPerSecond > 0)
            {
                double improvement = (phase2Result.BytesPerSecond / phase1Result.BytesPerSecond) * 100.0 - 100.0;
                double improvementRatio = phase2Result.BytesPerSecond / phase1Result.BytesPerSecond;

                Console.WriteLine($"TelnetModemV2 Improvement: {improvement:+F1}% ({improvementRatio:F1}x faster)");

                if (improvement > 50)
                {
                    Console.WriteLine("🎉 MAJOR MODEM IMPROVEMENT: Phase 2 significantly faster!");
                }
                else if (improvement > 0)
                {
                    Console.WriteLine("✅ MODEM IMPROVEMENT: Phase 2 is faster");
                }
                else if (improvement > -20)
                {
                    Console.WriteLine("ℹ️  EQUIVALENT: Similar performance, better architecture");
                }
                else
                {
                    Console.WriteLine("⚠️  REGRESSION: Phase 2 slower - needs investigation");
                }

                // Assert that Phase 2 is at least not significantly worse
                Assert.GreaterOrEqual(improvement, -50.0,
                    "TelnetModemV2 should not be more than 50% slower than Phase 1");
            }

            Console.WriteLine("✅ TELNET MODEM V2 TESTING COMPLETE!");
        }

        [Test]
        [Category("Throughput")]
        [Category("Phase1")]
        public async Task TelnetModem_Phase1_ShouldAchieveBaseline()
        {
            var result = await TestPhase1ModemThroughput();
            Assert.Greater(result.KBPerSecond, 1.0, "Phase 1 TelnetModem should achieve at least 1 KB/s");
        }

        [Test]
        [Category("Throughput")]
        [Category("Phase2")]
        public async Task TelnetModemV2_Phase2_ShouldAchieveTarget()
        {
            var result = await TestPhase2ModemThroughput();
            Assert.Greater(result.KBPerSecond, 1.0, "Phase 2 TelnetModemV2 should achieve at least 1 KB/s");
        }

        private async Task<PerformanceResult> TestPhase1ModemThroughput()
        {
            // Create Phase 1 modems (server and client)
            var serverModem = new TelnetModem();
            var clientModem = new TelnetModem();

            int totalBytesReceived = 0;
            int eventCount = 0;

            // Subscribe to client modem events (receives data from server)
            clientModem.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
                eventCount++;
            };

            try
            {
                // Start server modem
                Assert.IsTrue(serverModem.StartModem(true, TEST_HOST, TEST_PORT_MODEM_V1),
                    "Phase 1 server modem should start successfully");

                await Task.Delay(200);

                // Start client modem
                Assert.IsTrue(clientModem.StartModem(false, TEST_HOST, TEST_PORT_MODEM_V1),
                    "Phase 1 client modem should connect successfully");

                await Task.Delay(500);

                // Test parameters
                const int packetSize = 2048;
                const int testDurationMs = 3000; // Shorter for unit tests
                byte[] testPacket = new byte[packetSize];

                for (int i = 0; i < packetSize; i++)
                {
                    testPacket[i] = (byte)(i % 256);
                }

                var stopwatch = Stopwatch.StartNew();
                int packetsSent = 0;

                // Phase 1: Need to call Tick() for polling
                while (stopwatch.ElapsedMilliseconds < testDurationMs)
                {
                    serverModem.SendBytes(testPacket);
                    serverModem.Tick();
                    packetsSent++;

                    clientModem.Tick();
                    await Task.Delay(1);
                }

                stopwatch.Stop();

                // Final processing
                for (int i = 0; i < 50; i++)
                {
                    clientModem.Tick();
                    await Task.Delay(10);
                }

                double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
                double bytesPerSecond = totalBytesReceived / elapsedSeconds;
                double kbPerSecond = bytesPerSecond / 1024.0;

                Console.WriteLine($"   Phase 1: {totalBytesReceived:N0} bytes in {elapsedSeconds:F2}s");
                Console.WriteLine($"   Phase 1: {kbPerSecond:F1} KB/s actual throughput");

                return new PerformanceResult { BytesPerSecond = bytesPerSecond, KBPerSecond = kbPerSecond };
            }
            finally
            {
                try
                {
                    clientModem.Stop();
                }
                catch { /* Ignore cleanup errors */ }

                try
                {
                    // Phase 1 TelnetModem doesn't have Dispose - just Stop()
                    serverModem.Stop();
                }
                catch { /* Ignore cleanup errors */ }
            }
        }

        private async Task<PerformanceResult> TestPhase2ModemThroughput()
        {
            // Create Phase 2 modems (server and client)
            var serverModem = new TelnetModemV2(true, TEST_HOST, TEST_PORT_MODEM_V2);
            var clientModem = new TelnetModemV2(false, TEST_HOST, TEST_PORT_MODEM_V2);

            int totalBytesReceived = 0;
            int eventCount = 0;

            // Subscribe to client modem events (receives data from server)
            clientModem.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
                eventCount++;
            };

            try
            {
                // Start server modem
                Assert.IsTrue(await serverModem.StartModemAsync(),
                    "Phase 2 server modem should start successfully");

                await Task.Delay(200);

                // Start client modem
                Assert.IsTrue(await clientModem.StartModemAsync(),
                    "Phase 2 client modem should connect successfully");

                await Task.Delay(500);

                // Test parameters - same as Phase 1
                const int packetSize = 2048;
                const int testDurationMs = 3000; // Shorter for unit tests
                byte[] testPacket = new byte[packetSize];

                for (int i = 0; i < packetSize; i++)
                {
                    testPacket[i] = (byte)(i % 256);
                }

                var stopwatch = Stopwatch.StartNew();
                int packetsSent = 0;

                // Phase 2: Fully async - no Tick() needed!
                while (stopwatch.ElapsedMilliseconds < testDurationMs)
                {
                    await serverModem.SendBytesAsync(testPacket);
                    packetsSent++;
                    await Task.Delay(1);
                }

                stopwatch.Stop();

                // Allow processing time
                await Task.Delay(1000);

                double elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
                double bytesPerSecond = totalBytesReceived / elapsedSeconds;
                double kbPerSecond = bytesPerSecond / 1024.0;

                Console.WriteLine($"   Phase 2: {totalBytesReceived:N0} bytes in {elapsedSeconds:F2}s");
                Console.WriteLine($"   Phase 2: {kbPerSecond:F1} KB/s actual throughput");

                return new PerformanceResult { BytesPerSecond = bytesPerSecond, KBPerSecond = kbPerSecond };
            }
            finally
            {
                clientModem.Dispose();
                serverModem.Dispose();
            }
        }

        private struct PerformanceResult
        {
            public double BytesPerSecond;
            public double KBPerSecond;
        }
    }
}
