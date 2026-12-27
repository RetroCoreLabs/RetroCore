//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    public class ConnectionManager : IDisposable
    {
        private readonly Socket listenerSocket;
        private readonly CancellationTokenSource cancellationTokenSource;
        private readonly Task connectionTask;
        private volatile bool isRunning;

        public delegate void NewConnectionDelegate(Socket connectedSocket);
        public event NewConnectionDelegate? OnNewConnection;

        public delegate void ConnectionErrorDelegate(Exception exception);
        public event ConnectionErrorDelegate? OnConnectionError;

        public bool IsListening => isRunning && listenerSocket.IsBound;

        public ConnectionManager(IPEndPoint localEndPoint)
        {
            if (localEndPoint == null)
                throw new ArgumentNullException(nameof(localEndPoint));

            listenerSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            // Enable SO_REUSEADDR to allow rapid port reuse for tests
            listenerSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

            // Configure socket for optimal performance
            listenerSocket.NoDelay = true;
            listenerSocket.LingerState = new LingerOption(false, 0);

            try
            {
                listenerSocket.Bind(localEndPoint);
                listenerSocket.Listen(10); // Allow up to 10 pending connections

                Logger.Dbg($"Connection manager listening on {localEndPoint}");

                cancellationTokenSource = new CancellationTokenSource();
                isRunning = true;

                // Start dedicated connection management task
                connectionTask = Task.Run(ConnectionLoop, cancellationTokenSource.Token);
            }
            catch (Exception ex)
            {
                Logger.Log($"Failed to start connection manager: {ex.Message}", Logger.LogLevel.Error);
                listenerSocket.Close();
                throw;
            }
        }

        private async Task ConnectionLoop()
        {
            Logger.Dbg("ConnectionManager: Starting connection loop");

            try
            {
                while (isRunning && !cancellationTokenSource.Token.IsCancellationRequested)
                {
                    try
                    {
                        // Check for pending connections without blocking
                        if (listenerSocket.Poll(1000, SelectMode.SelectRead)) // 1ms timeout
                        {
                            var clientSocket = listenerSocket.Accept();

                            // Configure client socket
                            clientSocket.NoDelay = true;
                            clientSocket.LingerState = new LingerOption(false, 0);

                            Logger.Dbg($"ConnectionManager: Accepted connection from {clientSocket.RemoteEndPoint}");

                            // Fire event on task pool to avoid blocking connection loop
                            var socket = clientSocket;
                            Task.Run(() =>
                            {
                                try
                                {
                                    OnNewConnection?.Invoke(socket);
                                }
                                catch (Exception eventEx)
                                {
                                    Logger.Log($"NewConnection event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                                }
                            });
                        }

                        // Small delay to prevent CPU spinning
                        await Task.Delay(1, cancellationTokenSource.Token);
                    }
                    catch (SocketException sockEx)
                    {
                        if (sockEx.SocketErrorCode == SocketError.Interrupted ||
                            sockEx.SocketErrorCode == SocketError.OperationAborted)
                        {
                            // Expected when shutting down
                            break;
                        }

                        Logger.Log($"ConnectionManager socket error: {sockEx.Message}", Logger.LogLevel.Error);

                        // Fire error event
                        Task.Run(() =>
                        {
                            try
                            {
                                OnConnectionError?.Invoke(sockEx);
                            }
                            catch (Exception eventEx)
                            {
                                Logger.Log($"ConnectionError event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                            }
                        });

                        // Brief pause before continuing
                        await Task.Delay(100, cancellationTokenSource.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when shutting down
            }
            catch (Exception ex)
            {
                Logger.Log($"ConnectionManager unexpected exception: {ex.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                Logger.Dbg("ConnectionManager: Connection loop ended");
            }
        }

        public void Dispose()
        {
            if (!isRunning) return;

            Logger.Dbg("ConnectionManager: Disposing");
            isRunning = false;

            try
            {
                cancellationTokenSource.Cancel();

                // Close listener to unblock any pending Accept calls
                listenerSocket.Close();

                // Wait for connection task to complete (with timeout)
                if (!connectionTask.Wait(2000))
                {
                    Logger.Log("ConnectionManager: Connection task did not complete within timeout", Logger.LogLevel.Warning);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"ConnectionManager.Dispose exception: {ex.Message}", Logger.LogLevel.Error);
            }
            finally
            {
                cancellationTokenSource.Dispose();
                Logger.Dbg("ConnectionManager: Disposed");
            }
        }
    }
}
