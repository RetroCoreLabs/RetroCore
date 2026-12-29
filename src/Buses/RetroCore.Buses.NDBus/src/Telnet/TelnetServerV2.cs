//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    /// <summary>
    /// Phase 2 TelnetServer with dedicated Network I/O and Connection Manager threads
    /// Eliminates blocking operations from main thread and provides true concurrency
    /// Inherits from TelnetBase for common functionality and consistent interface
    /// </summary>
    public class TelnetServerV2 : TelnetBase
    {
        private ConnectionManager? connectionManager;
        private NetworkIOThread? networkIO;
        private Socket? clientSocket;       // the connection networkIO works on; closed by this class
        private volatile bool isDisposed;

        // Connection state events
        public delegate void ClientConnected();
        public event ClientConnected? OnClientConnected;

        public delegate void ClientDisconnected();
        public event ClientDisconnected? OnClientDisconnected;

        public bool IsListening => connectionManager?.IsListening ?? false;
        public bool HasClient => networkIO != null;

        // Override TelnetBase property
        public override bool IsConnected => HasClient;

        /// <summary>
        /// Start server with dedicated threads for connection and I/O management
        /// </summary>
        public bool StartServer(string hostIP, int port)
        {
            if (isDisposed) return false;

            try
            {
                // Normalize host IP
                if (hostIP.Equals("localhost")) hostIP = "";

                IPEndPoint localEP;
                if (string.IsNullOrEmpty(hostIP))
                {
                    localEP = new IPEndPoint(IPAddress.Any, port);
                }
                else
                {
                    localEP = new IPEndPoint(IPAddress.Parse(hostIP), port);
                }

                // Create connection manager with dedicated thread
                connectionManager = new ConnectionManager(localEP);
                connectionManager.OnNewConnection += HandleNewConnection;
                connectionManager.OnConnectionError += HandleConnectionError;

                Logger.Dbg($"TelnetServerV2: Started listening on {localEP}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetServerV2: Failed to start server: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        /// <summary>
        /// No longer needed - connections are handled automatically by dedicated threads
        /// Maintained for backward compatibility
        /// </summary>
        public override void ClockTick()
        {
            // Phase 2: This method is now a no-op since all operations are thread-driven
            // Maintained for backward compatibility with existing code
        }

        /// <summary>
        /// Send single byte - uses high-performance Channel communication
        /// </summary>
        public override bool SendByte(byte data)
        {
            return SendBytes(new byte[] { data });
        }

        /// <summary>
        /// Send byte array - uses high-performance Channel communication
        /// Override TelnetBase abstract method
        /// </summary>
        public override bool SendBytes(byte[] data)
        {
            if (isDisposed || networkIO == null || data == null || data.Length == 0)
                return false;

            try
            {
                // Non-blocking send via dedicated I/O thread
                networkIO.Send(data);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetServerV2.SendBytes error: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        /// <summary>
        /// Async send for high-throughput scenarios
        /// Override TelnetBase abstract method
        /// </summary>
        public override async Task<bool> SendBytesAsync(byte[] data)
        {
            if (isDisposed || networkIO == null || data == null || data.Length == 0)
                return false;

            try
            {
                await networkIO.SendAsync(data);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetServerV2.SendBytesAsync error: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        private void HandleNewConnection(Socket clientSocket)
        {
            try
            {
                Logger.Dbg($"TelnetServerV2: New client connection from {clientSocket.RemoteEndPoint}");

                // Dispose existing connection if any
                if (networkIO != null)
                {
                    networkIO.Dispose();
                    networkIO = null;
                }
                CloseClientSocket();

                // Create dedicated I/O thread for this client
                networkIO = new NetworkIOThread(clientSocket);
                this.clientSocket = clientSocket;
                networkIO.OnDataReceived += HandleDataReceived;
                networkIO.OnConnectionLost += HandleConnectionLost;

                // Fire connection event
                Task.Run(() =>
                {
                    try
                    {
                        OnClientConnected?.Invoke();
                    }
                    catch (Exception eventEx)
                    {
                        Logger.Log($"OnClientConnected event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                    }
                });
            }
            catch (Exception ex)
            {
                Logger.Log($"HandleNewConnection exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        private void HandleConnectionError(Exception exception)
        {
            Logger.Log($"TelnetServerV2: Connection manager error: {exception.Message}", Logger.LogLevel.Error);
        }

        private void HandleDataReceived(byte[] data, int length)
        {
            // Hand the data on here, on NetworkIOThread's receive loop, one piece at a time: that
            // keeps the bytes in the order they arrived. (Until 2026-12-23 this used
            // FireOnReceivedDataEvent, which goes through Task.Run and does not keep the order.)
            // The array is a copy made for this call, and a handler's exception is caught there.
            FireOnReceivedDataEventImmediate(data, length);
        }

        private void HandleConnectionLost()
        {
            Logger.Dbg("TelnetServerV2: Client connection lost");

            // Clean up network I/O
            if (networkIO != null)
            {
                networkIO.Dispose();
                networkIO = null;
            }
            CloseClientSocket();

            // Fire disconnection event
            Task.Run(() =>
            {
                try
                {
                    OnClientDisconnected?.Invoke();
                }
                catch (Exception eventEx)
                {
                    Logger.Log($"OnClientDisconnected event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                }
            });
        }

        /// <summary>
        /// Stop listening and disconnect all clients
        /// </summary>
        public void StopListening()
        {
            try
            {
                connectionManager?.Dispose();
                connectionManager = null;

                networkIO?.Dispose();
                networkIO = null;
                CloseClientSocket();

                Logger.Dbg("TelnetServerV2: Stopped listening");
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetServerV2.StopListening exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        // Closes the connection of the client that was last accepted. NetworkIOThread only stops its
        // loops: the socket belongs to the one that made it, and until 2026-12-29 nobody closed it,
        // so the other side never saw the line go down.
        private void CloseClientSocket()
        {
            System.Threading.Interlocked.Exchange(ref clientSocket, null)?.Dispose();
        }

        // Override TelnetBase abstract method
        public override void Dispose()
        {
            if (isDisposed) return;
            isDisposed = true;

            try
            {
                StopListening();
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetServerV2.Dispose exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }
    }
}
