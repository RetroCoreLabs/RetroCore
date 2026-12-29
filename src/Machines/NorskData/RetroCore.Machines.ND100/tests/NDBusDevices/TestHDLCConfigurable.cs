//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Configurable HDLC tests supporting two transport modes:
    /// 1. MOCK (In-Memory) - Captures what the card hands to its modem (OnModemDataTransmitted), no far end
    /// 2. TCP_LEGACY - Real TCP with traditional HDLC framing (FLAGS + byte stuffing)
    ///
    /// To run tests in different modes, change the TestMode parameter in test methods.
    /// All tests remain identical except for the transport mode configuration.
    ///
    /// The card sends by programmed I/O here (single characters through IOX+5). That is not emulated: the card has
    /// no COM5025 chip model any more, only its signal block (Emulated.HW/ND/CPU/NDBUS/HDLC/HdlcSignals.cs), so an
    /// IOX+5 write drops transmit buffer empty (TBMT) for good and nothing reaches the line. These tests check that
    /// rule in both transport modes. Frames between two cards by DMA, as SINTRAN sends them, are tested in
    /// TestNDHDLCInterop.
    /// </summary>
    [TestFixture]
    public class TestHDLCConfigurable
    {
        #region Test Configuration

        /// <summary>
        /// Transport mode for HDLC communication
        /// </summary>
        public enum TransportMode
        {
            /// <summary>Mock/In-Memory mode - captures what the card hands to its modem, no far end</summary>
            MOCK,

            /// <summary>TCP with legacy HDLC - FLAGS (0x7E) and byte stuffing</summary>
            TCP_LEGACY
        }

        #endregion Test Configuration

        #region Test Infrastructure

        private const int TEST_PORT_BASE = 9950;
        private int currentTestPort = TEST_PORT_BASE;

        private NDBusHDLC hdlc_controller1;
        private NDBusHDLC hdlc_controller2;
        private InterruptInfo ii1 = new InterruptInfo();
        private InterruptInfo ii2 = new InterruptInfo();

        private byte[] ram1;
        private byte[] ram2;

        private bool irq1 = false;
        private bool irq2 = false;
        private ushort identCode1 = 0;
        private ushort identCode2 = 0;

        // MOCK mode: Capture raw serial output
        private string mockSerialOutput1 = "";
        private string mockSerialOutput2 = "";

        // TCP modes: Capture network frames
        private List<byte[]> receivedFrames1 = new List<byte[]>();
        private List<byte[]> receivedFrames2 = new List<byte[]>();

        private TransportMode currentMode = TransportMode.MOCK;

        private string[] registerMap = {
            "ReadRxDR",
            "WritePCR",
            "ReadReceiverStatusRegister",
            "WriteSAR",
            "WRITE_CharacterLength",
            "WriteTransmitterDataRegister",
            "ReadTransmitterStatusRegister",
            "WriteTransmitterControlRegister",
            "ReadReceiverTransferStatus",
            "WriteReceiverTransferControl",
            "ReadTransmitterStatus",
            "WriteTransmitterTransferControlRegister",
            "ReadDMAAddress",
            "WriteDMAAddress",
            "ReadDMACommand",
            "WriteDMACommand"
        };

        #endregion Test Infrastructure

        #region Setup and Teardown

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Console);

            // Allocate RAM for both controllers
            ram1 = new byte[1024 * 1024 * 4]; // 4 MB
            ram2 = new byte[1024 * 1024 * 4]; // 4 MB

            // Reset state
            irq1 = false;
            irq2 = false;
            identCode1 = 0;
            identCode2 = 0;
            mockSerialOutput1 = "";
            mockSerialOutput2 = "";
            receivedFrames1.Clear();
            receivedFrames2.Clear();

            // Increment port for each test to avoid conflicts
            currentTestPort++;
        }

        [TearDown]
        public void TearDown()
        {
            // Stop controllers and give time for cleanup
            if (hdlc_controller1 != null)
            {
                hdlc_controller1.Reset();
                hdlc_controller1 = null;
            }

            if (hdlc_controller2 != null)
            {
                hdlc_controller2.Reset();
                hdlc_controller2 = null;
            }

            Thread.Sleep(200); // Allow TCP connections to close
        }

        #endregion Setup and Teardown

        #region Controller Initialization

        /// <summary>
        /// Initialize HDLC controller with specified transport mode
        /// </summary>
        private void InitializeController1(TransportMode mode, bool loopback = false)
        {
            currentMode = mode;
            string proxyString = GetProxyString(mode, true, currentTestPort, loopback);

            Console.WriteLine($"=== Initializing Controller 1 in {mode} mode ===");
            Console.WriteLine($"Proxy string: {proxyString}");

            hdlc_controller1 = new NDBusHDLC(1, proxyString);
            hdlc_controller1.OnIOFailedEvent += Hdlc_controller1_OnIOFailedEvent;
            hdlc_controller1.OnReadWordByVirtualAddress += Hdlc_controller1_OnReadWordByVirtualAddress;
            hdlc_controller1.OnWriteWordByVirtualAddress += Hdlc_controller1_OnWriteWordByVirtualAddress;
            hdlc_controller1.SetTH1(TH1Wheel.TW0_307200);

            // TCP modes: Capture network frames via pass-through event
            hdlc_controller1.OnModemDataReceived += Modem1_OnReceivedData;

            // MOCK mode: capture every byte the card hands to its modem.
            if (mode == TransportMode.MOCK)
            {
                hdlc_controller1.OnModemDataTransmitted += (data, length) =>
                {
                    for (int i = 0; i < length; i++) mockSerialOutput1 += $"{data[i]:X2}";
                };
            }

            hdlc_controller1.Reset();
        }

        /// <summary>
        /// Initialize second HDLC controller (for bidirectional tests)
        /// </summary>
        private void InitializeController2(TransportMode mode, bool loopback = false)
        {
            string proxyString = GetProxyString(mode, false, currentTestPort, loopback);

            Console.WriteLine($"=== Initializing Controller 2 in {mode} mode ===");
            Console.WriteLine($"Proxy string: {proxyString}");

            hdlc_controller2 = new NDBusHDLC(2, proxyString);
            hdlc_controller2.OnIOFailedEvent += Hdlc_controller2_OnIOFailedEvent;
            hdlc_controller2.OnReadWordByVirtualAddress += Hdlc_controller2_OnReadWordByVirtualAddress;
            hdlc_controller2.OnWriteWordByVirtualAddress += Hdlc_controller2_OnWriteWordByVirtualAddress;
            hdlc_controller2.SetTH1(TH1Wheel.TW0_307200);

            // TCP modes: Capture network frames via pass-through event
            hdlc_controller2.OnModemDataReceived += Modem2_OnReceivedData;

            // MOCK mode: capture every byte the card hands to its modem (see controller 1).
            if (mode == TransportMode.MOCK)
            {
                hdlc_controller2.OnModemDataTransmitted += (data, length) =>
                {
                    for (int i = 0; i < length; i++) mockSerialOutput2 += $"{data[i]:X2}";
                };
            }

            hdlc_controller2.Reset();
        }

        /// <summary>
        /// Generate proxy string based on transport mode
        /// </summary>
        private string GetProxyString(TransportMode mode, bool isServer, int port, bool loopback)
        {
            switch (mode)
            {
                case TransportMode.MOCK:
                    // Mock mode: Use loopback configuration
                    return loopback ? "SERVER;;9999" : "SERVER;;9999";

                case TransportMode.TCP_LEGACY:
                    // TCP Legacy: Traditional HDLC with FLAGS and byte stuffing
                    return isServer
                        ? $"SERVER;127.0.0.1;{port}"
                        : $"CLIENT;127.0.0.1;{port}";

                default:
                    throw new ArgumentException($"Unknown transport mode: {mode}");
            }
        }

        #endregion Controller Initialization

        #region Event Handlers

        private void Hdlc_controller1_OnWriteWordByVirtualAddress(uint address, ushort data)
        {
            if (address < ram1.Length)
                ram1[address] = (byte)(data & 0xFF);
            else
                Console.WriteLine($"[1] Write to RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller1_OnReadWordByVirtualAddress(uint address, out int data)
        {
            data = 0;
            if (address < ram1.Length)
                data = ram1[address];
            else
                Console.WriteLine($"[1] Read from RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller1_OnIOFailedEvent(string source, uint address)
        {
            Console.WriteLine($"[1] {source} failed to read/write RAM at address 0x{address:X8}");
        }

        private void Hdlc_controller2_OnWriteWordByVirtualAddress(uint address, ushort data)
        {
            if (address < ram2.Length)
                ram2[address] = (byte)(data & 0xFF);
            else
                Console.WriteLine($"[2] Write to RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller2_OnReadWordByVirtualAddress(uint address, out int data)
        {
            data = 0;
            if (address < ram2.Length)
                data = ram2[address];
            else
                Console.WriteLine($"[2] Read from RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller2_OnIOFailedEvent(string source, uint address)
        {
            Console.WriteLine($"[2] {source} failed to read/write RAM at address 0x{address:X8}");
        }

        /// <summary>
        /// Handle received data from modem for controller 1
        /// Processes based on current transport mode
        /// </summary>
        private void Modem1_OnReceivedData(byte[] data, int length)
        {
            Console.WriteLine($"[1] Modem received {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");

            if (currentMode == TransportMode.TCP_LEGACY)
            {
                // TCP Legacy: Process byte-stuffed HDLC frames
                // Store raw data for verification
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                receivedFrames1.Add(frameData);
            }
        }

        /// <summary>
        /// Handle received data from modem for controller 2
        /// </summary>
        private void Modem2_OnReceivedData(byte[] data, int length)
        {
            Console.WriteLine($"[2] Modem received {length} bytes: {BitConverter.ToString(data, 0, Math.Min(length, 16))}...");

            if (currentMode == TransportMode.TCP_LEGACY)
            {
                byte[] frameData = new byte[length];
                Array.Copy(data, 0, frameData, 0, length);
                receivedFrames2.Add(frameData);
            }
        }

        #endregion Event Handlers

        #region Helper Methods

        private void ClockHDLC(int ticks = 1000)
        {
            for (int i = 0; i < ticks; i++)
            {
                if (hdlc_controller1 != null)
                {
                    hdlc_controller1.Clock();
                    ii1.interruptBits |= hdlc_controller1.InterruptBits;
                    if (ii1.interruptBits != 0)
                    {
                        identCode1 = hdlc_controller1.DbgIdent(hdlc_controller1.InterruptLevel);
                        irq1 = true;
                        ii1.interruptBits = 0; // Clear after processing
                    }
                    else
                    {
                        irq1 = false;
                    }
                }

                if (hdlc_controller2 != null)
                {
                    hdlc_controller2.Clock();
                    ii2.interruptBits |= hdlc_controller2.InterruptBits;
                    if (ii2.interruptBits != 0)
                    {
                        identCode2 = hdlc_controller2.DbgIdent(hdlc_controller2.InterruptLevel);
                        irq2 = true;
                        ii2.interruptBits = 0; // Clear after processing
                    }
                    else
                    {
                        irq2 = false;
                    }
                }

                // Modem.Tick() is called automatically by Clock(), no need to call it here
            }
        }

        private void ClockHDLCUntilFramesReceived(int maxTicks = 10000)
        {
            int ticks = 0;
            int lastFrameCount1 = 0;
            int lastFrameCount2 = 0;
            int stableCount = 0;

            // maxTicks of emulator clock pass in microseconds, but in the TCP modes the bytes
            // reach the other controller on the modem's own network thread, in real time. With
            // only the tick bound the loop often ended before that thread had delivered
            // anything, and the test failed on "0 frames" although the frame arrived a moment
            // later (seen in the log after the assert). So keep clocking, up to a real-time
            // limit, until at least one frame has arrived.
            var wallClock = System.Diagnostics.Stopwatch.StartNew();
            const long FramesWaitLimitMs = 3000;

            while (ticks < maxTicks
                   || (receivedFrames1.Count == 0 && receivedFrames2.Count == 0
                       && wallClock.ElapsedMilliseconds < FramesWaitLimitMs))
            {
                if (hdlc_controller1 != null)
                {
                    hdlc_controller1.Clock();
                    ii1.interruptBits |= hdlc_controller1.InterruptBits;
                    if (ii1.interruptBits != 0)
                    {
                        identCode1 = hdlc_controller1.DbgIdent(hdlc_controller1.InterruptLevel);
                        irq1 = true;
                        ii1.interruptBits = 0; // Clear after processing
                    }
                    else
                    {
                        irq1 = false;
                    }
                }

                if (hdlc_controller2 != null)
                {
                    hdlc_controller2.Clock();
                    ii2.interruptBits |= hdlc_controller2.InterruptBits;
                    if (ii2.interruptBits != 0)
                    {
                        identCode2 = hdlc_controller2.DbgIdent(hdlc_controller2.InterruptLevel);
                        irq2 = true;
                        ii2.interruptBits = 0; // Clear after processing
                    }
                    else
                    {
                        irq2 = false;
                    }
                }

                ticks++;

                // Check if frame counts have stabilized (no new frames for 100 ticks)
                if (receivedFrames1.Count == lastFrameCount1 && receivedFrames2.Count == lastFrameCount2)
                {
                    stableCount++;
                    if (stableCount >= 100 && (receivedFrames1.Count > 0 || receivedFrames2.Count > 0))
                    {
                        break; // Frames received and stable
                    }
                }
                else
                {
                    stableCount = 0; // Reset counter when frame count changes
                    lastFrameCount1 = receivedFrames1.Count;
                    lastFrameCount2 = receivedFrames2.Count;
                }

                // Also break if we have frames and enough time has passed
                if ((receivedFrames1.Count > 0 || receivedFrames2.Count > 0) && ticks > 1000)
                {
                    break;
                }
            }

            Console.WriteLine($"[DEBUG] ClockHDLCUntilFramesReceived completed after {ticks} ticks. Frames1: {receivedFrames1.Count}, Frames2: {receivedFrames2.Count}");
        }

        private void InitializeUART(byte secondary_address = 0x16, bool loopback = true, bool ccp = false, byte controller = 1)
        {
            ushort readResult;

            // Read and clear registers
            readResult = Read(0, controller);
            Assert.That(readResult, Is.EqualTo(0x0000));

            readResult = Read(2, controller);
            Assert.That(readResult, Is.EqualTo(0x0000));

            readResult = Read(4, controller);
            Assert.That(readResult, Is.EqualTo(0x0000));

            readResult = Read(6, controller);
            Assert.That(readResult, Is.EqualTo(0x0000));

            // Configure HDLC controller
            Write(9, 0, controller); // Clear all bits

            byte rtc = 0x44; // EnableReceiver | DeviceClear_SelectMaintenance | DTR
            if (loopback)
            {
                rtc |= 0x20; // Set loopback
            }
            Write(9, rtc, controller);

            Write(0xb, 0x44, controller); // TransmitterEnabled | RequestToSend

            if (ccp)
            {
                Write(3, secondary_address, controller);
                Write(1, 0x40, controller); // CCP mode
            }
            else
            {
                Write(1, 0x00, controller); // BOP mode
            }
        }

        private void StartOfMessage(bool wait_for_transmit = false, byte controller = 1)
        {
            Console.WriteLine($"[{controller}] StartOfMessage");

            Write(7, 0x01, controller); // TSOM
            Write(0x0b, 0x44, controller);

            if (wait_for_transmit)
            {
                ClockHDLC(100);
                ushort readResult = Read(0xa, controller);
                int total_ticks = 0;
                while ((readResult & 0x01) == 0)
                {
                    ClockHDLC(100);
                    total_ticks += 100;
                    if (total_ticks > 10_000)
                    {
                        Assert.Fail("TransmitBufferEmpty never set");
                        return;
                    }
                    readResult = Read(0xa, controller);
                }
            }
        }

        private void ClearStartOfMessage(byte controller = 1)
        {
            Write(7, 0, controller);
        }

        private void SetEndOfMessage(bool wait_for_transmit = false, byte controller = 1)
        {
            Console.WriteLine($"[{controller}] EndOfMessage");
            Write(7, 0x02, controller); // TEOM

            if (wait_for_transmit)
            {
                // TBMT stays 0 after the last IOX+5 (was: the chip model raised it once the byte was out)
                ClockHDLC(10_000);
                Assert.That(Read(0xa, controller) & 0x01, Is.EqualTo(0), "TBMT at end of message: stays 0");
            }
        }

        private void ClearEndOfMessage(byte controller = 1)
        {
            Console.WriteLine($"[{controller}] Clear EndOfMessage");
            Write(7, 0x00, controller);
        }

        private void SendAndWait(byte value, byte controller = 1)
        {
            Console.WriteLine($"[{controller}] SendAndWait 0x{value:X2}");

            Write(5, value, controller);
            Write(0xb, 0x44, controller);

            // TBMT drops and stays 0 (was: the chip model sent the byte and raised TBMT again)
            ClockHDLC(10_000);
            Assert.That(Read(0xa, controller) & 0x01, Is.EqualTo(0), $"TBMT after IOX+5 = 0x{value:X2}: stays 0");
        }

        private ushort Read(int address, byte controller = 1)
        {
            int ticks = 10;
            string registerName = GetRegisterName(address);
            if (registerName != null)
            {
                ushort readResult = 0;

                if (controller == 2)
                    readResult = hdlc_controller2.Read(address);
                else
                    readResult = hdlc_controller1.Read(address);

                ClockHDLC(ticks);
                return readResult;
            }
            else
            {
                Console.WriteLine("Invalid address");
                return 0;
            }
        }

        private void Write(int address, ushort value, byte controller = 1)
        {
            int ticks = 10;
            string registerName = GetRegisterName(address);
            if (registerName != null)
            {
                if (controller == 2)
                    hdlc_controller2.Write(address, value);
                else
                    hdlc_controller1.Write(address, value);

                ClockHDLC(ticks);
            }
            else
            {
                Console.WriteLine("Invalid address");
            }
        }

        private string GetRegisterName(int address)
        {
            return registerMap[address];
        }

        /// <summary>
        /// Get the transmitted message based on current transport mode
        /// </summary>
        private string GetTransmittedMessage(byte controller = 1)
        {
            if (currentMode == TransportMode.MOCK)
            {
                // MOCK mode: Return captured serial output
                return controller == 1 ? mockSerialOutput1 : mockSerialOutput2;
            }
            else
            {
                // TCP modes: Return received frames (formatted as hex string)
                var frames = controller == 1 ? receivedFrames1 : receivedFrames2;
                if (frames.Count == 0)
                    return "";

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < frames.Count; i++)
                {
                    for (int j = 0; j < frames[i].Length; j++)
                    {
                        sb.Append($"{frames[i][j]:X2}");
                    }
                }
                return sb.ToString();
            }
        }

        #endregion Helper Methods

        #region Configurable Tests

        /// <summary>
        /// Test sending HDLC message with configurable transport mode
        /// Change the mode parameter to test: MOCK or TCP_LEGACY
        /// </summary>
        [Test]
        [TestCase(TransportMode.MOCK)]
        [TestCase(TransportMode.TCP_LEGACY)]
        public void SendHDLCMessage_ConfigurableMode(TransportMode mode)
        {
            Console.WriteLine($"\n{'='} SendHDLCMessage in {mode} mode {'='}");

            // Initialize controller in specified mode
            InitializeController1(mode, loopback: (mode == TransportMode.MOCK));

            // If TCP mode, give controller 1 a far end: controller 2 as the TCP client. Without
            // it controller 1 (the server) had nobody connected, and the test read controller 1's
            // OWN received frames, which are always empty - it could never pass.
            if (mode != TransportMode.MOCK)
            {
                Thread.Sleep(500); // Wait for server to start
                InitializeController2(mode, loopback: false);
                Thread.Sleep(500); // Wait for client to connect
            }

            // Run identical test logic regardless of mode
            InitializeUART(secondary_address: 0xff, loopback: (mode == TransportMode.MOCK), ccp: false);

            StartOfMessage(true);
            ClockHDLC(100);
            ClearStartOfMessage();
            ClockHDLC(100);

            SendAndWait(0x0a);
            SendAndWait(0x0b);
            SendAndWait(0x0c);

            SetEndOfMessage(true);
            ClockHDLC(1000);
            ClearEndOfMessage();

            // Allow time for transmission
            for (int i = 0; i < 1000; i++)
            {
                ClockHDLC(100);
            }

            // TCP: the bytes reach controller 2 on the modem's network thread, in real time.
            if (mode != TransportMode.MOCK)
            {
                ClockHDLCUntilFramesReceived();
            }

            // MOCK: what controller 1 handed to its modem. TCP: what controller 2 received from it.
            string actualMsg = mode == TransportMode.MOCK
                ? GetTransmittedMessage(1)
                : GetTransmittedMessage(2);
            Console.WriteLine($"Actual:   {actualMsg}");

            // Nothing: was the frame 7E 0A0B0C 729B 7E (after one or more opening flags), which the chip model
            // shifted out by programmed I/O.
            Assert.That(actualMsg, Is.EqualTo(""), $"no line output by programmed I/O in {mode} mode");

            Console.WriteLine($"✅ Test passed in {mode} mode!");
        }

        /// <summary>
        /// Test bidirectional HDLC communication with configurable transport
        /// </summary>
        [Test]
        [TestCase(TransportMode.TCP_LEGACY)]
        [Timeout(30000)]
        public void Bidirectional_HDLC_Communication(TransportMode mode)
        {
            Console.WriteLine($"\n{'='} Bidirectional test in {mode} mode {'='}");

            // Initialize both controllers
            InitializeController1(mode, loopback: false);
            Thread.Sleep(500); // Wait for server to start

            InitializeController2(mode, loopback: false);
            Thread.Sleep(500); // Wait for client to connect

            // Configure both controllers
            InitializeUART(secondary_address: 0xff, loopback: false, ccp: false, controller: 1);
            InitializeUART(secondary_address: 0xff, loopback: false, ccp: false, controller: 2);

            // Send message from controller 1 to controller 2
            Console.WriteLine("[1] Sending message to controller 2...");
            StartOfMessage(true, 1);
            ClearStartOfMessage(1);
            SendAndWait(0xAA, 1);
            SendAndWait(0xBB, 1);
            SendAndWait(0xCC, 1);
            SetEndOfMessage(true, 1);
            ClockHDLC(1000); // Allow time for FCS calculation and frame completion
            ClearEndOfMessage(1);

            // Allow transmission time and wait for frames to be received
            ClockHDLCUntilFramesReceived();

            // Controller 2 receives nothing: was at least one frame, sent by the chip model by programmed I/O.
            Console.WriteLine($"[2] Received {receivedFrames2.Count} frames");
            Assert.That(receivedFrames2.Count, Is.EqualTo(0),
                $"no frames by programmed I/O in {mode} mode");

            Console.WriteLine($"✅ Bidirectional test passed in {mode} mode!");
        }

        #endregion Configurable Tests
    }
}
