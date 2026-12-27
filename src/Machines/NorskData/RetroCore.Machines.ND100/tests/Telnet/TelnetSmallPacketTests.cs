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
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    /// <summary>
    /// Small Packet Latency Tests - Validates performance for typical retro emulation scenarios:
    /// - Terminal keystrokes (1-5 bytes)
    /// - AT commands (10-30 bytes)  
    /// - BBS responses (20-100 bytes)
    /// 
    /// Measures individual packet latency rather than bulk throughput
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    [Category("Telnet")]
    [Category("SmallPackets")]
    public class TelnetSmallPacketTests
    {
        private const int TEST_PORT = 6803;
        private const string TEST_HOST = "127.0.0.1";

        [Test]
        [Category("Latency")]
        [Category("Keystroke")]
        [Explicit("Stopwatch limit: the result depends on how busy the PC is, so it is not a pass/fail check for the normal run. Run it by hand to measure.")]
        public async Task TelnetSmallPacket_SingleKeystrokes_ShouldHaveLowLatency()
        {
            // Test single keystroke latency (1-5 bytes typical for terminal keystrokes)
            await TestSmallPacketLatency("Single Keystroke", 1, expectSubMillisecond: true);
        }

        [Test]
        [Category("Latency")]
        [Category("Command")]
        [Explicit("Stopwatch limit: the result depends on how busy the PC is, so it is not a pass/fail check for the normal run. Run it by hand to measure.")]
        public async Task TelnetSmallPacket_ATCommands_ShouldHaveLowLatency()
        {
            // Test AT command latency (10-30 bytes typical for modem commands)
            await TestSmallPacketLatency("AT Command", 25, expectSubMillisecond: true);
        }

        [Test]
        [Category("Latency")]
        [Category("BBS")]
        [Explicit("Stopwatch limit: the result depends on how busy the PC is, so it is not a pass/fail check for the normal run. Run it by hand to measure.")]
        public async Task TelnetSmallPacket_BBSLines_ShouldHaveLowLatency()
        {
            // Test BBS line latency (80 bytes typical for BBS terminal lines)
            await TestSmallPacketLatency("BBS Line", 80, expectSubMillisecond: false);
        }

        [Test]
        [Category("Latency")]
        [Category("Mixed")]
        [Explicit("Stopwatch limit: the result depends on how busy the PC is, so it is not a pass/fail check for the normal run. Run it by hand to measure.")]
        public async Task TelnetSmallPacket_MixedSizes_ShouldHandleWell()
        {
            // Test multiple packet sizes in sequence
            Console.WriteLine("🔄 Testing Mixed Small Packet Sizes...");

            await TestSmallPacketLatency("Keystroke", 1, expectSubMillisecond: true);
            await Task.Delay(500);

            await TestSmallPacketLatency("Short Command", 10, expectSubMillisecond: true);
            await Task.Delay(500);

            await TestSmallPacketLatency("Medium Response", 50, expectSubMillisecond: false);
            await Task.Delay(500);

            Console.WriteLine("✅ Mixed packet size testing completed");
        }

        private async Task TestSmallPacketLatency(string testName, int packetSize, bool expectSubMillisecond)
        {
            var server = new TelnetServerV2();
            var client = new TelnetClientV2(TEST_HOST, TEST_PORT);

            var latencies = new List<double>();
            var receivedCount = 0;
            var stopwatch = new Stopwatch();

            // Track when each packet is received
            client.OnReceivedData += (data, length) =>
            {
                var latency = stopwatch.Elapsed.TotalMilliseconds;
                latencies.Add(latency);
                receivedCount++;
            };

            try
            {
                // Start server and client
                Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT),
                    $"{testName}: Server should start successfully");

                await Task.Delay(100);

                Assert.IsTrue(await client.TryConnectAsync(),
                    $"{testName}: Client should connect successfully");

                await Task.Delay(200);

                // Create test packet
                byte[] testPacket = new byte[packetSize];
                for (int i = 0; i < packetSize; i++)
                {
                    testPacket[i] = (byte)(i % 256);
                }

                // Send packets with timing (fewer for unit tests)
                const int numPackets = 20; // Reduced for faster testing
                var sendLatencies = new List<double>();

                for (int i = 0; i < numPackets; i++)
                {
                    stopwatch.Restart();

                    // Measure send time
                    var sendStart = DateTime.UtcNow;
                    await server.SendBytesAsync(testPacket);
                    var sendLatency = (DateTime.UtcNow - sendStart).TotalMilliseconds;
                    sendLatencies.Add(sendLatency);

                    // Small delay to measure individual packet latency
                    await Task.Delay(5);
                }

                // Wait for all packets to be received
                await Task.Delay(1000);

                // Assert basic functionality
                Assert.Greater(sendLatencies.Count, 0, $"{testName}: Should have send latencies recorded");
                Assert.Greater(receivedCount, 0, $"{testName}: Should receive some packets");

                // Calculate statistics
                if (sendLatencies.Count > 0 && latencies.Count > 0)
                {
                    var avgSendLatency = sendLatencies.Average();
                    var maxSendLatency = sendLatencies.Max();
                    var avgReceiveLatency = latencies.Average();
                    var maxReceiveLatency = latencies.Max();

                    Console.WriteLine($"📦 {testName} ({packetSize} bytes):");
                    Console.WriteLine($"   Send Latency:    Avg {avgSendLatency:F2}ms, Max {maxSendLatency:F2}ms");
                    Console.WriteLine($"   Receive Latency: Avg {avgReceiveLatency:F2}ms, Max {maxReceiveLatency:F2}ms");
                    Console.WriteLine($"   Packets: {numPackets} sent, {receivedCount} received");

                    // Performance assertions
                    if (expectSubMillisecond)
                    {
                        Assert.Less(avgSendLatency, 1.0,
                            $"{testName}: Should achieve sub-millisecond send latency");
                        Console.WriteLine($"   ✅ Excellent: Sub-millisecond send latency");
                    }
                    else
                    {
                        Assert.Less(avgSendLatency, 5.0,
                            $"{testName}: Should achieve low latency suitable for real-time");
                        Console.WriteLine($"   ✅ Good: Low latency suitable for real-time");
                    }

                    // General latency assertions
                    Assert.Less(maxSendLatency, 50.0,
                        $"{testName}: Max send latency should be reasonable");
                    Assert.Less(avgReceiveLatency, 100.0,
                        $"{testName}: Average receive latency should be reasonable");

                    // Packet delivery ratio
                    double deliveryRatio = (double)receivedCount / numPackets;
                    Assert.GreaterOrEqual(deliveryRatio, 0.8,
                        $"{testName}: Should deliver at least 80% of packets");
                }
                else
                {
                    Assert.Fail($"{testName}: No latency data collected - test setup issue");
                }
            }
            finally
            {
                client.Dispose();
                server.Dispose();
                await Task.Delay(100); // Brief cleanup delay
            }
        }
    }
}
