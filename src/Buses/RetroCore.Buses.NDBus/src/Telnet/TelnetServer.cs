//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


namespace RetroCore.Buses.NDBus.Telnet
{

    public class TelnetServer
    {

        IPEndPoint? localEP = null;
        internal Socket? listener = null;
        internal Socket? clientSocket = null;

        // Define the delegate and the event for efficient batch processing
        public delegate void ReceivedData(byte[] data, int length);
        public event ReceivedData? OnReceivedData;

        // Connection state change event
        public event Action<bool>? OnConnectionStateChanged;

        // Advanced optimization fields
        private readonly CircularBuffer sendBuffer = new CircularBuffer(8192);
        private readonly object sendLock = new object();
        private DateTime lastSendTime = DateTime.MinValue;
        private const int BATCH_THRESHOLD = 64; // Send immediately if buffer has this many bytes
        private const int BATCH_TIMEOUT_MS = 5; // Or send after this timeout


        /// <summary>
        /// Start a TelnetServer on the given port
        /// </summary>
        /// <param name="hostIP">Blank means listening on all IPAdresses.</param>
        /// <param name="port">What port to listen on</param>
        /// <returns></returns>
        public bool StartServer(string hostIP, int port)
        {
            if (hostIP.Equals("localhost")) hostIP = "";

            if (string.IsNullOrEmpty(hostIP))
            {
                localEP = new IPEndPoint(IPAddress.Any, port);
            }
            else
            {
                localEP = new IPEndPoint(IPAddress.Parse(hostIP), port);
            }

            if (localEP == null)
            {
                Logger.Dbg("Didnt find ip4 network");
                return false;
            }


            Logger.Dbg($"Network server listening on local address and port : {localEP.ToString()}");

            StartListen();


            return true;
        }

        /// <summary>True from StartServer until StopServer: the server wants its port open whenever it has no client.</summary>
        bool wantListening = false;

        /// <summary>When the port could last not be opened, so the next try waits a second.</summary>
        DateTime lastListenFailure = DateTime.MinValue;

        void StartListen()
        {
            Socket? newListener = null;
            try
            {
                wantListening = true;

                newListener = new Socket(localEP.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                newListener.Blocking = false;

                // Enable SO_REUSEADDR to allow rapid port reuse for tests
                newListener.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

                // Disable Nagle's Algorithm - gives us real-time responsiveness
                newListener.NoDelay = true;

                // Set LingerOption to send packets immediately without lingering
                newListener.LingerState = new LingerOption(false, 0);

                newListener.Bind(localEP);
                newListener.Listen(10);

                listener = newListener;
                lastListenFailure = DateTime.MinValue;
            }
            catch (Exception e)
            {
                // The port is not open: say so plainly, and leave no half-made listener behind
                // (TryAccept tries again once a second while the server has no client).
                Logger.Log($"TelnetServer: could not listen on {localEP}: {e.Message}", Logger.LogLevel.Error);
                try { newListener?.Close(); } catch (Exception) { }
                listener = null;
                lastListenFailure = DateTime.Now;
            }
        }


        /// <summary>
        /// Stop the server: drop the connected client and close the listening socket, so the port is
        /// free again. Before this existed nothing could close the listener; with SO_REUSEADDR set, a
        /// later server on the same port bound next to the old one, and Windows could hand the new
        /// connection to the old, unpolled listener (the Telnet tests then received 0 bytes).
        /// </summary>
        public void StopServer()
        {
            wantListening = false;
            RemoveConnection();
            StopListening();
        }

        void StopListening()
        {
            try
            {
                if (listener != null)
                {
                    listener.Close();
                    listener = null;
                }

            }
            catch (Exception ex)
            {
                Logger.Dbg($"StopListening, exception {ex.ToString()}");
            }
        }

        /// <summary>
        /// Clock ticker. Must be called quite often to make sure that data is sent/received and new connections are allowed
        /// But not to often, as this will take a few microseconds to a milisecond to process.
        /// </summary>

        public void ClockTick()
        {
            TryAccept();

            //if (connectionStates.Count > 0)
            {
                // Try adaptive batching send
                bool shouldSend = false;
                lock (sendLock)
                {
                    if (sendBuffer.AvailableToRead > 0)
                    {
                        // Send immediately if buffer is full enough or timeout reached
                        shouldSend = sendBuffer.AvailableToRead >= BATCH_THRESHOLD ||
                                    (lastSendTime != DateTime.MinValue &&
                                     DateTime.Now.Subtract(lastSendTime).TotalMilliseconds >= BATCH_TIMEOUT_MS);
                    }
                }

                if (shouldSend)
                {
                    lock (sendLock)
                    {
                        if (!FlushSendBuffer())
                        {
                            RemoveConnection();
                            return;
                        }
                    }
                }

                //TrySend();
                if (!TryReceive())
                    RemoveConnection();
            }
        }

        public bool SendByte(byte data)
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;

            lock (sendLock)
            {
                try
                {
                    sendBuffer.Write(data);
                    if (lastSendTime == DateTime.MinValue)
                        lastSendTime = DateTime.Now;
                    return true;
                }
                catch (InvalidOperationException)
                {
                    // Buffer overflow - try to flush and retry
                    return FlushSendBuffer() && SendByte(data);
                }
            }
        }

