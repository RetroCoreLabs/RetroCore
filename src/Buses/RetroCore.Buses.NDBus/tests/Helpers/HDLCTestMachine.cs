//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Serial;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.Tests.Mocks;

namespace RetroCore.Buses.NDBus.Tests.Helpers
{
    /// <summary>
    /// Encapsulates all state and components for a single HDLC test machine.
    /// Eliminates the need for duplicate xxx1/xxx2 variables by providing a clean per-machine abstraction.
    /// </summary>
    public class HDLCTestMachine : IDisposable
    {
        #region Properties

        /// <summary>
        /// Unique identifier for this machine (typically 1 or 2 in tests)
        /// </summary>
        public int MachineId { get; private set; }

        /// <summary>
        /// Human-readable name for logging
        /// </summary>
        public string Name => $"[{MachineId}]";

        /// <summary>
        /// The HDLC controller for this machine
        /// </summary>
        public NDBusHDLC HdlcController { get; private set; }

        /// <summary>
        /// Memory manager for DMA operations
        /// </summary>
        public TestMemoryManager Memory { get; private set; }

        /// <summary>
        /// Interrupt request flag
        /// </summary>
        public bool Irq { get; set; }

        /// <summary>
        /// Interrupt identification code
        /// </summary>
        public ushort IdentCode { get; set; }

        /// <summary>
        /// Captured transmitted frames (for verification)
        /// </summary>
        public List<byte[]> TransmittedFrames { get; private set; }

        /// <summary>
        /// Captured received frames (for verification)
        /// </summary>
        public List<byte[]> ReceivedFrames { get; private set; }

        /// <summary>
        /// Received DMA Buffers
        /// </summary>
        public List<byte[]> ReceivedBuffers { get; private set; }


        /// <summary>
        /// Check if modem is connected (for TCP modes)
        /// </summary>
        public bool IsConnected
        {
            get
            {
                if (HdlcController.Modem != null)
                {
                    return HdlcController.Modem.IsConnected;
                }
                return false;

            }
        }


        #endregion

        #region Private Fields

        private bool disposed = false;

        // The serial modem in SERIAL_FAKE mode; it runs a reader thread and must be stopped.
        private SerialModem? serialModem;

        #endregion


        #region Constants (This might need to be dynamic later)
        uint DEFAULT_TX_LISTPTR = 0x1000;
        uint DEFAULT_TX_DATAPTR = 0x2000;

        uint DEFAULT_RX_LISTPTR = 0x3000;
        uint DEFAULT_RX_DATAPTR = 0x4000;


        uint DEFAULT_RX_LISTPTR_MULTI = 0x5000;
        uint DEFAULT_RX_DATAPTR_MULTI = 0x6000;


        uint CURRENT_RX_LISTPTR = 0;
        uint CURRENT_TX_LISTPTR = 0;
        #endregion

        #region Constructor

        /// <summary>
        /// Create a new HDLC test machine with the specified ID
        /// </summary>
        public HDLCTestMachine(int machineId)
        {
            MachineId = machineId;
            Memory = new TestMemoryManager(4 * 1024 * 1024); // 4 MB RAM on the testmachine (will be read and written by HDLC DMA)
            TransmittedFrames = new List<byte[]>();
            ReceivedFrames = new List<byte[]>();
            ReceivedBuffers = new List<byte[]>();
            Irq = false;
            IdentCode = 0;

            CURRENT_RX_LISTPTR = 0;
            CURRENT_TX_LISTPTR = 0;

        }

        #endregion

        #region Initialization

