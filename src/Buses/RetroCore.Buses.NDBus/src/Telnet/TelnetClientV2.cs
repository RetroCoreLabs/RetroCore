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
    /// Phase 2 TelnetClient with dedicated Network I/O thread
    /// Eliminates blocking operations and provides true concurrency
    /// Inherits from TelnetBase for common functionality and consistent interface
    /// </summary>
    public class TelnetClientV2 : TelnetBase
    {
        private readonly string serverHost;
        private readonly int serverPort;
        private Socket? clientSocket;
        private NetworkIOThread? networkIO;
        private volatile bool isConnected;
        private volatile bool isDisposed;

        // Connection state events
        public delegate void Connected();
        public event Connected? OnConnected;

        public delegate void Disconnected();
        public event Disconnected? OnDisconnected;

        // Override TelnetBase property
        public override bool IsConnected => isConnected && networkIO != null;

        public TelnetClientV2(string host, int port)
        {
            serverHost = host ?? throw new ArgumentNullException(nameof(host));
            serverPort = port;
        }

        /// <summary>
        /// Connect to server and start dedicated I/O thread
        /// </summary>
        public bool TryConnect()
        {
            if (isDisposed || isConnected) return false;

            try
            {
                // Clean up any existing connection
                Disconnect();

                // Create and configure socket
                clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                clientSocket.NoDelay = true;
                clientSocket.LingerState = new LingerOption(false, 0);

                // Resolve server address
                IPAddress serverIP;
                if (serverHost == "localhost" || serverHost == "127.0.0.1")
                {
                    serverIP = IPAddress.Loopback;
                }
                else
                {
                    serverIP = IPAddress.Parse(serverHost);
                }

                var serverEndPoint = new IPEndPoint(serverIP, serverPort);

                // Connect to server
                clientSocket.Connect(serverEndPoint);

                if (clientSocket.Connected)
                {
                    Logger.Dbg($"TelnetClientV2: Connected to {serverEndPoint}");

                    // Create dedicated I/O thread
                    networkIO = new NetworkIOThread(clientSocket);
                    networkIO.OnDataReceived += HandleDataReceived;
                    networkIO.OnConnectionLost += HandleConnectionLost;

                    isConnected = true;

                    // Fire connection event
                    Task.Run(() =>
                    {
                        try
                        {
                            OnConnected?.Invoke();
                        }
                        catch (Exception eventEx)
                        {
                            Logger.Log($"OnConnected event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                        }
                    });

                    return true;
                }
                else
                {
                    Logger.Log("TelnetClientV2: Failed to connect to server", Logger.LogLevel.Error);
                    clientSocket.Close();
                    clientSocket = null;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.TryConnect exception: {ex.Message}", Logger.LogLevel.Error);

                if (clientSocket != null)
                {
                    clientSocket.Close();
                    clientSocket = null;
                }

                return false;
            }
        }

        /// <summary>
        /// Async connection method for non-blocking connection
        /// </summary>
        public async Task<bool> TryConnectAsync()
        {
            if (isDisposed || isConnected) return false;

            try
            {
                // Clean up any existing connection
                Disconnect();

                // Create and configure socket
                clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                clientSocket.NoDelay = true;
                clientSocket.LingerState = new LingerOption(false, 0);

                // Resolve server address
                IPAddress serverIP;
                if (serverHost == "localhost" || serverHost == "127.0.0.1")
                {
                    serverIP = IPAddress.Loopback;
                }
                else
                {
                    serverIP = IPAddress.Parse(serverHost);
                }

                var serverEndPoint = new IPEndPoint(serverIP, serverPort);

                // Connect to server asynchronously
                await clientSocket.ConnectAsync(serverEndPoint);

                if (clientSocket.Connected)
                {
                    Logger.Dbg($"TelnetClientV2: Connected to {serverEndPoint}");

                    // Create dedicated I/O thread
                    networkIO = new NetworkIOThread(clientSocket);
                    networkIO.OnDataReceived += HandleDataReceived;
                    networkIO.OnConnectionLost += HandleConnectionLost;

                    isConnected = true;

                    // Fire connection event
                    OnConnected?.Invoke();

                    return true;
                }
                else
                {
                    Logger.Log("TelnetClientV2: Failed to connect to server", Logger.LogLevel.Error);
                    clientSocket.Close();
                    clientSocket = null;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.TryConnectAsync exception: {ex.Message}", Logger.LogLevel.Error);

                if (clientSocket != null)
                {
                    clientSocket.Close();
                    clientSocket = null;
                }

                return false;
            }
        }

        /// <summary>
        /// No longer needed - all I/O is handled by dedicated thread
        /// Maintained for backward compatibility
        /// </summary>
        public override void Tick()
        {
            // Phase 2: This method is now a no-op since all operations are thread-driven
            // Maintained for backward compatibility with existing code
        }

        /// <summary>
        /// Send data using high-performance Channel communication
        /// </summary>
        // Override TelnetBase abstract method
        public override bool SendBytes(byte[] data)
        {
            if (isDisposed || !isConnected || networkIO == null || data == null || data.Length == 0)
                return false;

            try
            {
                // Non-blocking send via dedicated I/O thread
                networkIO.Send(data);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.SendBytes error: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        // Keep SendData for backward compatibility - calls base class implementation
        public new bool SendData(byte[] data)
        {
            return SendBytes(data);
        }

        /// <summary>
        /// Async send for high-throughput scenarios
        /// Override TelnetBase abstract method
        /// </summary>
        public override async Task<bool> SendBytesAsync(byte[] data)
        {
            if (isDisposed || !isConnected || networkIO == null || data == null || data.Length == 0)
                return false;

            try
            {
                await networkIO.SendAsync(data);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.SendBytesAsync error: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        // Keep SendDataAsync for backward compatibility
        public override async Task<bool> SendDataAsync(byte[] data)
        {
            return await SendBytesAsync(data);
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
            Logger.Dbg("TelnetClientV2: Connection lost");

            isConnected = false;

            // Clean up
            if (networkIO != null)
            {
                networkIO.Dispose();
                networkIO = null;
            }

            if (clientSocket != null)
            {
                clientSocket.Close();
                clientSocket = null;
            }

            // Fire disconnection event
            Task.Run(() =>
            {
                try
                {
                    OnDisconnected?.Invoke();
                }
                catch (Exception eventEx)
                {
                    Logger.Log($"OnDisconnected event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                }
            });
        }

        /// <summary>
        /// Disconnect from server and stop I/O thread
        /// </summary>
        public void Disconnect()
        {
            try
            {
                isConnected = false;

                networkIO?.Dispose();
                networkIO = null;

                if (clientSocket != null)
                {
                    if (clientSocket.Connected)
                    {
                        clientSocket.Shutdown(SocketShutdown.Both);
                    }
                    clientSocket.Close();
                    clientSocket = null;
                }

                Logger.Dbg("TelnetClientV2: Disconnected");
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.Disconnect exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        /// <summary>
        /// Backward compatibility method
        /// </summary>
        public void HangupConnection()
        {
            Disconnect();
        }

        // Override TelnetBase abstract method
        public override void Dispose()
        {
            if (isDisposed) return;
            isDisposed = true;

            try
            {
                Disconnect();
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetClientV2.Dispose exception: {ex.Message}", Logger.LogLevel.Error);
            }
        }
    }
}
