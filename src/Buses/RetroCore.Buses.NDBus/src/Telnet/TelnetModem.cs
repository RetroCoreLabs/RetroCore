//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    public class TelnetModem : IModem
    {
        private TelnetModemWorkerThread? workerThread;
        private readonly CircularBuffer sendBuffer = new CircularBuffer(16384); // Larger buffer for modem
        private readonly CircularBuffer receiveBuffer = new CircularBuffer(16384);
        private readonly object sendLock = new object();
        private readonly object receiveLock = new object();
        private CancellationTokenSource cancellationTokenSource;


        // Events using shared delegate types from IModem
        public event ReceivedDataDelegate? OnReceivedData;

        public event PinChangedDelegate? OnDataSetReady; // DSR (From host to modem)
        public event PinChangedDelegate? OnRequestToSend; //RTS or RQTS (Request to Send, from host to modem)
        public event PinChangedDelegate? OnDataTerminalReady; //DTR (From modem to host)
        public event PinChangedDelegate? OnRingIndicator; //RI (Incoming call, from modem to host)
        public event PinChangedDelegate? OnSignalDetector; //SD (Carrier signal lost, from modem to host)
        public event PinChangedDelegate? OnClearToSend; //CTS or RFS (Ready for Sending, from modem to host)
        public event PinChangedDelegate? OnConnected;


        /// <summary>
        /// The Ring Indicator (RI), designated as CCITT circuit 125
        /// Signals that an incoming call is being detected by the DCE.
        /// </summary>
        public bool RingIndicator { get; private set; } = false;

        /// <summary>
        /// The Data Set Ready (DSR) signal, also referred to as CCITT circuit 107 or the "I" signal in X.21 interfaces
        /// indicates that the Data Communication Equipment (such as a modem) is powered on and ready to communicate.
        /// </summary>
        public bool DataSetReady { get; private set; } = false;

        /// <summary>
        /// CCITT circuit 109 - SD
        /// The SD value changes from high to low (1 to 0) when the carrier signal is no longer detected.
        /// Here: on while the TCP connection is there, off when it is lost (see SetConnected).
        /// </summary>
        public bool SignalDetector { get; private set; } = false;

        /// <summary>
        /// The DTR signal is sent from the Data Terminal Equipment (DTE), such as a computer or terminal,
        /// to the Data Communication Equipment (DCE), like a modem.
        /// It indicates that the DTE is powered on and ready to establish or maintain a communication link.
        /// </summary>
        private bool DataTerminalReady { get; set; } = false;

        /// <summary>
        /// Clear To Send (CTS) (Also known as ReadyForSending/RFS) - also referred to as CCITT Circuit 105
        ///
        /// The CTS signal is sent by the Data Communication Equipment (DCE), such as a modem,
        /// back to the Data Terminal Equipment (DTE), such as a computer or terminal, to indicate that it is ready to receive data.
        /// </summary>
        public bool ClearToSend { get; internal set; } = false;

        /// <summary>
        /// Request To Send (RTS) - also referred to as CCITT Circuit 106
        /// 
        /// In systems with flow control, RTS is used to request permission to transmit data,
        /// helping to prevent data collisions and ensuring that both devices are synchronized before sending information.
        /// </summary>
        public bool RequestToSend { get; internal set; } = false;






        // CCITT circuit 106 RequestToSend (RTS) - RQTS in HDLC ?
        // RQTS is a combined signal in the HDLC
        // * In maintenance mode its set to HIGH
        // * When not in maintenance mode, its an output from a 3-pin NOR
        //     RQTS =~(
        //		   ~SD  // Negated Signal Detector
        //		| TransmitterActive from MPCC or programmed RQTS (OCW6)
        //      | OCW bit 5 (Full Duplex)
        //    )
        // CCITT circuit 105 ClearToSend (CTS) - RFS (Ready for Sending) in HDLC ? Change latches with read of Output Staus register (OSR)
        // Change in RFS triggers IRQ 12 if OCW bit 7 is set

        public TelnetModem()
        {
            cancellationTokenSource = new CancellationTokenSource();
        }


        /// <summary>
        /// Set the connection state
        /// </summary>
        /// <param name="state"></param>
        private void SetConnected(bool state)
        {
            // Whatever is still waiting in the send buffer when the line goes up or down was sent while nobody was
            // there (or to a peer that has gone). A real line loses it. Until 2026-11-17 it was kept and delivered on
            // the next connection: SINTRAN's HDLC driver retrying its X.25 link start (LAPB SABM) into an unconnected
            // line made the switch that connected later see dozens of link starts at once and reset the link 77 times
            // in one second.
            lock (sendLock)
            {
                byte[] discard = new byte[1024];
                while (sendBuffer.AvailableToRead > 0)
                {
                    sendBuffer.Read(discard, 0, discard.Length);
                }
            }

            IsConnected = state;

            // The carrier (signal detector, CCITT 109) is the far end's signal on the line: it is there while
            // the TCP connection is, and gone when the connection is. Until 2026-12-23 it was switched on once
            // in StartModem and never off again, so a card (and SINTRAN behind it) could not see the line drop.
            // Carrier changes before "connected" is reported, so a listener that reads the pins in its
            // OnConnected handler already sees the new carrier.
            SetSI(state);

            OnConnected?.Invoke(state);
        }

        /// <summary>
        /// Are we connected to anything
        /// </summary>
        public bool IsConnected { get; private set; } = false;


        /// <summary>
        /// Host sets DTR info to the modem/DCE.
        /// DCS (modem) responds by setting DataSetReady/DSR 
        /// </summary>
        /// <param name="pinValue">Pin value</param>
        public void SetDTR(bool pinValue)
        {
            if (pinValue != DataTerminalReady)
            {
                DataTerminalReady = pinValue;
                OnDataTerminalReady?.Invoke(pinValue);
            }
        }


        /// <summary>		
        /// Change the DSR as a response to change in the DTR
        /// (INTERNAL)
        /// TODO: Maybe set it at startup to indicate we are ready?
        /// </summary>
        /// <param name="pinValue"></param>
        public void SetDSR(bool pinValue)
        {
            if (pinValue != DataSetReady)
            {
                DataSetReady = pinValue;
                OnDataSetReady?.Invoke(pinValue);
            }
        }

        /// <summary>
        /// Set Ring Indicator (RI)
        /// TODO: WHen ? Unsure when to set this... Maybe when incomming tcp?
        /// </summary>
        /// <param name="pinValue"></param>
        private void SetRI(bool pinValue)
        {
            if (pinValue != RingIndicator)
            {
                RingIndicator = pinValue;
                OnRingIndicator?.Invoke(pinValue);
            }
        }

        /// <summary>
        /// Set Signal Detector (SI)
        /// On while there is a TCP connection, off while there is none (called from SetConnected).
        /// </summary>
        /// <param name="pinValue"></param>
        private void SetSI(bool pinValue)
        {
            if (pinValue != SignalDetector)
            {
                SignalDetector = pinValue;
                OnSignalDetector?.Invoke(pinValue);
            }
        }


        /// <summary>
        /// Set Clear To Send (CTS)
        /// Input from other host. Our output is RQTS/RTS (Request To Send)
        /// </summary>
        /// <param name="pinValue"></param>
        public void SetCTS(bool pinValue)
        {
            if (pinValue != ClearToSend)
            {
                ClearToSend = pinValue;
                OnClearToSend?.Invoke(pinValue);
            }
        }


        /// <summary>
        /// Set Request To Send (RTS, or HDLC RQTS) - also referred to as CCITT Circuit 106
        /// Output to other host. The output will go to input signal CTS (Clear to Send)
        /// </summary>
        /// <param name="pinValue"></param>
        public void SetRTS(bool pinValue)
        {
            if (pinValue != ClearToSend)
            {
                RequestToSend = pinValue;
                OnRequestToSend?.Invoke(pinValue);
            }
        }

        public bool StartModem(bool isServer, string hostname, int port)
        {
            try
            {
                Logger.Log($"TELNET_MODEM: StartModem called - isServer={isServer}, hostname={hostname}, port={port}", Logger.LogLevel.Device);

                if (workerThread == null)
                {
                    Logger.Log($"TELNET_MODEM: Creating TelnetModemWorkerThread", Logger.LogLevel.Device);
                    workerThread = new TelnetModemWorkerThread(sendBuffer, receiveBuffer, sendLock, receiveLock, isServer, hostname, port, cancellationTokenSource.Token);
                    // Subscribe to worker thread events
                    workerThread.OnReceivedData += (data, length) => FireOnReceivedDataEvent(data, length);
                    workerThread.OnConnectionStateChanged += (connected) => SetConnected(connected);
                    Logger.Log($"TELNET_MODEM: Starting worker thread", Logger.LogLevel.Device);
                    workerThread.Start();

                    //SetRI(true);
                    //SetDTR(true);//

                    // Auto set DSR (modem is always ready)
                    SetDSR(true);

                    // The carrier (signal detector) is NOT set here: it follows the TCP connection, see
                    // SetConnected. (It was set here, "always carrier", until 2026-12-23.)

                    Logger.Log($"TELNET_MODEM: StartModem completed successfully", Logger.LogLevel.Device);
                    return true;
                }
                else
                {
                    Logger.Log($"TELNET_MODEM: Worker thread already exists", Logger.LogLevel.Device);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"StartModem, unexpected {ex.ToString()}", Logger.LogLevel.Device);
                Stop();
            }

            return false;
        }
        public void Tick()
        {
            // ✅ PHASE 1: SIMPLIFIED TICK - NO MORE BUFFERING DELAYS
            // Events are now fired immediately when data arrives!
            // This method is kept for backward compatibility but does minimal work
            try
            {
                // Only process any remaining buffered data for backward compatibility
                // In Phase 2, this will be eliminated entirely
                lock (receiveLock)
                {
                    if (receiveBuffer.AvailableToRead > 0)
                    {
                        // Legacy support: process any data that might still be in buffer
                        int bytesToProcess = Math.Min(receiveBuffer.AvailableToRead, 64);
                        byte[] tempBuffer = ArrayPool<byte>.Shared.Rent(bytesToProcess);
                        try
                        {
                            int bytesRead = receiveBuffer.Read(tempBuffer, 0, bytesToProcess);
                            if (bytesRead > 0)
                            {
                                FireOnReceivedDataEvent(tempBuffer, bytesRead);
                            }
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(tempBuffer);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetModem.Tick critical exception: {ex.ToString()}", Logger.LogLevel.Device);
            }
        }
        public void SendByte(byte value)
        {
            if (workerThread == null) return; //wops.. you need to start the Modem first

            // Nobody on the line: the byte is lost, as on a real cable (see SetConnected).
            if (!IsConnected) return;

            lock (sendLock)
            {
                try
                {
                    sendBuffer.Write(value);
                    workerThread.WakeUp(); // Signal worker thread that there's data to send
                }
                catch (InvalidOperationException)
                {
                    // Buffer full - this is a critical condition for modem operation
                    Logger.Log("TelnetModem send buffer overflow", Logger.LogLevel.Device);
                }
            }
        }

        public void SendBytes(byte[]? data)
        {
            if (workerThread == null || data == null || data.Length == 0) return;

            // Nobody on the line: the bytes are lost, as on a real cable (see SetConnected).
            if (!IsConnected) return;

            lock (sendLock)
            {
                try
                {
                    Logger.Log($"TELNET_MODEM: SendBytes called with {data.Length} bytes", Logger.LogLevel.Device);
                    sendBuffer.Write(data);
                    Logger.Log($"TELNET_MODEM: After write, buffer has {sendBuffer.AvailableToRead} bytes", Logger.LogLevel.Device);
                    workerThread.WakeUp(); // Signal worker thread that there's data to send
                }
                catch (InvalidOperationException)
                {
                    Logger.Log($"TelnetModem send buffer overflow, attempted {data.Length} bytes", Logger.LogLevel.Device);
                }
            }
        }

        public void SendBytes(ReadOnlySpan<byte> data)
        {
            if (workerThread == null || data.IsEmpty) return;

            // Nobody on the line: the bytes are lost, as on a real cable (see SetConnected).
            if (!IsConnected) return;

            lock (sendLock)
            {
                try
                {
                    Logger.Log($"TELNET_MODEM: SendBytes called with {data.Length} bytes", Logger.LogLevel.Device);
                    sendBuffer.Write(data);
                    Logger.Log($"TELNET_MODEM: After write, buffer has {sendBuffer.AvailableToRead} bytes", Logger.LogLevel.Device);
                    workerThread.WakeUp(); // Signal worker thread that there's data to send
                }
                catch (InvalidOperationException)
                {
                    Logger.Log($"TelnetModem send buffer overflow, attempted {data.Length} bytes", Logger.LogLevel.Device);
                }
            }
        }


        public void Stop()
        {
            if (workerThread != null)
            {
                cancellationTokenSource.Cancel();
                workerThread.Stop();
                cancellationTokenSource = new CancellationTokenSource();
                workerThread = null;
            }
        }

        public void Dispose()
        {
            Stop();
            cancellationTokenSource?.Dispose();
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
                // Log event handler exception but don't let it crash the modem
                Logger.Log($"TelnetModem OnReceivedData event handler exception: {eventEx.Message}", Logger.LogLevel.Device);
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
					Logger.Log($"TelnetModem OnReceivedData event handler exception: {eventEx.Message}", Logger.LogLevel.Device);
				}
			});
			*/
        }
    }

    public class TelnetModemWorkerThread
    {
        private Task? workerTask;
        private CircularBuffer sendBuffer;
        private CircularBuffer receiveBuffer;
        private object sendLock;
        private object receiveLock;
        private bool isServer;
        private string hostname;
        private int port;
        private CancellationToken cancellationToken;
        private ManualResetEventSlim wakeupEvent;

        // Event for forwarding received data to parent
        public delegate void ReceivedData(byte[] data, int length);
        public event ReceivedData? OnReceivedData;

        // Event for forwarding connection state changes to parent
        public event Action<bool>? OnConnectionStateChanged;

        private TelnetClient? client;
        private TelnetServer? server;

        public TelnetModemWorkerThread(CircularBuffer sendBuffer, CircularBuffer receiveBuffer, object sendLock, object receiveLock, bool isServer, string hostname, int port, CancellationToken cancellationToken)
        {
            Logger.Log($"TELNET_MODEM_WORKER: Constructor called - isServer={isServer}, hostname={hostname}, port={port}", Logger.LogLevel.Device);

            this.sendBuffer = sendBuffer;
            this.receiveBuffer = receiveBuffer;
            this.sendLock = sendLock;
            this.receiveLock = receiveLock;
            this.isServer = isServer;
            this.hostname = hostname;
            this.port = port;
            this.cancellationToken = cancellationToken;
            this.wakeupEvent = new ManualResetEventSlim(false);

            if (isServer)
            {
                Logger.Log($"TELNET_MODEM_WORKER: Creating TelnetServer", Logger.LogLevel.Device);
                server = new TelnetServer();
                server.StartServer(hostname, port);
                server.OnReceivedData += Server_OnReceivedData;
                server.OnConnectionStateChanged += Server_OnConnectionStateChanged;
                Logger.Log($"TELNET_MODEM_WORKER: TelnetServer created and events subscribed", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log($"TELNET_MODEM_WORKER: Creating TelnetClient", Logger.LogLevel.Device);
                client = new TelnetClient(hostname, port);
                client.OnReceivedData += Client_OnReceivedData;
                client.OnConnectionStateChanged += Client_OnConnectionStateChanged;
                Logger.Log($"TELNET_MODEM_WORKER: TelnetClient created and events subscribed", Logger.LogLevel.Device);
            }
        }

        private void Client_OnReceivedData(byte[] data, int length)
        {
            // ✅ PHASE 1: IMMEDIATE EVENT DISPATCH
            // Fire event immediately when data arrives from client - no more buffering delays!
            Logger.Log($"TELNET_MODEM: Client_OnReceivedData called with {length} bytes", Logger.LogLevel.Device);
            Logger.Log($"TELNET_MODEM: Data: Len[{length}] [{BitConverter.ToString(data, 0, Math.Min(length, 100))}]", Logger.LogLevel.Device);
            Logger.Log($"TELNET_MODEM: Firing OnReceivedData event with {length} bytes", Logger.LogLevel.Device);
            OnReceivedData?.Invoke(data, length);
        }

        private void Server_OnReceivedData(byte[] data, int length)
        {
            // ✅ PHASE 1: IMMEDIATE EVENT DISPATCH
            // Fire event immediately when data arrives from server - no more buffering delays!
            Logger.Log($"TELNET_MODEM: Server_OnReceivedData called with {length} bytes", Logger.LogLevel.Device);
            Logger.Log($"TELNET_MODEM: Data: Len[{length}] [{BitConverter.ToString(data, 0, Math.Min(length, 100))}]", Logger.LogLevel.Device);
            Logger.Log($"TELNET_MODEM: Firing OnReceivedData event with {length} bytes", Logger.LogLevel.Device);
            OnReceivedData?.Invoke(data, length);
        }

        private void Client_OnConnectionStateChanged(bool connected)
        {
            Logger.Log($"TELNET_MODEM: Client connection state changed to {connected}", Logger.LogLevel.Device);
            OnConnectionStateChanged?.Invoke(connected);
        }

        private void Server_OnConnectionStateChanged(bool connected)
        {
            Logger.Log($"TELNET_MODEM: Server connection state changed to {connected}", Logger.LogLevel.Device);
            OnConnectionStateChanged?.Invoke(connected);
        }

        public void Start()
        {
            // Without the token: a worker cancelled before it began would never do the cleanup in Run.
            workerTask = Task.Run(() => Run());
        }

        public void WakeUp()
        {
            wakeupEvent.Set();
        }



        private void Run()
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (isServer)
                {
                    RunServer();
                }
                else
                {
                    RunClient();
                }

                // Small yield to prevent tight spin if Select() times out quickly
                // Select() timeout is 10ms, but can return faster if activity detected
                Thread.Yield(); // Let other threads run
            }

            // Cleanup!
            if (isServer)
            {
                if (server != null)
                {
                    server.OnReceivedData -= Server_OnReceivedData;
                    server.StopServer(); // hang up, and give the port back
                }
                server = null;
            }
            else
            {
                if (client != null)
                {
                    client.OnReceivedData -= Client_OnReceivedData;
                    client.Dispose(); // hang up
                }
                client = null;
            }

            wakeupEvent.Dispose();
        }

        private void RunServer()
        {
            if (server == null) return;

            try
            {
                // Prepare socket lists
                List<Socket> checkRead = new List<Socket>();
                List<Socket> checkError = new List<Socket>();

                // Always monitor listener for incoming connections
                if (server.listener != null && server.clientSocket == null)
                {
                    checkRead.Add(server.listener);
                    checkError.Add(server.listener);
                }

                // Monitor client socket if connected
                if (server.clientSocket != null)
                {
                    checkRead.Add(server.clientSocket);
                    checkError.Add(server.clientSocket);
                }

                // If no sockets to monitor, just sleep briefly. ClockTick still runs: with no client and
                // no listener (the port could not be opened again after a client left) it is what
                // tries to open the port again.
                if (checkRead.Count == 0)
                {
                    Thread.Sleep(10);
                    server.ClockTick();
                    return;
                }

                // Wait up to 10ms for activity on any socket
                // This replaces the old 10ms sleep with efficient OS-level waiting
                Socket.Select(checkRead, null, checkError, 10000);

                // Transfer any pending data from TelnetModem sendBuffer to TelnetServer
                lock (sendLock)
                {
                    if (sendBuffer.AvailableToRead > 0 && server.clientSocket != null)
                    {
                        int batchSize = Math.Min(sendBuffer.AvailableToRead, 256);
                        byte[] tempBuffer = ArrayPool<byte>.Shared.Rent(batchSize);
                        try
                        {
                            int bytesRead = sendBuffer.Read(tempBuffer, 0, batchSize);
                            if (bytesRead > 0)
                            {
                                Logger.Log($"TELNET_MODEM_SERVER: Transferring {bytesRead} bytes to TelnetServer send buffer", Logger.LogLevel.Device);
                                server.SendBytes(new ReadOnlySpan<byte>(tempBuffer, 0, bytesRead));
                            }
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(tempBuffer);
                        }
                    }
                }

                // Always call ClockTick() to process accepts, sends, and receives
                // ClockTick() will flush TelnetServer's send buffer and receive data
                server.ClockTick();
            }
            catch (SocketException)
            {
                // Socket error - cleanup if client connected
                if (server.clientSocket != null)
                {
                    Logger.Log("Server socket error - processing via ClockTick", Logger.LogLevel.Device);
                    server.ClockTick(); // Will detect error and cleanup
                }
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Unexpected RunServer: {ex.Message}");
            }
        }

        private void RunClient()
        {
            if (client == null) return;

            try
            {
                // Handle connection attempt if not connected
                if (client.clientSocket == null || !client.clientSocket.Connected)
                {
                    client.Tick(); // Try to connect
                    Thread.Sleep(100); // Brief delay before retry
                    return;
                }

                // Prepare socket lists for Select()
                List<Socket> checkRead = new List<Socket> { client.clientSocket };
                List<Socket> checkError = new List<Socket> { client.clientSocket };

                // Wait up to 10ms for read/error activity
                // This replaces the old 10ms sleep with efficient OS-level waiting
                Socket.Select(checkRead, null, checkError, 10000); // 10000 microseconds = 10ms

                // Handle errors/disconnect
                if (checkError.Count > 0)
                {
                    client.HangupConnection();
                    return;
                }

                // Transfer any pending data from TelnetModem sendBuffer to TelnetClient
                lock (sendLock)
                {
                    if (sendBuffer.AvailableToRead > 0)
                    {
                        int batchSize = Math.Min(sendBuffer.AvailableToRead, 256);
                        byte[] tempBuffer = ArrayPool<byte>.Shared.Rent(batchSize);
                        try
                        {
                            int bytesRead = sendBuffer.Read(tempBuffer, 0, batchSize);
                            if (bytesRead > 0)
                            {
                                client.SendData(new ReadOnlySpan<byte>(tempBuffer, 0, bytesRead));
                            }
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(tempBuffer);
                        }
                    }
                }

                // Always call Tick() to process sends and receives
                // Tick() will flush TelnetClient's send buffer and receive data
                client.Tick();
            }
            catch (SocketException)
            {
                // Socket error - disconnect
                client?.HangupConnection();
            }
            catch (Exception ex)
            {
                Logger.Log($"Unexpected RunClient: {ex.Message}", Logger.LogLevel.Device);
            }
        }




        public void Stop()
        {
            if (workerTask != null && !workerTask.IsCompleted)
            {
                // Wait for the task to complete
                workerTask.Wait();
            }
        }
    }
}