        /// <summary>
        /// Initialize the HDLC controller with specified transport mode
        /// </summary>
        /// <param name="serialLine">
        /// The in-memory serial port this machine uses in SERIAL_FAKE mode.
        /// </param>
        public void CreateObjects(TransportMode mode, bool isServer, int port, MemoryChannel? memoryChannel, ISerialLine? serialLine = null)
        {
            IModem? Modem;

            // Setup modem based on transport mode
            if (mode == TransportMode.IN_MEMORY)
            {
                if (memoryChannel == null)
                    throw new ArgumentNullException(nameof(memoryChannel), "MemoryChannel required for IN_MEMORY mode");

                Modem = new MockModem(memoryChannel, isSideA: isServer);
            }
            else if (mode == TransportMode.SERIAL_FAKE)
            {
                if (serialLine == null)
                    throw new ArgumentNullException(nameof(serialLine), "ISerialLine required for SERIAL_FAKE mode");

                serialModem = new SerialModem(serialLine);
                Modem = serialModem;
            }
            else
            {
                Modem = null;
            }

            // Generate proxy string
            string proxyString = GetProxyString(mode, isServer, port);

            Console.WriteLine($"=== Initializing {Name} in {mode} mode ===");
            Console.WriteLine($"{Name} Proxy string: {proxyString}");

            // Create HDLC controller
            HdlcController = new NDBusHDLC((byte)MachineId, proxyString, modem: Modem);
            HdlcController.OnIOFailedEvent += OnIOFailed;

            // Set default TH1 wheel (baudrate) to 307200 bps
            HdlcController.SetTH1(TH1Wheel.TW0_307200);

            // Connect DMA memory callbacks
            HdlcController.OnReadWordByVirtualAddress += Memory.ReadWord;
            HdlcController.OnWriteWordByVirtualAddress += Memory.WriteWord;

            // Capture network frames via pass-through events
            HdlcController.OnModemDataTransmitted += OnTransmittedData;
            HdlcController.OnModemDataReceived += OnReceivedData;


            HdlcController.Reset();

            // Open the serial port only now, with the controller listening, so it sees the line
            // come up (DSR, carrier, connected -> ready for sending) - the same order the
            // ConnectionManager uses.
            if (serialModem != null && !serialModem.Open())
                throw new InvalidOperationException($"{Name} fake serial port did not open");
        }

        /// <summary>
        /// Generate proxy string based on transport mode
        /// </summary>
        private string GetProxyString(TransportMode mode, bool isServer, int port)
        {
            switch (mode)
            {
                case TransportMode.IN_MEMORY:
                    return isServer ? "SERVER;;9999" : "CLIENT;localhost;9999";

                case TransportMode.TCP_LEGACY:
                    return isServer
                        ? $"SERVER;;{port}"
                        : $"CLIENT;127.0.0.1;{port}";

                case TransportMode.SERIAL_FAKE:
                    // The modem is passed in and opened by CreateObjects; no proxy string, so
                    // the controller does not try to open a real port.
                    return "";

                default:
                    throw new ArgumentException($"Unknown transport mode: {mode}");
            }
        }

        #endregion

        #region DMA Operations

        /// <summary>
        /// Initialize DMA engine using HDLCDmaHelper
        /// </summary>
        public void InitializeDMA(byte secondary_address = 0xff, ushort maxBlockSize = 0x270)
        {
            Console.WriteLine($"{Name} Initializing DMA...");
            uint paramAddr = 0x0400;
            HDLCDmaHelper.InitializeHDLCForDMA(HdlcController, Memory, paramAddr, maxBlockSize);
        }

        /// <summary>
        /// Send data via DMA blast mode
        /// Updates CURRENT_TX_LISTPTR
        /// </summary>
        public void SendDataDMA(byte[] data)
        {
            Console.WriteLine($"{Name} Sending {data.Length} bytes via DMA...");

            CURRENT_TX_LISTPTR = DEFAULT_TX_LISTPTR;
            HDLCDmaHelper.SetupTransmitBuffer(Memory, CURRENT_TX_LISTPTR, DEFAULT_TX_DATAPTR, data);
            HDLCDmaHelper.StartTransmitter(HdlcController, CURRENT_TX_LISTPTR);

            Console.WriteLine($"{Name} DMA transmission setup complete");
        }
        /// <summary>
        /// Send multiple control blocks
        /// </summary>
        /// <param name="cbs"></param>
        public void SendControlBlocks(List<ControlBlock> cbs)
        {
            Console.WriteLine($"{Name} Sending {cbs.Count} frames via DMA...");

            CURRENT_TX_LISTPTR = DEFAULT_TX_LISTPTR;
            HDLCDmaHelper.SetupTransmitBuffers(Memory, CURRENT_TX_LISTPTR, DEFAULT_TX_DATAPTR, cbs);
            HDLCDmaHelper.StartTransmitter(HdlcController, CURRENT_TX_LISTPTR);
            Console.WriteLine($"{Name} DMA transmission setup complete");
        }


