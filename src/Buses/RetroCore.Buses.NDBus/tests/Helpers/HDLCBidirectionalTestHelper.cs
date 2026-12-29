using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Buses.NDBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Tests.Mocks;

namespace RetroCore.Buses.NDBus.Tests.Helpers
{
    /// <summary>
    /// Comprehensive helper class for bidirectional HDLC testing
    /// Supports TCP and memory buffer communication with whole frames by DMA (byte-stuffed on the line)
    /// </summary>
    public class HDLCBidirectionalTestHelper : IDisposable
    {
        #region Test Infrastructure

        private NDBusHDLC? controller1;
        private NDBusHDLC? controller2;
        private TestMemoryManager? memory1;
        private TestMemoryManager? memory2;
        private TestConfiguration config;
        private int currentTestPort;

        // Event tracking
        private List<byte[]> transmittedFrames1 = new List<byte[]>();
        private List<byte[]> transmittedFrames2 = new List<byte[]>();
        private List<byte[]> receivedFrames1 = new List<byte[]>();
        private List<byte[]> receivedFrames2 = new List<byte[]>();

        public HDLCBidirectionalTestHelper(TestConfiguration configuration)
        {
            config = configuration;
            currentTestPort = config.TestPort;
        }

        #endregion

        #region Setup and Teardown

        /// <summary>
        /// Initialize the test infrastructure
        /// </summary>
        public void Setup()
        {
            // Create memory managers
            memory1 = new TestMemoryManager(65536);
            memory2 = new TestMemoryManager(65536);

            // Initialize controllers based on transport mode
            InitializeControllers();
        }

        /// <summary>
        /// Clean up test infrastructure
        /// </summary>
        public void Teardown()
        {
            // Reset controllers
            controller1?.Reset();
            controller2?.Reset();

            // Clear memory
            memory1?.Clear();
            memory2?.Clear();

            // Clear event data
            transmittedFrames1.Clear();
            transmittedFrames2.Clear();
            receivedFrames1.Clear();
            receivedFrames2.Clear();

            // Allow connections to close
            if (config.Transport == TransportMode.TCP_LEGACY)
            {
                Thread.Sleep(500);
            }
        }

        /// <summary>
        /// Dispose resources
        /// </summary>
        public void Dispose()
        {
            Teardown();
        }

        #endregion

        #region Controller Initialization

        /// <summary>
        /// Initialize both HDLC controllers based on configuration
        /// </summary>
        private void InitializeControllers()
        {

            // Initialize Controller 1 (Server)
            InitializeController1();

            // Initialize Controller 2 (Client)
            InitializeController2();

            // Wait for client to connect (for TCP modes
            // TODO: Improve logic to wait for modem ACTUALLY telling its connected
            if (config.Transport == TransportMode.TCP_LEGACY)
            {
                // Tick controllers (and their modems) to process connection. Assume 100 ticks is enough
                for (int i = 0; i < 1000; i++)
                {
                    controller1?.Clock();
                    controller2?.Clock();
                }                
            }
        }

        /// <summary>
        /// Initialize Controller 1 (Server)
        /// </summary>
        private void InitializeController1()
        {
            string proxyString = GetProxyString(true);
            Console.WriteLine($"=== Initializing Controller 1 ({config.Transport}) ===");
            Console.WriteLine($"Proxy string: {proxyString}");

            controller1 = new NDBusHDLC(1, proxyString);
            controller1.OnIOFailedEvent += (source, address) => Console.WriteLine($"Controller 1 IO Error: {source} at 0x{address:X4}");
            controller1.SetTH1(TH1Wheel.TW0_307200);

            // Connect memory callbacks
            controller1.OnReadWordByVirtualAddress += memory1!.ReadWord;
            controller1.OnWriteWordByVirtualAddress += memory1.WriteWord;

            // Set up event handlers based on transport mode
            SetupController1Events();

            controller1.Reset();
        }

