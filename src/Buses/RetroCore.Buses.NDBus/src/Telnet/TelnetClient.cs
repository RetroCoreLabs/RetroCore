//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    public class TelnetClient
    {

        public delegate void ClientEventMsg(string msg);
        public event ClientEventMsg? OnClientEventMsg;

        // Connection state change event
        public event Action<bool>? OnConnectionStateChanged;

        private TcpClient? client;
        public Socket clientSocket = null;

        // Define the delegate and the event for efficient batch processing
        public delegate void ReceivedData(byte[] data, int length);
        public event ReceivedData? OnReceivedData;
        private readonly CircularBuffer sendBuffer = new CircularBuffer(8192);
        private readonly object sendLock = new object();
        private readonly SemaphoreSlim sendTrigger = new SemaphoreSlim(0, 1); // Binary semaphore
        private const int BATCH_THRESHOLD = 64; // Send immediately if buffer has this many bytes
        private const int BATCH_TIMEOUT_MS = 5; // Or send after this timeout
        bool isConnected = false;

        string _host = "";
        int _port = 0;

        public TelnetClient(string host, int port)
        {
            _host = host;
            _port = port;
        }


        /// <summary>
        /// Internal helper function to send messages from the client to the host
        /// </summary>
        /// <param name="msg"></param>
        void SendClientEventMsg(string msg)
        {
            if (OnClientEventMsg != null)
            {
                OnClientEventMsg?.Invoke(msg);
            }
            else
            {
                Logger.Dbg(msg);
            }

        }

        public bool TryConnect()
        {
            if (_port == 0)
            {
                return false;
            }

            try
            {
                client = new TcpClient();
                client.Connect(_host, _port);

                clientSocket = client.GetStream().Socket;

                // Disable Nagle's Algorithm for real-time responsiveness
                clientSocket.NoDelay = true;

                // Set LingerOption to send packets immediately without lingering
                clientSocket.LingerState = new LingerOption(false, 0);

                // Find a peer that went away without closing (power off, cable out): see TcpKeepAlive.
                TcpKeepAlive.Enable(clientSocket);

                isConnected = true;

                SendClientEventMsg($"Connected successfully to {_host}:{_port}");
                OnConnectionStateChanged?.Invoke(isConnected);
                return true;
            }
            catch (Exception e)
            {
                // log silent?
                // SendClientEventMsg("An error occurred during connection initialization: " + e.Message);

            }

            return false;
        }
        public void HangupConnection()
        {
            try
            {
                clientSocket = null;
                client?.Close();
                client?.Dispose();
                client = null;
                isConnected = false;

                lock (sendLock)
                {
                    sendBuffer.Clear();
                }

                // Reset semaphore state
                while (sendTrigger.CurrentCount > 0)
                    sendTrigger.Wait(0);

                SendClientEventMsg($"Disconnected!");
                OnConnectionStateChanged?.Invoke(false);
            }
            catch (Exception e)
            {
                SendClientEventMsg("An error occurred during connection hangup: " + e.Message);
            }
        }

        /// <summary>
        /// Queue up data to be sent
        /// </summary>
        /// <param name="text"></param>
        /// <returns></returns>
        public void SendData(string text)
        {
            if (isConnected && !string.IsNullOrEmpty(text))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                SendData(bytes);
            }
        }

        public void SendData(char c)
        {
            SendData((byte)c);
        }

        public void SendData(byte b)
        {
            if (!isConnected) return;

            bool shouldTrigger = false;
            lock (sendLock)
            {
                sendBuffer.Write(b);
                // Trigger immediate send if buffer reaches threshold
                shouldTrigger = sendBuffer.AvailableToRead >= BATCH_THRESHOLD;
            }

            if (shouldTrigger)
            {
                // Non-blocking trigger - if already triggered, this is ignored
                sendTrigger.Release();
            }
        }

        public void SendData(byte[] data)
        {
            if (!isConnected || data == null || data.Length == 0) return;

            bool shouldTrigger = false;
            lock (sendLock)
            {
                sendBuffer.Write(data);
                // Trigger immediate send for any bulk data
                shouldTrigger = true;
            }

            if (shouldTrigger)
            {
                sendTrigger.Release();
            }
        }

        public void SendData(ReadOnlySpan<byte> data)
        {
            if (!isConnected || data.IsEmpty) return;

            bool shouldTrigger = false;
            lock (sendLock)
            {
                sendBuffer.Write(data);
                // Trigger immediate send for any bulk data
                shouldTrigger = true;
            }

            if (shouldTrigger)
            {
                sendTrigger.Release();
            }
        }



        public void Tick()
        {
            if (!isConnected)
            {
                TryConnect(); // No more DateTime polling - just try on each tick
            }

            if (isConnected)
            {
                if (ExecuteTcpTrySendReceive() == false)
                {
                    HangupConnection();
                }
            }
        }

        /// <summary>
        /// Send and receive data.
        /// If it returns false, the TCP connection has been closed
        /// </summary>
        /// <returns></returns>
        bool ExecuteTcpTrySendReceive()
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;

            byte[] receiveBuf = new byte[1024];

            try
            {
                if (clientSocket.Poll(1000, SelectMode.SelectError))
                {
                    return false;
                }


                // Try to recive
                if (clientSocket.Poll(1000, SelectMode.SelectRead))
                {
                    int avail = clientSocket.Available;
                    if (avail == 0) return false; // the client has disconneced
                    if (avail > 0)
                    {
                        if (avail > receiveBuf.Length)
                            avail = receiveBuf.Length;

                        int len = clientSocket.Receive(receiveBuf, 0, avail, SocketFlags.None);

                        if (len > 0)
                        {
                            // ✅ PHASE 1: IMMEDIATE EVENT DISPATCH
                            // Fire event immediately when network data arrives - no more delays!
                            FireOnReceivedDataEvent(receiveBuf, len);
                        }
                    }
                }

                // Try to send - check if triggered or if we have data that needs timeout send
                if (sendTrigger.Wait(0)) // Non-blocking check
                {
                    // Triggered by data arrival - send immediately
                    TrySendBufferedData();
                }
                else
                {
                    // No immediate trigger - check if any data needs timeout-based sending
                    lock (sendLock)
                    {
                        if (sendBuffer.AvailableToRead > 0)
                        {
                            // For now, send on every tick if data is present
                            // In a real implementation, you'd track time since last data arrival
                            TrySendBufferedData();
                        }
                    }
                }



                return true;
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode != SocketError.WouldBlock)
                {
                    SendClientEventMsg("SocketException in tryReceive " + e.ToString());
                    return true; // allow this without disconnecting (?)
                }

            }
            catch (Exception ex)
            {

                SendClientEventMsg("Exception in tryReceive " + ex.ToString());
                return false;
            }

            return false;
        }

        private bool TrySendBufferedData()
        {
            lock (sendLock)
            {
                if (sendBuffer.AvailableToRead > 0 && clientSocket != null && clientSocket.Connected)
                {
                    byte[] pooledBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(sendBuffer.AvailableToRead, 4096));
                    try
                    {
                        int bytesToSend = sendBuffer.Read(pooledBuffer, 0, Math.Min(sendBuffer.AvailableToRead, pooledBuffer.Length));
                        if (bytesToSend > 0)
                        {
                            int len = clientSocket.Send(pooledBuffer, 0, bytesToSend, SocketFlags.None);
                            if (len < 0) return false;

                            if (len < bytesToSend)
                            {
                                // Partial send - put remaining bytes back
                                sendBuffer.WriteToFront(pooledBuffer, len, bytesToSend - len);
                                // Trigger another send attempt for remaining data
                                sendTrigger.Release();
                                return false;
                            }

                            return true;
                        }
                    }
                    catch (SocketException)
                    {
                        return false;
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(pooledBuffer);
                    }
                }
            }
            return true;
        }

        public void Dispose()
        {
            HangupConnection();
            sendTrigger?.Dispose();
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
                // Log event handler exception but don't let it crash the client
                SendClientEventMsg($"TelnetClient OnReceivedData event handler exception: {eventEx.Message}");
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
					SendClientEventMsg($"TelnetClient OnReceivedData event handler exception: {eventEx.Message}");
				}
			});
			*/
        }

    }

#if _sample_
	static void Main(string[] args)
	{
		TelnetClient telnetClient = new TelnetClient();
		telnetClient.InitConnection("example.com", 23);

		// Subscribe to the CharReceived event
		telnetClient.CharReceived += (receivedChar) =>
		{
			Console.Write(receivedChar);
		};

		// Continuously read user input and send it
		while (true)
		{
			char userInputChar = (char)Console.Read();
			telnetClient.sendData(userInputChar);
		}
	}
#endif
}