        /// <summary>
        /// Set up receive buffer and descriptor for DMA reception
        /// Updates CURRENT_RX_LISTPTR
        /// </summary>
        public void SetupReceiveDMA(uint bufferAddress, ushort bufferSize, ushort count)
        {
            Console.WriteLine($"{Name} Setting up DMA receive buffer ({bufferSize} bytes)...");

            CURRENT_RX_LISTPTR = DEFAULT_RX_LISTPTR;
            HDLCDmaHelper.SetupReceiveBuffers(Memory, CURRENT_RX_LISTPTR, bufferAddress, bufferSize, count);
            HDLCDmaHelper.StartReceiver(HdlcController, CURRENT_RX_LISTPTR);

            Console.WriteLine($"{Name} DMA receive buffer setup complete");
        }

        /// <summary>
        /// Read received data from DMA receive buffer
        /// </summary>
        public byte[]? ReceiveDataDMA(uint rxDataAddr, int byteCount, int displacement = 0)
        {
            Console.WriteLine($"{Name} Reading received DMA data...");

            byte[]? receivedData = HDLCDmaHelper.ReadDataFromBuffer(Memory, rxDataAddr, byteCount, displacement);

            if (receivedData != null && receivedData.Length > 0)
            {
                Console.WriteLine($"{Name} Received {receivedData.Length} bytes");
            }
            else
            {
                Console.WriteLine($"{Name} No data received in DMA buffer");
            }

            return receivedData;
        }

        /// <summary>
        /// Setup multiple receive buffers with specified sizes
        /// </summary>
        public void SetupMultipleReceiveBuffers(Random random, int buffersPerCycle = 3, int bufferSizeMin = 50, int bufferSizeMax = 400)
        {
            Console.WriteLine($"{Name} Setting up multiple receive buffers...");

            int totalReceiverCapacity = buffersPerCycle * bufferSizeMax;
            Console.WriteLine($"{Name} Total receiver capacity: {totalReceiverCapacity} bytes");

            for (int i = 0; i < buffersPerCycle; i++)
            {
                int bufferSize = random.Next(bufferSizeMin, bufferSizeMax);
                uint bufferAddr = DEFAULT_RX_DATAPTR_MULTI + (uint)(i * bufferSizeMax);

                HDLCDmaHelper.SetupReceiveBuffer(Memory, DEFAULT_RX_LISTPTR_MULTI + (uint)(i * 8), bufferAddr, (ushort)bufferSize);
                Console.WriteLine($"{Name} Setup receive buffer {i + 1}: {bufferSize} bytes at 0x{bufferAddr:X4}");
            }

            HDLCDmaHelper.StartReceiver(HdlcController, DEFAULT_RX_LISTPTR_MULTI);
            Console.WriteLine($"{Name} Started receiver with {buffersPerCycle} buffers");
        }

        #endregion

        #region Clock and Reset


        int ReceiveBufferOffset = 0;

        /// <summary>
        /// Clock the HDLC controller and capture interrupt bits without processing them.
        /// Use this when interrupt handling is done externally via HDLCDmaHelper.HandleInterrupts() with callbacks.
        /// Does not call IDENT or read status registers, so interrupt state is preserved for external handling.
        /// </summary>
        public void ClockRaw(InterruptInfo interruptInfo)
        {
            if (HdlcController != null)
            {
                interruptInfo.interruptBits = 0;
                HdlcController.Clock();
                interruptInfo.interruptBits |= HdlcController.InterruptBits;
                Irq = interruptInfo.interruptBits != 0;
            }
        }

