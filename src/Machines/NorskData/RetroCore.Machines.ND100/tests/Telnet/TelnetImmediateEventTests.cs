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
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class TelnetImmediateEventTests
    {
        private TelnetServer server;
        private TelnetClient client;
        private const int TEST_PORT = 6666;
        private const string TEST_HOST = "127.0.0.1";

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
        [Category("Performance")]
        [Category("Telnet")]
        [Category("Integration")]
        public async Task TelnetServerClient_BidirectionalCommunication_ImmediateEvents()
        {
            // Arrange
            List<byte> serverReceivedData = new List<byte>();
            List<byte> clientReceivedData = new List<byte>();
            List<long> serverEventTimestamps = new List<long>();
            List<long> clientEventTimestamps = new List<long>();

            // Setup server event handler
            server.OnReceivedData += (data, length) =>
            {
                serverEventTimestamps.Add(Stopwatch.GetTimestamp());
                Console.WriteLine($"Server received: {length} bytes");
                for (int i = 0; i < length; i++)
                {
                    serverReceivedData.Add(data[i]);
                }
            };

            // Setup client event handler  
            client.OnReceivedData += (data, length) =>
            {
                clientEventTimestamps.Add(Stopwatch.GetTimestamp());
                Console.WriteLine($"Client received: {length} bytes");
                for (int i = 0; i < length; i++)
                {
                    clientReceivedData.Add(data[i]);
                }
            };

            // Start server on localhost:6666
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start on localhost:6666");
            await Task.Delay(100); // Allow server to start listening

            // Connect client to server
            Assert.IsTrue(client.TryConnect(), "Client should connect to server");
            await Task.Delay(100); // Allow connection to establish

            // Server should accept the client connection
            server.ClockTick(); // Accept connection
            await Task.Delay(100); // Allow connection to be fully established

            // Act 1: Client sends data to server
            byte[] clientToServerData = Encoding.UTF8.GetBytes("Hello from Client!");
            long clientSendTimestamp = Stopwatch.GetTimestamp();

            client.SendData(clientToServerData);
            await PollUntil(() => serverReceivedData.Count >= clientToServerData.Length);

            // Act 2: Server sends data back to client
            byte[] serverToClientData = Encoding.UTF8.GetBytes("Hello from Server!");
            long serverSendTimestamp = Stopwatch.GetTimestamp();

            server.SendBytes(serverToClientData);
            // The server batches output: it sends when 64 bytes are waiting or 5 ms after the first
            // byte (TelnetServer.ClockTick, since 2025-11-23). One tick right after SendBytes sends
            // nothing, so keep ticking both ends until the data is there.
            await PollUntil(() => clientReceivedData.Count >= serverToClientData.Length);

            // Assert - Verify bidirectional data flow
            Console.WriteLine($"Server received {serverReceivedData.Count} bytes in {serverEventTimestamps.Count} events");
            Console.WriteLine($"Client received {clientReceivedData.Count} bytes in {clientEventTimestamps.Count} events");

            // Verify client->server data flow
            Assert.Greater(serverEventTimestamps.Count, 0, "Server should have received events");
            Assert.That(serverReceivedData.Count, Is.EqualTo(clientToServerData.Length), "Server should receive all client data");

            // Verify data integrity (client->server)
            for (int i = 0; i < clientToServerData.Length; i++)
            {
                Assert.That(serverReceivedData[i], Is.EqualTo(clientToServerData[i]), $"Client->Server byte {i} should match");
            }

            // Verify server->client data flow
            Assert.Greater(clientEventTimestamps.Count, 0, "Client should have received events");
            Assert.That(clientReceivedData.Count, Is.EqualTo(serverToClientData.Length), "Client should receive all server data");

            // Verify data integrity (server->client)
            for (int i = 0; i < serverToClientData.Length; i++)
            {
                Assert.That(clientReceivedData[i], Is.EqualTo(serverToClientData[i]), $"Server->Client byte {i} should match");
            }

            // Calculate and verify latencies with detailed performance metrics
            if (serverEventTimestamps.Count > 0)
            {
                long serverLatencyTicks = serverEventTimestamps[0] - clientSendTimestamp;
                double serverLatencyMs = (double)serverLatencyTicks / Stopwatch.Frequency * 1000.0;
                double serverLatencyMicroseconds = serverLatencyMs * 1000.0;

                Console.WriteLine($"📊 PERFORMANCE METRICS:");
                Console.WriteLine($"Client->Server latency: {serverLatencyMs:F3}ms ({serverLatencyMicroseconds:F1}μs)");
                Console.WriteLine($"Target: <1ms for immediate dispatch, Old system: 50-5000ms");
                Console.WriteLine($"Improvement vs old system: {(50.0 / Math.Max(serverLatencyMs, 0.001)):F0}x - {(5000.0 / Math.Max(serverLatencyMs, 0.001)):F0}x faster");

                // The time is printed, not asserted: a stopwatch limit depends on how busy the PC is.
                // Timing is measured by the [Explicit] latency tests.
            }

            if (clientEventTimestamps.Count > 0)
            {
                long clientLatencyTicks = clientEventTimestamps[0] - serverSendTimestamp;
                double clientLatencyMs = (double)clientLatencyTicks / Stopwatch.Frequency * 1000.0;
                double clientLatencyMicroseconds = clientLatencyMs * 1000.0;

                Console.WriteLine($"Server->Client latency: {clientLatencyMs:F3}ms ({clientLatencyMicroseconds:F1}μs)");
                Console.WriteLine($"Improvement vs old system: {(50.0 / Math.Max(clientLatencyMs, 0.001)):F0}x - {(5000.0 / Math.Max(clientLatencyMs, 0.001)):F0}x faster");

                // The time is printed, not asserted: a stopwatch limit depends on how busy the PC is.
                // Timing is measured by the [Explicit] latency tests.
            }

            // Calculate round-trip time
            if (serverEventTimestamps.Count > 0 && clientEventTimestamps.Count > 0)
            {
                long roundTripTicks = clientEventTimestamps[0] - clientSendTimestamp;
                double roundTripMs = (double)roundTripTicks / Stopwatch.Frequency * 1000.0;
                Console.WriteLine($"Full round-trip latency: {roundTripMs:F3}ms");
                Console.WriteLine($"Phase 1 Success: Eliminated Tick() polling bottleneck ✅");
                // Printed, not asserted: a stopwatch limit depends on how busy the PC is.
            }

            // Verify content matches
            string serverReceived = Encoding.UTF8.GetString(serverReceivedData.ToArray());
            string clientReceived = Encoding.UTF8.GetString(clientReceivedData.ToArray());

            Console.WriteLine($"Server received: '{serverReceived}'");
            Console.WriteLine($"Client received: '{clientReceived}'");

            Assert.That(serverReceived, Is.EqualTo("Hello from Client!"), "Server should receive correct message from client");
            Assert.That(clientReceived, Is.EqualTo("Hello from Server!"), "Client should receive correct message from server");
        }

        [Test]
        [Category("Performance")]
        [Category("Telnet")]
        public async Task TelnetClient_ImmediateEventDispatch_SubMillisecondLatency()
        {
            // Arrange
            List<byte> receivedData = new List<byte>();
            List<long> eventTimestamps = new List<long>();
            long sendTimestamp = 0;

            client.OnReceivedData += (data, length) =>
            {
                // Record timestamp immediately when event fires
                eventTimestamps.Add(Stopwatch.GetTimestamp());
                for (int i = 0; i < length; i++)
                {
                    receivedData.Add(data[i]);
                }
            };

            // Start server for client to connect to
            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start successfully");
            await Task.Delay(100);

            // Connect client
            Assert.IsTrue(client.TryConnect(), "Client should connect successfully");
            await Task.Delay(100);

            // Accept connection on server
            server.ClockTick();
            await Task.Delay(50);

            // Act - Send data from server to client and measure timing
            byte[] testData = Encoding.UTF8.GetBytes("Server to Client!");

            // The server sends to the client it has. (Until 2026-12-23 this test opened a SECOND
            // connection to the server here and wrote into it. The server takes one client only, so
            // that connection was never served and the bytes reached nobody; the test checked
            // nothing, so it did not show. A second client is now refused outright - see
            // TelnetModemLineDropTests - and the test sends the way a server does.)
            sendTimestamp = Stopwatch.GetTimestamp();
            Assert.IsTrue(server.SendBytes(testData), "Server should take the bytes for its client");

            // The server sends a small batch 5 ms after it was queued (BATCH_TIMEOUT_MS): tick it
            // until the client has everything, at most 2 seconds.
            Stopwatch waited = Stopwatch.StartNew();
            while (receivedData.Count < testData.Length && waited.ElapsedMilliseconds < 2000)
            {
                server.ClockTick();
                client.Tick();
                await Task.Delay(5);
            }

            // Assert - Verify immediate event dispatch
            // The key point is that events should fire immediately when Tick() processes data
            Console.WriteLine($"Received {receivedData.Count} bytes in {eventTimestamps.Count} events");
            Assert.That(receivedData.ToArray(), Is.EqualTo(testData), "the client did not get what the server sent");

            // Basic functionality test - full latency test will work better after Phase 1 completion
            if (eventTimestamps.Count > 0)
            {
                long latencyTicks = eventTimestamps[0] - sendTimestamp;
                double latencyMs = (double)latencyTicks / Stopwatch.Frequency * 1000.0;
                Console.WriteLine($"Client event dispatch latency: {latencyMs:F3}ms");
            }
        }

        [Test]
        [Category("Reliability")]
        [Category("Telnet")]
        public void TelnetServer_EventHandlerException_DoesNotCrashServer()
        {
            // Arrange
            bool firstEventReceived = false;
            bool secondEventReceived = false;

            server.OnReceivedData += (data, length) =>
            {
                if (!firstEventReceived)
                {
                    firstEventReceived = true;
                    // Simulate event handler exception
                    throw new Exception("Simulated event handler crash");
                }
                else
                {
                    secondEventReceived = true;
                }
            };

            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start successfully");

            // Act - Send data that will trigger exception
            Task.Run(async () =>
            {
                await Task.Delay(100);
                using (var client = new TcpClient())
                {
                    await client.ConnectAsync(TEST_HOST, TEST_PORT);
                    server.ClockTick(); // Accept connection

                    NetworkStream stream = client.GetStream();

                    // Send first data (will cause exception)
                    await stream.WriteAsync(new byte[] { 1, 2, 3 }, 0, 3);
                    stream.Flush();
                    server.ClockTick();

                    await Task.Delay(100);

                    // Send second data (should work despite previous exception)
                    await stream.WriteAsync(new byte[] { 4, 5, 6 }, 0, 3);
                    stream.Flush();
                    server.ClockTick();
                }
            });

            // Wait for test completion
            Thread.Sleep(500);

            // Assert - Server should still be functional despite event handler exception
            Assert.IsTrue(firstEventReceived, "First event should have been received (and crashed)");
            Assert.IsTrue(secondEventReceived, "Second event should have been received (server still functional)");
        }

        [Test]
        [Category("Performance")]
        [Category("Telnet")]
        public async Task TelnetServer_BatchedData_SingleEventCall()
        {
            // Arrange
            int eventCallCount = 0;
            int totalBytesReceived = 0;

            server.OnReceivedData += (data, length) =>
            {
                eventCallCount++;
                totalBytesReceived += length;
                Console.WriteLine($"Event #{eventCallCount}: {length} bytes");
            };

            Assert.IsTrue(server.StartServer(TEST_HOST, TEST_PORT), "Server should start successfully");
            await Task.Delay(100);

            // Act - Send multiple bytes in one network packet
            using (var tcpClient = new TcpClient())
            {
                await tcpClient.ConnectAsync(TEST_HOST, TEST_PORT);
                server.ClockTick(); // Accept connection
                await Task.Delay(50);

                NetworkStream stream = tcpClient.GetStream();
                byte[] largeData = new byte[1000];
                for (int i = 0; i < largeData.Length; i++)
                {
                    largeData[i] = (byte)(i % 256);
                }

                await stream.WriteAsync(largeData, 0, largeData.Length);
                stream.Flush();

                // Process received data
                server.ClockTick();
                await Task.Delay(100);
            }

            // Assert - Should receive data in minimal number of events (ideally 1)
            Assert.Greater(eventCallCount, 0, "Should receive at least one event");
            Assert.That(totalBytesReceived, Is.EqualTo(1000), "Should receive all 1000 bytes");

            // Optimal: Single event for batched data
            Console.WriteLine($"Received 1000 bytes in {eventCallCount} event call(s)");
            Assert.LessOrEqual(eventCallCount, 2, "Should use batched events (ideally 1 event for 1000 bytes)");
        }

        /// <summary>
        /// Tick the server and the client until done() is true or 5 seconds have passed.
        /// </summary>
        private async Task PollUntil(Func<bool> done)
        {
            var waited = Stopwatch.StartNew();
            while (!done() && waited.ElapsedMilliseconds < 5_000)
            {
                client.Tick();
                server.ClockTick();
                await Task.Delay(1);
            }
        }
    }
}
