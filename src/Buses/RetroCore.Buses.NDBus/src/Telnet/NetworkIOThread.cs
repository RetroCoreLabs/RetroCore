//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    /// <summary>
    /// The send and receive side of one connected TCP socket, used by TelnetServerV2 and
    /// TelnetClientV2.
    ///
    /// Two loops run on the thread pool: one waits for bytes from the socket and hands them to
    /// OnDataReceived, one waits for buffers in the send queue and writes them to the socket.
    /// Both WAIT (they use no processor while nothing happens) and both keep the order: bytes
    /// are handed on in the order they arrived, buffers are sent in the order they were queued.
    ///
    /// Until 2026-12-23 this class was one loop that asked the socket "anything there?" without
    /// waiting, so it went round as fast as the processor allowed (measured: 1.7 processors used
    /// by one idle connection), started a new wait on the send queue every round and left the old
    /// ones behind, and raised OnDataReceived through Task.Run, so two pieces of data could reach
    /// the listener in the wrong order (measured: of the numbers 0, 1, 2, ... sent one by one,
    /// number 2 arrived as 3). A round trip on the local machine took 10 to 476 ms because of it
    /// (TelnetPhase2PerformanceTests.CompareLatencyPhase1VsPhase2). It also set its thread to
    /// highest priority, which only changed some thread-pool thread: the loop left that thread at
    /// its first await.
    ///
    /// - Memory pool usage to minimize garbage collection
    /// - Performance monitoring integration
    /// </summary>
    public class NetworkIOThread : IDisposable
    {
        private readonly Socket socket;
        private readonly Channel<byte[]> sendChannel;
        private readonly ChannelWriter<byte[]> sendWriter;
        private readonly ChannelReader<byte[]> sendReader;
        private readonly CancellationTokenSource cancellationTokenSource;
        private readonly CancellationToken cancellationToken;
        private readonly Task receiveTask;
        private readonly Task sendTask;
        private readonly TelnetPerformanceMonitor? performanceMonitor;

        public delegate void DataReceivedDelegate(byte[] data, int length);

        /// <summary>
        /// Raised for each piece of received data, one at a time and in the order it arrived, from
        /// the receive loop. The next piece is not read until the handler returns.
        /// </summary>
        public event DataReceivedDelegate? OnDataReceived;

        public delegate void ConnectionLostDelegate();

        /// <summary>Raised once, when the loops have stopped (the peer closed, an error, or Dispose).</summary>
        public event ConnectionLostDelegate? OnConnectionLost;

        private volatile bool isRunning;

        /// <summary>1 once OnConnectionLost has been (or is being) raised.</summary>
        private int connectionLostRaised;

        /// <summary>1 once Dispose has run.</summary>
        private int disposed;

        /// <summary>
        /// The NetworkIOThread whose event handler this thread is running right now, if any.
        /// Dispose uses it: a handler that disposes its own NetworkIOThread must not wait for the
        /// loop it is running in.
        /// </summary>
        [ThreadStatic]
        private static NetworkIOThread? raisingEventOn;

        // Phase 3: Performance optimization fields
        private readonly ArrayPool<byte> bufferPool;
        private const int OPTIMAL_BUFFER_SIZE = 16384; // 16KB for high throughput
        private const int BATCH_SIZE_THRESHOLD = 1024;  // 1KB batching - optimized for small packets

        public NetworkIOThread(Socket connectedSocket, TelnetPerformanceMonitor? monitor = null)
        {
            socket = connectedSocket ?? throw new ArgumentNullException(nameof(connectedSocket));
            performanceMonitor = monitor;

            // Phase 3: Advanced socket optimization
            socket.NoDelay = true;
            socket.LingerState = new LingerOption(false, 0);
            socket.ReceiveBufferSize = OPTIMAL_BUFFER_SIZE;
            socket.SendBufferSize = OPTIMAL_BUFFER_SIZE;

            // Phase 3: Enhanced channel configuration for maximum throughput
            var channelOptions = new BoundedChannelOptions(2000) // Increased capacity
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false // Better thread isolation
            };

            sendChannel = Channel.CreateBounded<byte[]>(channelOptions);
            sendWriter = sendChannel.Writer;
            sendReader = sendChannel.Reader;

            // Phase 3: Initialize memory pool
            bufferPool = ArrayPool<byte>.Shared;

            cancellationTokenSource = new CancellationTokenSource();
            cancellationToken = cancellationTokenSource.Token;
            isRunning = true;

            receiveTask = Task.Run(ReceiveLoop);
            sendTask = Task.Run(SendLoop);

            // The cancellation source is let go only when both loops have ended, so neither can
            // touch it afterwards (Dispose may return before they have, see there).
            Task.WhenAll(receiveTask, sendTask).ContinueWith(
                static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                cancellationTokenSource,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            Logger.Dbg("NetworkIOThread: Created, send and receive loops started");
        }

        public async Task SendAsync(byte[] data)
        {
            if (!isRunning || data == null || data.Length == 0)
                return;

            try
            {
                await sendWriter.WriteAsync(data, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // Channel is closed
            }
            catch (OperationCanceledException)
            {
                // Operation cancelled
            }
        }

        public void Send(byte[] data)
        {
            if (!isRunning || data == null || data.Length == 0)
                return;

            try
            {
                if (!sendWriter.TryWrite(data))
                {
                    // The send queue is full: wait here for room. (This once handed the buffer to
                    // Task.Run instead, so a buffer queued later could be sent before it.)
                    sendWriter.WriteAsync(data, cancellationToken).AsTask().GetAwaiter().GetResult();
                }
            }
            catch (InvalidOperationException)
            {
                // Channel is closed
            }
            catch (OperationCanceledException)
            {
                // Stopped while waiting for room
            }
        }

        /// <summary>
        /// Wait for bytes from the socket and hand them on, until the peer closes, an error, or Dispose.
        /// </summary>
        private async Task ReceiveLoop()
        {
            var receiveBuffer = bufferPool.Rent(OPTIMAL_BUFFER_SIZE);

            try
            {
                performanceMonitor?.RecordConnectionChange(1);
                Logger.Dbg("NetworkIOThread: receive loop started");

                while (!cancellationToken.IsCancellationRequested)
                {
                    // Waits until there is data. 0 = the peer closed the connection.
                    int received = await socket.ReceiveAsync(receiveBuffer.AsMemory(0, receiveBuffer.Length), SocketFlags.None, cancellationToken);
                    if (received == 0) break; // Connection closed gracefully

                    // Phase 3: Record receive performance metrics
                    // (No latency is recorded here any more: the old code timed a Receive call that
                    // never waited; the time ReceiveAsync takes now is the time the line was quiet.)
                    performanceMonitor?.RecordBytesReceived(received);

                    // Hand the data on, in order
                    FireDataReceivedEvent(receiveBuffer, received);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when shutting down
                Logger.Dbg("NetworkIOThread: receive loop cancelled gracefully");
            }
            catch (SocketException)
            {
                // Connection error: the connection is lost
            }
            catch (ObjectDisposedException)
            {
                // The owner closed the socket: the connection is lost
            }
            catch (Exception ex)
            {
                Logger.Log($"NetworkIOThread receive exception: {ex.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                bufferPool.Return(receiveBuffer);
                performanceMonitor?.RecordConnectionChange(-1);
                Logger.Dbg("NetworkIOThread: receive loop ended");
                RaiseConnectionLost();
            }
        }

        /// <summary>
        /// Wait for buffers in the send queue and write each one whole to the socket, in the order
        /// they were queued, until an error or Dispose.
        /// </summary>
        private async Task SendLoop()
        {
            try
            {
                while (await sendReader.WaitToReadAsync(cancellationToken))
                {
                    while (sendReader.TryRead(out var data) && data != null)
                    {
                        var sendStartTime = DateTime.UtcNow;
                        int totalSent = 0;
                        while (totalSent < data.Length)
                        {
                            int sent = await socket.SendAsync(data.AsMemory(totalSent, data.Length - totalSent), SocketFlags.None, cancellationToken);
                            if (sent == 0) return; // Connection closed
                            totalSent += sent;
                        }

                        // Phase 3: Record send performance metrics
                        performanceMonitor?.RecordBytesSent(data.Length);
                        var latencyMs = (DateTime.UtcNow - sendStartTime).TotalMilliseconds;
                        performanceMonitor?.RecordLatency(latencyMs);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when shutting down
            }
            catch (SocketException)
            {
                // Connection error: the connection is lost
            }
            catch (ObjectDisposedException)
            {
                // The owner closed the socket: the connection is lost
            }
            catch (Exception ex)
            {
                Logger.Log($"NetworkIOThread send exception: {ex.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                Logger.Dbg("NetworkIOThread: send loop ended");
                RaiseConnectionLost();
            }
        }

        /// <summary>
        /// One of the loops has ended: stop the other one, and tell the owner once.
        /// </summary>
        private void RaiseConnectionLost()
        {
            if (Interlocked.Exchange(ref connectionLostRaised, 1) != 0) return;

            isRunning = false;
            sendWriter.TryComplete();

            try
            {
                cancellationTokenSource.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Both loops had already ended
            }

            NetworkIOThread? outer = raisingEventOn;
            raisingEventOn = this;
            try
            {
                OnConnectionLost?.Invoke();
            }
            catch (Exception eventEx)
            {
                Logger.Log($"ConnectionLost event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                raisingEventOn = outer;
            }
        }

        private void FireDataReceivedEvent(byte[] buffer, int length)
        {
            DataReceivedDelegate? handler = OnDataReceived;
            if (handler == null || length <= 0) return;

            // Create a copy of the data for the event (the receive buffer is used again at once)
            byte[] eventData = new byte[length];
            Array.Copy(buffer, 0, eventData, 0, length);

            // Raised here, on the receive loop, and not through Task.Run: two Task.Run calls may
            // run in either order, and a byte stream handed on out of order is damaged data.
            NetworkIOThread? outer = raisingEventOn;
            raisingEventOn = this;
            try
            {
                handler.Invoke(eventData, length);
            }
            catch (Exception eventEx)
            {
                Logger.Log($"Event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                raisingEventOn = outer;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;

            isRunning = false;

            try
            {
                sendWriter.TryComplete();

                try
                {
                    cancellationTokenSource.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Both loops had already ended
                }

                // Called from one of this object's own event handlers: that handler runs inside a
                // loop, and waiting for that loop here would be waiting for ourselves.
                if (raisingEventOn == this) return;

                // Wait for the loops to complete (with timeout)
                if (!Task.WaitAll(new Task[] { receiveTask, sendTask }, 2000))
                {
                    Logger.Log("NetworkIOThread: I/O loops did not complete within timeout", Logger.LogLevel.Warning);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"NetworkIOThread.Dispose exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }
    }
}