        /// <summary>
        /// Clock the HDLC controller and update interrupt state
        /// </summary>
        public void Clock(InterruptInfo interruptInfo)
        {
            if (HdlcController != null)
            {
                interruptInfo.interruptBits = 0;
                HdlcController.Clock();
                interruptInfo.interruptBits |= HdlcController.InterruptBits;

                if (interruptInfo.interruptBits != 0)
                {

                    // IRQ Because of send ?
                    if ((interruptInfo.interruptBits & 1 << 12) != 0)
                    {

                        IdentCode = HdlcController.DbgIdent(12);
                        TTSBits tts = (TTSBits)HdlcController.Read((int)Register.ReadTransmitterTransferStatus);
                        Console.WriteLine($"{DateTime.Now.ToString()} TX DMA - IRQ flags: {tts}");

                        DCB dcb = HDLCDmaHelper.ReadDCB(CURRENT_TX_LISTPTR, Memory);

                        Console.WriteLine($"TX DMA - interrupt, DBC key = {dcb.Key}");

                    }

                    // IRQ Because of READ
                    if ((interruptInfo.interruptBits & 1 << 13) != 0)
                    {
                        IdentCode = HdlcController.DbgIdent(13);

                        RTSBits rts = (RTSBits)HdlcController.Read((int)Register.ReadReceiverTransferStatus);
                        Console.WriteLine($"RX DMA - IRQ flags: {rts}");


                        if ((rts & RTSBits.FrameEnd) != 0)
                        {
                            // Data received, read from LISTPTR the received blocks
                            // Add offset to the received block
                            DCB dcb = HDLCDmaHelper.ReadDCB((uint)(CURRENT_RX_LISTPTR + (4 * ReceiveBufferOffset)), Memory);

                            Console.WriteLine($"{DateTime.Now.ToString()} RX DMA - interrupt, DBC key = {dcb.Key}");

                            if (dcb.Key == KeyFlags.FullReceiverBlock)
                            {
                                byte[]? data = HDLCDmaHelper.ReadDCBData(dcb, Memory);

                                if (data != null)
                                {
                                    Console.WriteLine($"RX DMA - Recived data, len {data.Length}");
                                    ReceivedBuffers.Add(data);
                                }
                            }

                            ReceiveBufferOffset++;
                        }


                        if ((rts & RTSBits.ListEmpty) != 0)
                        {
                            Console.WriteLine($"{DateTime.Now.ToString()} RX DMA - LIST EMPTY");
                            ReceiveBufferOffset = 0;
                        }

                        // Re-enable receiver IRQs
                        // Set final receiver control - (001734 = 0x3DC = 9,8,7,6,4,3,2)
                        RTCBits rtc = RTCBits.EnableReceiver | RTCBits.EnableReceiverDMA | RTCBits.DMAModuleIE | RTCBits.DTR | RTCBits.ModemStatusChangeIE | RTCBits.BlockEndIE | RTCBits.FrameEndIE;
                        HdlcController.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc);

                    }
                    Irq = true;
                }
                else
                {
                    Irq = false;
                }
            }
        }

        /// <summary>
        /// Reset the machine state
        /// </summary>
        public void Reset()
        {
            Irq = false;
            IdentCode = 0;
            TransmittedFrames.Clear();
            ReceivedFrames.Clear();
            Memory?.Clear();

            if (HdlcController != null)
            {
                HdlcController.Reset();
            }
        }

        #endregion

        #region Event Handlers

        private void OnIOFailed(string source, uint address)
        {
            Console.WriteLine($"{Name} {source} failed to read/write RAM at address 0x{address:X8}");
        }

        private void OnTransmittedData(byte[] data, int length)
        {
            Console.WriteLine($"{Name} Modem transmitted {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");

            byte[] frameData = new byte[length];
            Array.Copy(data, 0, frameData, 0, length);
            TransmittedFrames.Add(frameData);
        }

        private void OnReceivedData(byte[] data, int length)
        {
            Console.WriteLine($"{Name} Modem received {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");

            byte[] frameData = new byte[length];
            Array.Copy(data, 0, frameData, 0, length);
            ReceivedFrames.Add(frameData);
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (!disposed)
            {
                IModem? line = HdlcController?.Modem;
                if (HdlcController != null)
                {
                    HdlcController.Reset();
                    HdlcController = null;
                }

                //Modem?.Dispose();
                line?.Dispose(); // its thread and its port would live on after the test
                serialModem?.Dispose();
                serialModem = null;
                Memory?.Clear();

                disposed = true;
            }
        }

        #endregion
    }
}