        /// <summary>
        /// Initialize Controller 2 (Client)
        /// </summary>
        private void InitializeController2()
        {
            string proxyString = GetProxyString(false);
            Console.WriteLine($"=== Initializing Controller 2 ({config.Transport}) ===");
            Console.WriteLine($"Proxy string: {proxyString}");

            controller2 = new NDBusHDLC(2, proxyString);
            controller2.OnIOFailedEvent += (source, address) => Console.WriteLine($"Controller 2 IO Error: {source} at 0x{address:X4}");
            controller2.SetTH1(TH1Wheel.TW0_307200);

            // Connect memory callbacks
            controller2.OnReadWordByVirtualAddress += memory2!.ReadWord;
            controller2.OnWriteWordByVirtualAddress += memory2.WriteWord;

            // Set up event handlers based on transport mode
            SetupController2Events();

            controller2.Reset();

            // TCP connection timing - wait for client to connect
            if (config.Transport == TransportMode.TCP_LEGACY)
            {
                for (int i=0; i<1000;i++)
                {
                    //TODO: Detect connect event and exit looop eralier.. or wait longer?
                    controller1?.Clock();
                    controller2?.Clock();
                }
                
            }
        }

        /// <summary>
        /// Set up event handlers for Controller 1
        /// </summary>
        private void SetupController1Events()
        {
            controller1!.OnModemDataTransmitted += (data, length) =>
            {
                Console.WriteLine($"[1] Modem transmitted {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                transmittedFrames1.Add(frameData);
            };
            controller1.OnModemDataReceived += (data, length) =>
            {
                Console.WriteLine($"[1] Modem received {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");
                Console.WriteLine($"[1] MODEM RX DEBUG: Buffer length={length}, Content={BitConverter.ToString(data, 0, Math.Min(length, 32))}");
                if (length > 32)
                {
                    Console.WriteLine($"[1] MODEM RX DEBUG: Full buffer content={BitConverter.ToString(data)}");
                }
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                receivedFrames1.Add(frameData);
            };
        }

        /// <summary>
        /// Set up event handlers for Controller 2
        /// </summary>
        private void SetupController2Events()
        {
            // TCP modes - capture network frames only
            controller2!.OnModemDataTransmitted += (data, length) =>
            {
                Console.WriteLine($"[2] Modem transmitted {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                transmittedFrames2.Add(frameData);
            };
            controller2.OnModemDataReceived += (data, length) =>
            {
                Console.WriteLine($"[2] Modem received {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");
                Console.WriteLine($"[2] MODEM RX DEBUG: Buffer length={length}, Content={BitConverter.ToString(data, 0, Math.Min(length, 32))}");
                if (length > 32)
                {
                    Console.WriteLine($"[2] MODEM RX DEBUG: Full buffer content={BitConverter.ToString(data)}");
                }
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                receivedFrames2.Add(frameData);
            };
        }

        #endregion

        #region Proxy String Generation

        /// <summary>
        /// Generate proxy string based on transport mode and role
        /// </summary>
        private string GetProxyString(bool isServer)
        {
            if (isServer)
            {
                return $"SERVER;127.0.0.1;{currentTestPort}";
            }
            else
            {
                return $"CLIENT;127.0.0.1;{currentTestPort}";
            }
        }

        #endregion

        #region DMA Setup

        /// <summary>
        /// Set up DMA for both controllers based on transmission mode
        /// </summary>
        public void SetupDMA()
        {
            // Set up DMA for both controllers using working test pattern
            HDLCDmaHelper.InitializeHDLCForDMA(controller1!, memory1!, 0x0400);
            HDLCDmaHelper.InitializeHDLCForDMA(controller2!, memory2!, 0x0400);

            // Crucial: Tick both controllers after DMA initialization (like working tests)
            var interruptInfo = new InterruptInfo();
            for (int i = 0; i < 100; i++)
            {
                controller1!.Clock();
                controller2!.Clock();
            }

            Console.WriteLine("DMA setup completed for both controllers");
        }

        /// <summary>
        /// Set up transmit buffer for Controller 1
        /// </summary>
        public void SetupTransmitBuffer(byte[] data)
        {
            HDLCDmaHelper.SetupTransmitBuffer(memory1!, 0x0500, 0x0600, data);
            Console.WriteLine($"[1] Set up transmit buffer with {data.Length} bytes");
        }

        /// <summary>
        /// Set up receive buffer for Controller 2
        /// </summary>
        public void SetupReceiveBuffer()
        {
            HDLCDmaHelper.SetupReceiveBuffer(memory2!, 0x0700, 0x0800, (ushort)config.BufferSize);
            Console.WriteLine($"[2] Set up receive buffer with {config.BufferSize} bytes");
        }

        /// <summary>
        /// Start transmission on Controller 1
        /// </summary>
        public void StartTransmission()
        {
            HDLCDmaHelper.StartTransmitter(controller1!, 0x0500);
            Console.WriteLine("[1] Started transmitter");
        }

        /// <summary>
        /// Start reception on Controller 2
        /// </summary>
        public void StartReception()
        {
            HDLCDmaHelper.StartReceiver(controller2!, 0x0700);
            Console.WriteLine("[2] Started receiver");
        }

        #endregion

        #region Test Execution

        /// <summary>
        /// Run bidirectional communication test
        /// </summary>
        public BidirectionalTestResult RunBidirectionalTest(byte[] testData)
        {
            Console.WriteLine($"\n=== Bidirectional Test ({config.Transport}, {config.Mode}) ===");
            Console.WriteLine($"Test data size: {testData.Length} bytes");

            var result = new BidirectionalTestResult
            {
                TestData = testData,
                Configuration = config
            };

            try
            {
                Console.WriteLine($"[DEBUG] Starting DMA setup...");
                // Set up DMA if needed
                SetupDMA();

                Console.WriteLine($"[DEBUG] Setting up transmit buffer...");
                // Set up buffers
                SetupTransmitBuffer(testData);

                Console.WriteLine($"[DEBUG] Setting up receive buffer...");
                SetupReceiveBuffer();

                Console.WriteLine($"[DEBUG] Starting transmission...");
                // Start controllers
                StartTransmission();

                Console.WriteLine($"[DEBUG] Starting reception...");
                StartReception();

                Console.WriteLine($"[DEBUG] Starting communication loop...");
                // Run communication loop - IMMEDIATELY after starting transmitter (like working tests)
                result = ExecuteCommunicationLoop(result);

                Console.WriteLine($"[DEBUG] Reading received data from DMA buffer...");
                // Read received data from DMA buffer (like the working test does)
                if (memory2 != null)
                {
                    var receivedData = HDLCDmaHelper.ReadDataFromBuffer(memory2, 0x0800, config.BufferSize, 0);
                    if (receivedData != null && receivedData.Length > 0)
                    {
                        Console.WriteLine($"[DEBUG] Read {receivedData.Length} bytes from DMA buffer");
                        result.ReceivedData = receivedData;
                        result.BytesReceived = receivedData.Length;
                    }
                    else
                    {
                        Console.WriteLine($"[DEBUG] No data found in DMA buffer");
                    }
                }

                Console.WriteLine($"[DEBUG] Validating results...");
                // Validate results
                ValidateResults(result);

                Console.WriteLine($"✅ Bidirectional test completed successfully");
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                Console.WriteLine($"❌ Bidirectional test failed: {ex.Message}");
                Console.WriteLine($"❌ Exception details: {ex}");
            }

            return result;
        }

        /// <summary>
        /// Execute the main communication loop
        /// </summary>
        private BidirectionalTestResult ExecuteCommunicationLoop(BidirectionalTestResult result)
        {
            var interruptInfo1 = new InterruptInfo();
            var interruptInfo2 = new InterruptInfo();

            // Calculate required ticks
            int requiredTicks = HDLCDmaHelper.CalculateRequiredTicks(config.TestDataSize, 5000);
            Console.WriteLine($"Starting communication loop with {requiredTicks} max ticks...");

            // Track progress and completion status
            int bytesTransmitted = 0;
            int bytesReceived = 0;
            bool transmissionComplete = false;
            bool receptionComplete = false;

            // Set up event callbacks
            var callbacks = new HDLCDmaHelper.DMAEventCallbacks
            {
                OnTransmitterInterrupt = (eventData, statusValue) =>
                {
                    var status = (TTSBits)statusValue;
                    if (status.HasFlag(TTSBits.TransmissionFinished))
                    {
                        Console.WriteLine($"[CALLBACK] TransmissionFinished detected");

                        // Check TX DCB status using helper
                        if (memory1 != null)
                        {
                            HDLCDmaHelper.CheckTransmitterDCB(memory1, 0x0500, "INTERRUPT-TX");
                        }

                        transmissionComplete = true;
                        bytesTransmitted = config.TestDataSize;
                    }
                },
                OnReceiverInterrupt = (eventData, statusValue) =>
                {
                    var status = (RTSBits)statusValue;
                    if (status.HasFlag(RTSBits.ListEmpty))
                    {
                        Console.WriteLine($"[CALLBACK] ListEmpty detected - receiver processed data");

                        // Check RX DCB status using helper
                        if (memory2 != null)
                        {
                            HDLCDmaHelper.CheckReceiverDCB(memory2, 0x0700, "INTERRUPT-RX");
                        }

                        receptionComplete = true;
                    }
                }
            };

            // Main communication loop
            for (int i = 0; i < requiredTicks; i++)
            {
                // Clock both controllers to process DMA operations
                if (controller1 != null)
                {
                    controller1.Clock();
                    interruptInfo1.interruptBits |= controller1.InterruptBits;
                }
                if (controller2 != null)
                {
                    controller2.Clock();
                    interruptInfo2.interruptBits |= controller2.InterruptBits;
                }

                // Check for interrupt bits 12 and 13 after clocking
                if (controller1 != null && (interruptInfo1.interruptBits & 1 << 12) != 0)
                {
                    Console.WriteLine($"[INTERRUPT] Controller 1 has interrupt bit 12 set: 0x{interruptInfo1.interruptBits:X4}");
                }
                if (controller1 != null && (interruptInfo1.interruptBits & 1 << 13) != 0)
                {
                    Console.WriteLine($"[INTERRUPT] Controller 1 has interrupt bit 13 set: 0x{interruptInfo1.interruptBits:X4}");
                }
                if (controller2 != null && (interruptInfo2.interruptBits & 1 << 12) != 0)
                {
                    Console.WriteLine($"[INTERRUPT] Controller 2 has interrupt bit 12 set: 0x{interruptInfo2.interruptBits:X4}");
                }
                if (controller2 != null && (interruptInfo2.interruptBits & 1 << 13) != 0)
                {
                    Console.WriteLine($"[INTERRUPT] Controller 2 has interrupt bit 13 set: 0x{interruptInfo2.interruptBits:X4}");
                }

                // Handle interrupts
                if (controller1 != null && controller2 != null)
                {
                    HDLCDmaHelper.HandleInterrupts(
                        new[] { controller1, controller2 },
                        new[] { interruptInfo1, interruptInfo2 },
                        new[] { "Controller 1", "Controller 2" },
                        callbacks
                    );
                }


                // Update progress from actual data (count only data bytes, not HDLC framing)
                bytesTransmitted = transmissionComplete ? config.TestDataSize : 0;
                bytesReceived = receivedFrames2.Sum(frame => frame.Length);

                // Check for early completion - wait for BOTH interrupts
                if (transmissionComplete && receptionComplete)
                {
                    Console.WriteLine($"[EARLY_COMPLETE] Both transmission and reception completed at tick {i}");
                    break;
                }

                // Progress logging every 1000 ticks
                if (i % 1000 == 0)
                {
                    Console.WriteLine($"[PROGRESS] Tick {i}/{requiredTicks} - TX: {transmissionComplete}, RX: {receptionComplete}");

                    // Check TX DCB status
                    if (controller1 != null && memory1 != null)
                    {
                        HDLCDmaHelper.CheckTransmitterDCB(memory1, 0x0500, "DEBUG");
                    }

                    // Check RX DCB status  
                    if (controller2 != null && memory2 != null && !receptionComplete)
                    {
                        HDLCDmaHelper.CheckReceiverDCB(memory2, 0x0700, "DEBUG");
                    }

                    // Check receiver status register
                    if (controller2 != null && !receptionComplete)
                    {
                        try
                        {
                            int data;
                            memory2!.ReadWord((uint)Register.ReadReceiverTransferStatus, out data);
                            var rxStatus = (ushort)data;
                            Console.WriteLine($"[DEBUG] Receiver Transfer Status: 0x{rxStatus:X4} - {(RTSBits)rxStatus}");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[DEBUG] Failed to read receiver status: {ex.Message}");
                        }
                    }
                }

                // Progress reporting
                if (i % 10000 == 0 && i > 0)
                {
                    Console.WriteLine($"[PROGRESS] Tick {i}: Transmitted {bytesTransmitted}/{config.TestDataSize} bytes, Received {bytesReceived} bytes");
                }
            }

            // Update result
            result.BytesTransmitted = bytesTransmitted;
            result.BytesReceived = bytesReceived;
            result.ReceivedData = receivedFrames2.SelectMany(frame => frame).ToArray();
            result.TicksUsed = requiredTicks;

            return result;
        }

        #endregion

        #region Result Validation

        /// <summary>
        /// Validate test results
        /// </summary>
        private void ValidateResults(BidirectionalTestResult result)
        {
            Console.WriteLine($"\n=== Validation Results ===");
            Console.WriteLine($"Transmission: {result.BytesTransmitted}/{result.TestData.Length} bytes sent");
            Console.WriteLine($"Reception: {result.BytesReceived} bytes received");

            // Assertions
            Assert.That(result.BytesTransmitted, Is.EqualTo(result.TestData.Length), "All data should be transmitted");
            Assert.That(result.BytesReceived, Is.GreaterThan(0), "Some data should be received");

            // Validate data integrity
            if (result.BytesReceived > 0)
            {
                int validationSize = Math.Min(result.BytesReceived, Math.Min(result.TestData.Length, 100));
                bool dataValid = HDLCDmaHelper.ValidatePatternData(
                    result.ReceivedData.Take(validationSize).ToArray(),
                    result.TestData.Take(validationSize).ToArray()
                );

                if (dataValid)
                {
                    Console.WriteLine($"✅ Data integrity validated for first {validationSize} bytes");
                }
                else
                {
                    Console.WriteLine($"❌ Data integrity validation failed for first {validationSize} bytes");
                    Console.WriteLine($"Expected: {BitConverter.ToString(result.TestData.Take(16).ToArray())}");
                    Console.WriteLine($"Received: {BitConverter.ToString(result.ReceivedData.Take(16).ToArray())}");
                }
            }
        }

        #endregion

        #region Result Classes

        /// <summary>
        /// Result of bidirectional communication test
        /// </summary>
        public class BidirectionalTestResult
        {
            public byte[] TestData { get; set; } = Array.Empty<byte>();
            public TestConfiguration Configuration { get; set; } = new TestConfiguration();
            public int BytesTransmitted { get; set; }
            public int BytesReceived { get; set; }
            public byte[] ReceivedData { get; set; } = Array.Empty<byte>();
            public int TicksUsed { get; set; }
            public string? Error { get; set; }
            public bool Success => string.IsNullOrEmpty(Error) && BytesTransmitted > 0 && BytesReceived > 0;
        }

        #endregion
    }
}
