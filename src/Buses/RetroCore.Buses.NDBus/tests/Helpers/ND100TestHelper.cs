using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.Tests.Mocks;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.Helpers
{
    /// <summary>
    /// Helper class for ND100 HDLC tests providing common utilities and patterns
    /// Based on the successful patterns from NDBusDevices tests
    /// </summary>
    public static class ND100TestHelper
    {
        #region Test Infrastructure

        /// <summary>
        /// Transport mode for HDLC communication
        /// </summary>
        public enum TransportMode
        {
            /// <summary>Mock/In-Memory mode - no network</summary>
            MOCK,
            /// <summary>TCP with HDLC - FLAGS (0x7E) and byte stuffing</summary>
            TCP_LEGACY
        }

        #endregion

        #region Controller Management

        /// <summary>
        /// Initialize HDLC controller with proper setup
        /// </summary>
        public static NDBusHDLC InitializeController(TransportMode mode, int controllerId, int port)
        {
            IModem modem;
            string proxyString;

            switch (mode)
            {
                case TransportMode.MOCK:
                    // For mock mode, we'll use a mock modem
                    var channel = new MemoryChannel(8192);
                    modem = new MockModem(channel, controllerId == 1);
                    proxyString = $"SERVER;;{port}";
                    break;

                case TransportMode.TCP_LEGACY:
                    modem = new TelnetModem();
                    proxyString = $"SERVER;127.0.0.1;{port}";
                    break;

                default:
                    throw new ArgumentException($"Unknown transport mode: {mode}");
            }

            var controller = new NDBusHDLC(
                thumbwheel: (byte)controllerId,
                proxy: proxyString,
                maxunits: 1,
                enableDMA: true,
                modem: modem
            );

            return controller;
        }

        /// <summary>
        /// Initialize client HDLC controller
        /// </summary>
        public static NDBusHDLC InitializeClientController(TransportMode mode, int controllerId, int port)
        {
            IModem modem;
            string proxyString;

            switch (mode)
            {
                case TransportMode.MOCK:
                    // For mock mode, we'll use a mock modem
                    var channel = new MemoryChannel(8192);
                    modem = new MockModem(channel, controllerId == 1);
                    proxyString = $"CLIENT;;{port}";
                    break;

                case TransportMode.TCP_LEGACY:
                    modem = new TelnetModem();
                    proxyString = $"CLIENT;127.0.0.1;{port}";
                    break;

                default:
                    throw new ArgumentException($"Unknown transport mode: {mode}");
            }

            var controller = new NDBusHDLC(
                thumbwheel: (byte)controllerId,
                proxy: proxyString,
                maxunits: 1,
                enableDMA: true,
                modem: modem
            );

            return controller;
        }

        #endregion

        #region Clock and Interrupt Management

        /// <summary>
        /// Process DMA operations using the correct Clock() pattern
        /// </summary>
        public static void ProcessDMAOperations(NDBusHDLC controller, int clockCount = 100)
        {
            var interruptInfo = new InterruptInfo();
            
            for (int i = 0; i < clockCount; i++)
            {
                controller.Clock();
                interruptInfo.interruptBits |= controller.InterruptBits;
                
                // Handle interrupts if they occur
                if (interruptInfo.interruptBits != 0)
                {
                    // Log interrupt details
                    if ((interruptInfo.interruptBits & 1 << 12) != 0)
                    {
                        Console.WriteLine($"HDLC IDENT level 12 (TX interrupt)");
                    }
                    if ((interruptInfo.interruptBits & 1 << 13) != 0)
                    {
                        Console.WriteLine($"HDLC IDENT level 13 (RX interrupt)");
                    }
                    
                    // Clear interrupt bits
                    interruptInfo.interruptBits = 0;
                }
            }
        }

        /// <summary>
        /// Clock multiple controllers simultaneously
        /// </summary>
        public static void ClockControllers(params NDBusHDLC[] controllers)
        {
            var interruptInfo = new InterruptInfo();
            
            foreach (var controller in controllers)
            {
                controller.Clock();
                interruptInfo.interruptBits |= controller.InterruptBits;
            }
        }

        /// <summary>
        /// Clock controllers and modems in proper sequence
        /// </summary>
        public static void ClockControllersAndModems(NDBusHDLC controller1, NDBusHDLC controller2, 
            MockModem modem1, MockModem modem2, int cycles = 100)
        {
            var interruptInfo = new InterruptInfo();
            
            for (int i = 0; i < cycles; i++)
            {
                controller1.Clock();
                interruptInfo.interruptBits |= controller1.InterruptBits;
                controller2.Clock();
                interruptInfo.interruptBits |= controller2.InterruptBits;
                modem1.Tick();
                modem2.Tick();
                
                // Handle interrupts
                if (interruptInfo.interruptBits != 0)
                {
                    if ((interruptInfo.interruptBits & 1 << 12) != 0)
                    {
                        Console.WriteLine($"HDLC IDENT level 12 (TX interrupt)");
                    }
                    if ((interruptInfo.interruptBits & 1 << 13) != 0)
                    {
                        Console.WriteLine($"HDLC IDENT level 13 (RX interrupt)");
                    }
                    
                    interruptInfo.interruptBits = 0;
                }
            }
        }

        #endregion

        #region DMA Operations

        /// <summary>
        /// Initialize DMA for a controller
        /// </summary>
        public static void InitializeDMA(NDBusHDLC controller, TestMemoryManager memory, uint paramAddr)
        {
            // Connect DMA events to memory
            controller.OnReadWordByVirtualAddress += memory.ReadWord;
            controller.OnWriteWordByVirtualAddress += memory.WriteWord;

            // Initialize DMA parameters
            memory.WriteWord(paramAddr, 0x0000);     // DmaBankBits
            memory.WriteWord(paramAddr + 2, 0x0000); // ParameterControlRegister
            memory.WriteWord(paramAddr + 4, 0x00FF); // Sync_AddressRegister
            memory.WriteWord(paramAddr + 6, 0x0000); // CharacterLength
            memory.WriteWord(paramAddr + 8, 0x0000); // Displacement1
            memory.WriteWord(paramAddr + 10, 0x0000); // Displacement2
            memory.WriteWord(paramAddr + 12, 0x00FF); // MaxReceiverBlockLength
        }

        /// <summary>
        /// Setup transmit buffer using HDLCDmaHelper
        /// </summary>
        public static void SetupTransmitBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, byte[] data)
        {
            // Build DCB (DMA Control Block) - simplified version
            ushort keyValue = (ushort)(KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_RSOM | KeyFlags.RCOST_REOM);
            memory.WriteDirectWord(listPtr, keyValue);
            memory.WriteDirectWord(listPtr + 1, (ushort)data.Length);
            memory.WriteDirectWord(listPtr + 2, (ushort)(dataAddr >> 16 & 0xFFFF));
            memory.WriteDirectWord(listPtr + 3, (ushort)(dataAddr & 0xFFFF));

            // Write data to buffer (word-based)
            uint writeAddr = dataAddr;
            for (int i = 0; i < data.Length; i += 2)
            {
                ushort word = data[i];
                if (i + 1 < data.Length)
                    word = (ushort)(word << 8 | data[i + 1]);
                else
                    word <<= 8;
                memory.WriteDirectWord(writeAddr++, word);
            }
        }

        /// <summary>
        /// Setup receive buffer using HDLCDmaHelper
        /// </summary>
        public static void SetupReceiveBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, int maxSize)
        {
            // Write RX DCB - simplified version
            ushort keyValue = (ushort)KeyFlags.EmptyReceiverBlock;
            memory.WriteDirectWord(listPtr, keyValue);
            memory.WriteDirectWord(listPtr + 1, 0x0000); // ByteCount (will be filled by DMA)
            memory.WriteDirectWord(listPtr + 2, (ushort)(dataAddr >> 16 & 0xFFFF));
            memory.WriteDirectWord(listPtr + 3, (ushort)(dataAddr & 0xFFFF));
        }

        /// <summary>
        /// Start transmitter
        /// </summary>
        public static void StartTransmitter(NDBusHDLC controller, uint listPtr)
        {
            // Set DMA address and start transmitter
            controller.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)((int)DMACommands.TRANSMITTER_START << 8 | listPtr >> 16 & 0x0F);
            controller.Write((int)Register.WriteDMACommand, dmaCmd);
        }

        /// <summary>
        /// Start receiver
        /// </summary>
        public static void StartReceiver(NDBusHDLC controller, uint listPtr)
        {
            // Set DMA address and start receiver
            controller.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)((int)DMACommands.RECEIVER_START << 8 | listPtr >> 16 & 0x0F);
            controller.Write((int)Register.WriteDMACommand, dmaCmd);
        }

        #endregion

        #region Data Validation

        /// <summary>
        /// Validate received data matches transmitted data
        /// </summary>
        public static void ValidateReceivedData(TestMemoryManager memory, uint dataAddr, byte[] expectedData)
        {
            byte[] receivedData = GetReceivedData(memory, dataAddr, expectedData.Length);
            Assert.That(receivedData, Is.EqualTo(expectedData), 
                $"Expected: {BitConverter.ToString(expectedData)}, " +
                $"Received: {BitConverter.ToString(receivedData)}");
        }

        /// <summary>
        /// Get received data from memory
        /// </summary>
        public static byte[] GetReceivedData(TestMemoryManager memory, uint dataAddr, int length)
        {
            byte[] data = new byte[length];
            uint readAddr = dataAddr;
            
            for (int i = 0; i < length; i += 2)
            {
                ushort word = memory.ReadDirectWord(readAddr++);
                data[i] = (byte)(word >> 8 & 0xFF);
                if (i + 1 < length)
                    data[i + 1] = (byte)(word & 0xFF);
            }
            return data;
        }

        #endregion

        #region Message Transmission

        /// <summary>
        /// Send HDLC message via DMA blast mode
        /// </summary>
        public static string SendHDLCMessageViaDMA(NDBusHDLC controller, byte[] data, TransportMode mode)
        {
            var memory = new TestMemoryManager(1024 * 1024);
            
            // Initialize DMA
            InitializeDMA(controller, memory, 0x017B70);
            
            // Setup transmit buffer
            SetupTransmitBuffer(memory, 0x017B80, 0x2000, data);
            
            // Start transmitter
            StartTransmitter(controller, 0x017B80);
            
            // Process DMA operations
            ProcessDMAOperations(controller, 100);
            
            // Get transmitted message based on mode
            return GetTransmittedMessage(controller, mode);
        }

        /// <summary>
        /// Get transmitted message based on transport mode
        /// </summary>
        private static string GetTransmittedMessage(NDBusHDLC controller, TransportMode mode)
        {
            switch (mode)
            {
                case TransportMode.MOCK:
                    // For mock mode, we need to check what the card hands to its modem (OnModemDataTransmitted)
                    // This would require access to the internal event handler
                    return "Mock mode message capture not implemented";
                    
                case TransportMode.TCP_LEGACY:
                    // For TCP mode, we need to check network output
                    return "TCP mode message capture not implemented";
                    
                default:
                    return string.Empty;
            }
        }

        #endregion

        #region Utility Methods

        /// <summary>
        /// Create test data arrays
        /// </summary>
        public static byte[][] CreateTestFrames()
        {
            return new byte[][]
            {
                new byte[] { 0x10, 0x20, 0x30, 0x40 },           // Frame 0: 4 bytes
                new byte[] { 0x50, 0x60, 0x70, 0x80, 0x90 },     // Frame 1: 5 bytes
                new byte[] { 0xA0, 0xB0, 0xC0 }                  // Frame 2: 3 bytes
            };
        }

        /// <summary>
        /// Create simple test message
        /// </summary>
        public static byte[] CreateSimpleMessage()
        {
            return new byte[] { 0x0A, 0x0B, 0x0C };
        }

        /// <summary>
        /// Wait for network operations to complete
        /// </summary>
        public static void WaitForNetworkOperations(int milliseconds = 100)
        {
            Thread.Sleep(milliseconds);
        }

        /// <summary>
        /// Cleanup resources
        /// </summary>
        public static void CleanupResources(params IDisposable[] resources)
        {
            foreach (var resource in resources)
            {
                resource?.Dispose();
            }
        }

        #endregion
    }
}