        public bool SendBytes(byte[] data)
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;
            if (data == null || data.Length == 0) return true;

            lock (sendLock)
            {
                try
                {
                    sendBuffer.Write(data);
                    if (lastSendTime == DateTime.MinValue)
                        lastSendTime = DateTime.Now;
                    return true;
                }
                catch (InvalidOperationException)
                {
                    // Buffer overflow - try to flush and retry
                    return FlushSendBuffer() && SendBytes(data);
                }
            }
        }

        public bool SendBytes(ReadOnlySpan<byte> data)
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;
            if (data.IsEmpty) return true;

            lock (sendLock)
            {
                try
                {
                    sendBuffer.Write(data);
                    if (lastSendTime == DateTime.MinValue)
                        lastSendTime = DateTime.Now;
                    return true;
                }
                catch (InvalidOperationException)
                {
                    // Buffer overflow - try to flush and retry
                    return FlushSendBuffer() && SendBytes(data);
                }
            }
        }

        private bool FlushSendBuffer()
        {
            if (clientSocket == null || !clientSocket.Connected) return false;

            try
            {
                if (sendBuffer.AvailableToRead > 0)
                {
                    byte[] pooledBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(sendBuffer.AvailableToRead, 4096));
                    try
                    {
                        int bytesToSend = sendBuffer.Read(pooledBuffer, 0, Math.Min(sendBuffer.AvailableToRead, pooledBuffer.Length));
                        if (bytesToSend > 0)
                        {
                            int len = clientSocket.Send(pooledBuffer, 0, bytesToSend, SocketFlags.None);
                            if (len < bytesToSend)
                            {
                                // Partial send - put remaining bytes back
                                sendBuffer.WriteToFront(pooledBuffer, len, bytesToSend - len);
                                return false;
                            }
                            else
                            {
                                // Successful send - reset timer
                                lastSendTime = sendBuffer.AvailableToRead > 0 ? DateTime.Now : DateTime.MinValue;
                                return true;
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(pooledBuffer);
                    }
                }
                return true;
            }
            catch (SocketException sox)
            {
                Logger.Dbg($"Unexpected SocketException in FlushSendBuffer: {sox.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Unexpected Exception in FlushSendBuffer: {ex.Message}");
                return false;
            }
        }
        int receivedBytes;


        byte[] receiveBuf = new byte[1024];
        private bool TryReceive()
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;

            try
            {
                if (clientSocket.Poll(1000, SelectMode.SelectError))
                {
                    return false;
                }

                if (clientSocket.Poll(1000, SelectMode.SelectRead))
                {
                    int avail = clientSocket.Available;
                    if (avail == 0) return false; // the client has disconneced
                    if (avail > 0)
                    {
                        if (avail > receiveBuf.Length)
                            avail = receiveBuf.Length;

                        int len = clientSocket.Receive(receiveBuf, 0, avail, SocketFlags.None);

                        this.receivedBytes += len;

                        if (len == 0) return false; // the client has disconneced



                        if (len > 0)
                        {
                            // ✅ PHASE 1: IMMEDIATE EVENT DISPATCH
                            // Fire event immediately when network data arrives - no more delays!
                            FireOnReceivedDataEvent(receiveBuf, len);
                            return true;
                        }
                    }
                }

                return true;
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode != SocketError.WouldBlock)
                {
                    Logger.Dbg("SocketException in tryReceive " + e.ToString());
                    return true; // allow this without disconnecting (?)
                }

            }


            catch (Exception ex)
            {

                Logger.Dbg("Exception in TryReceive " + ex.ToString()); ;
            }


            return false;
        }

        /// <summary>
        /// Disconnect client
        /// </summary>
        /// <param name="connection"></param>
        private void RemoveConnection()
        {
            if (clientSocket != null)
            {
                try
                {
                    clientSocket.Disconnect(false);
                    clientSocket.Close();

                }
                catch (Exception ex)
                {
                    Logger.Dbg($"Unexpected in RemoveConnection: {ex.Message}");
                }

                clientSocket.Dispose();
                clientSocket = null;

                lock (sendLock)
                {
                    sendBuffer.Clear();
                    lastSendTime = DateTime.MinValue;
                }

                Logger.Log($"TelnetServer: the client on {localEP} is gone", Logger.LogLevel.Device);

                // Fire connection lost event
                OnConnectionStateChanged?.Invoke(false);

                // The line is free again: open the port for the next client (it was closed while
                // this one was served, see TryAccept). Not after StopServer.
                if (wantListening && listener == null)
                {
                    StartListen();
                }
            }
        }


        private void TryAccept()
        {
            try
            {
                // No client and no listener although the server is running: the port could not be
                // opened again after the last client left. Try again, at most once a second.
                if (listener == null && clientSocket == null && wantListening
                    && DateTime.Now.Subtract(lastListenFailure).TotalMilliseconds >= 1000)
                {
                    StartListen();
                }

                if ((listener != null) && (clientSocket == null))
                {
                    if (listener.Poll(1000, SelectMode.SelectRead))
                    {
                        clientSocket = listener.Accept();

                        // Configure accepted client socket for immediate packet transmission
                        clientSocket.NoDelay = true;
                        clientSocket.LingerState = new LingerOption(false, 0);

                        // Find a peer that went away without closing (power off, cable out): see TcpKeepAlive.
                        TcpKeepAlive.Enable(clientSocket);

                        // ONE client per line. The port is closed while this client is served, so a
                        // second client is refused by the operating system at once and never believes
                        // it is connected. Until 2026-12-23 the port stayed open: Windows completed a
                        // second connection by itself (listen backlog), that client saw "connected" and
                        // sent into a socket nobody read, and everything it had sent was delivered in one
                        // burst when the first client left - an hour of SINTRAN link-start frames (3525
                        // SABM) from D103 reached D100 at once behind an ESP32 gateway that had connected
                        // first, and left the link half up. A real line has one far end, and loses what
                        // is sent while it is not connected. Closing the listener also resets any
                        // connection already waiting in the backlog.
                        StopListening();

                        Logger.Log($"TelnetServer: client {clientSocket.RemoteEndPoint} connected on {localEP}; the port is closed to others until it leaves", Logger.LogLevel.Device);

                        // Fire connection established event
                        OnConnectionStateChanged?.Invoke(true);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Dbg("Exception in TryAccept " + ex.ToString());
            }
        }

        /// <summary>
        /// ✅ PHASE 1: Immediate event dispatch with proper isolation
        /// Fire events immediately when data arrives - no more Tick() delays!
        /// </summary>
        private void FireOnReceivedDataEvent(byte[] data, int length)
        {
            if (OnReceivedData == null) return;

            // Option 1: Immediate dispatch (fastest, but event handler delays affect network)
            try
            {
                OnReceivedData.Invoke(data, length);
            }
            catch (Exception eventEx)
            {
                // Log event handler exception but don't let it crash the server
                Logger.Dbg($"TelnetServer OnReceivedData event handler exception: {eventEx.Message}");
            }

            // Option 2: Async dispatch (slightly slower but isolates event handlers)
            // Uncomment this and comment above for complete isolation:
            /*
			Task.Run(() =>
			{
				try
				{
					OnReceivedData.Invoke(data, length);
				}
				catch (Exception eventEx)
				{
					Logger.Dbg($"TelnetServer OnReceivedData event handler exception: {eventEx.Message}");
				}
			});
			*/
        }
    }
}


