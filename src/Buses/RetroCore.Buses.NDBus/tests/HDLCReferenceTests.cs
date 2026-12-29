using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.Tests.Helpers;
using RetroCore.Buses.NDBus.Tests.Mocks;
using NUnit.Framework;
using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// Reference HDLC tests - the "working pattern" that validates core DMA functionality.
    ///
    /// This test suite contains the proven working implementation from the original ND100 machine.
    /// These tests serve as a reference for how HDLC DMA operations should work correctly:
    /// - Single frame transmission with comprehensive diagnostics
    /// - Multiple frame transmission (sequential DMA processing)
    /// - Frame boundary markers (RSOM/REOM flags)
    ///
    /// Uses MockModem with MemoryChannel for deterministic, fast testing.
    /// All configuration values match the original hardware exactly.
    ///
    /// For comprehensive test coverage across different transport modes, see HDLCTests.cs
    /// </summary>
    [TestFixture]
    public class HDLCReferenceTests
    {
        private MemoryChannel _channel = null!;
        private MockModem _modemA = null!;
        private MockModem _modemB = null!;
        private NDBusHDLC _hdlcA = null!;
        private NDBusHDLC _hdlcB = null!;
        private TestMemoryManager _memoryA = null!;
        private TestMemoryManager _memoryB = null!;

        // Test parameters
        private readonly uint PARAM_ADDR = 0x017B70;
        private readonly uint TX_LIST_PTR = 0x017B80;
        private readonly uint RX_LIST_PTR = 0x017C00;
        private readonly uint TX_DATA_ADDR = 0x06D498;
        private readonly uint RX_DATA_ADDR = 0x073CE5;

        [SetUp]
        public void SetUp()
        {
            // Create shared memory channel
            _channel = new MemoryChannel(16384);

            // Create mock modems connected to channel
            _modemA = new MockModem(_channel, isSideA: true);
            _modemB = new MockModem(_channel, isSideA: false);

            // Create HDLC adapters with mock modems
            _hdlcA = new NDBusHDLC(thumbwheel: 1, proxy: "", maxunits: 1, enableDMA: true, modem: _modemA);
            _hdlcB = new NDBusHDLC(thumbwheel: 2, proxy: "", maxunits: 1, enableDMA: true, modem: _modemB);

            // Create memory managers
            _memoryA = new TestMemoryManager(2 * 1024 * 1024); // 2MB
            _memoryB = new TestMemoryManager(2 * 1024 * 1024); // 2MB

            // Connect DMA events to memory
            _hdlcA.OnReadWordByVirtualAddress += _memoryA.ReadWord;
            _hdlcA.OnWriteWordByVirtualAddress += _memoryA.WriteWord;
            _hdlcB.OnReadWordByVirtualAddress += _memoryB.ReadWord;
            _hdlcB.OnWriteWordByVirtualAddress += _memoryB.WriteWord;
        }

        [TearDown]
        public void TearDown()
        {
            _modemA?.Dispose();
            _modemB?.Dispose();
            _channel?.Dispose();
            _memoryA?.Clear();
            _memoryB?.Clear();
        }

        /// <summary>
        /// One frame from A to B with every IOX in SINTRAN K's order and values (HDLCDmaHelper.SintranStartUp,
        /// SintranReceiverStart, SintranSend; plan DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 2).
        /// Checks what SINTRAN reads back in memory: the INITIALIZE checksum 102164, the send block marked sent
        /// (key 002403) and the frame in the receive block (key 001403) with its bytes.
        /// </summary>
        [Test]
        public void SintranOrder_OneFrameAToB_KeysAndDataAsSintranSeesThem()
        {
            ushort maxBlock = Convert.ToUInt16("1160", 8);
            HDLCDmaHelper.SintranStartUp(_hdlcA, _memoryA, PARAM_ADDR, maxBlock);
            HDLCDmaHelper.SintranStartUp(_hdlcB, _memoryB, PARAM_ADDR, maxBlock);
            Assert.That(Convert.ToString(_memoryA.ReadDirectWord(PARAM_ADDR + 6), 8), Is.EqualTo("102164"), "A: INITIALIZE checksum");
            Assert.That(Convert.ToString(_memoryB.ReadDirectWord(PARAM_ADDR + 6), 8), Is.EqualTo("102164"), "B: INITIALIZE checksum");

            SetupReceiveBuffer(_memoryB, RX_LIST_PTR, RX_DATA_ADDR, maxSize: 256);
            HDLCDmaHelper.SintranReceiverStart(_hdlcB, RX_LIST_PTR);

            byte[] testData = new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77 };
            SetupTransmitBuffer(_memoryA, TX_LIST_PTR, TX_DATA_ADDR, testData);
            HDLCDmaHelper.SintranSend(_hdlcA, TX_LIST_PTR);

            for (int i = 0; i < 2000 && (_memoryB.ReadDirectWord(RX_LIST_PTR) & 0xFF00) != (ushort)KeyFlags.FullReceiverBlock; i++)
            {
                _hdlcA.Clock();
                _hdlcB.Clock();
                _modemA.Tick();
                _modemB.Tick();
            }

            Assert.That(Convert.ToString(_memoryA.ReadDirectWord(TX_LIST_PTR), 8), Is.EqualTo("2403"), "A: send block marked sent");
            Assert.That(Convert.ToString(_memoryB.ReadDirectWord(RX_LIST_PTR), 8), Is.EqualTo("1403"), "B: receive block full, whole frame");
            Assert.That(_memoryB.ReadDirectWord(RX_LIST_PTR + 1), Is.EqualTo(testData.Length), "B: byte count");
            Assert.That(ReadDataFromBuffer(_memoryB, RX_DATA_ADDR, testData.Length, 0), Is.EqualTo(testData), "B: the bytes");
        }

        [Test]
        public void Test_AdapterToAdapter_SingleFrameTransmission()
        {
            // Arrange: Initialize both adapters
            InitializeDMA(_hdlcA, _memoryA, PARAM_ADDR);
            InitializeDMA(_hdlcB, _memoryB, PARAM_ADDR);

            // Setup TX on Adapter A
            byte[] testData = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };
            SetupTransmitBuffer(_memoryA, TX_LIST_PTR, TX_DATA_ADDR, testData);
            StartTransmitter(_hdlcA, TX_LIST_PTR);

            // Setup RX on Adapter B
            SetupReceiveBuffer(_memoryB, RX_LIST_PTR, RX_DATA_ADDR, maxSize: 256);
            StartReceiver(_hdlcB, RX_LIST_PTR);

            // DIAGNOSTIC: Check initial state
            Console.WriteLine("=== INITIAL STATE ===");
            ushort txKeyBefore = _memoryA.ReadDirectWord(TX_LIST_PTR);
            Console.WriteLine($"TX DCB Key Before: 0x{txKeyBefore:X4} ({(KeyFlags)(txKeyBefore & 0xFF00)})");
            ushort rxKeyBefore = _memoryB.ReadDirectWord(RX_LIST_PTR);
            Console.WriteLine($"RX DCB Key Before: 0x{rxKeyBefore:X4} ({(KeyFlags)(rxKeyBefore & 0xFF00)})");

            // Act: Tick both adapters and modems to transfer data
            var interruptInfo = new InterruptInfo();
            int channelCheckInterval = 100;
            for (int i = 0; i < 1000; i++)
            {
                _hdlcA.Clock();
                interruptInfo.interruptBits |= _hdlcA.InterruptBits;
                _hdlcB.Clock();
                interruptInfo.interruptBits |= _hdlcB.InterruptBits;
                _modemA.Tick();
                _modemB.Tick();

                // DIAGNOSTIC: Check MemoryChannel state every 100 ticks
                if ((i + 1) % channelCheckInterval == 0)
                {
                    Console.WriteLine($"\n=== AFTER {i + 1} TICKS ===");
                    Console.WriteLine($"MemoryChannel A->B available: {_channel.AvailableOnB} bytes");
                    Console.WriteLine($"MemoryChannel B->A available: {_channel.AvailableOnA} bytes");

                    ushort txKeyCheck = _memoryA.ReadDirectWord(TX_LIST_PTR);
                    Console.WriteLine($"TX DCB Key: 0x{txKeyCheck:X4} ({(KeyFlags)(txKeyCheck & 0xFF00)})");

                    ushort rxKeyCheck = _memoryB.ReadDirectWord(RX_LIST_PTR);
                    Console.WriteLine($"RX DCB Key: 0x{rxKeyCheck:X4} ({(KeyFlags)(rxKeyCheck & 0xFF00)})");
                    ushort rxByteCountCheck = _memoryB.ReadDirectWord(RX_LIST_PTR + 1);
                    Console.WriteLine($"RX Byte Count: {rxByteCountCheck}");

                    // If we see data transmitted, check if it's being received
                    if ((KeyFlags)(txKeyCheck & 0xFF00) == KeyFlags.AlreadyTransmittedBlock)
                    {
                        Console.WriteLine(">>> TX completed - checking if RX received...");
                        if (_channel.AvailableOnB > 0)
                        {
                            Console.WriteLine($">>> WARNING: Data stuck in channel! {_channel.AvailableOnB} bytes not read by RX");
                        }
                    }
                }
            }

            // DIAGNOSTIC: Final state
            Console.WriteLine("\n=== FINAL STATE ===");
            ushort txKeyValue = _memoryA.ReadDirectWord(TX_LIST_PTR);
            KeyFlags txKey = (KeyFlags)(txKeyValue & 0xFF00);
            Console.WriteLine($"TX DCB Key: 0x{txKeyValue:X4} ({txKey})");

            ushort rxKeyValue = _memoryB.ReadDirectWord(RX_LIST_PTR);
            KeyFlags rxKey = (KeyFlags)(rxKeyValue & 0xFF00);
            Console.WriteLine($"RX DCB Key: 0x{rxKeyValue:X4} ({rxKey})");

            Console.WriteLine($"\n=== MEMORY CHANNEL ===");
            Console.WriteLine($"MemoryChannel A->B final: {_channel.AvailableOnB} bytes");
            Console.WriteLine($"MemoryA DMA read count: {_memoryA.ReadCount}");
            Console.WriteLine($"MemoryA DMA write count: {_memoryA.WriteCount}");
            Console.WriteLine($"MemoryB DMA read count: {_memoryB.ReadCount}");
            Console.WriteLine($"MemoryB DMA write count: {_memoryB.WriteCount}");

            Console.WriteLine($"\n=== MODEM A (TRANSMITTER) ===");
            Console.WriteLine($"SendBytesCallCount: {_modemA.SendBytesCallCount}");
            Console.WriteLine($"SendByteCount: {_modemA.SendByteCount}");
            Console.WriteLine($"ReceiveByteCount: {_modemA.ReceiveByteCount}");
            Console.WriteLine($"ReceiveEventFireCount: {_modemA.ReceiveEventFireCount}");

            Console.WriteLine($"\n=== MODEM B (RECEIVER) ===");
            Console.WriteLine($"SendBytesCallCount: {_modemB.SendBytesCallCount}");
            Console.WriteLine($"SendByteCount: {_modemB.SendByteCount}");
            Console.WriteLine($"ReceiveByteCount: {_modemB.ReceiveByteCount}");
            Console.WriteLine($"ReceiveEventFireCount: {_modemB.ReceiveEventFireCount}");
            Console.WriteLine($"OnReceivedData subscribers: {_modemB.OnReceivedDataSubscriberCount}");

            // Assert: Verify TX DCB state transition
            Assert.That(txKey, Is.EqualTo(KeyFlags.AlreadyTransmittedBlock),
                "TX buffer should be marked as AlreadyTransmittedBlock");

            // Assert: Verify RX DCB state transition
            Assert.That(rxKey, Is.EqualTo(KeyFlags.FullReceiverBlock),
                "RX buffer should be marked as FullReceiverBlock");

            // Assert: Verify byte count
            ushort rxByteCount = _memoryB.ReadDirectWord(RX_LIST_PTR + 1);
            Assert.That(rxByteCount, Is.GreaterThanOrEqualTo((ushort)testData.Length),
                $"RX byte count should be at least {testData.Length}");

            // Assert: Verify data integrity
            byte[] receivedData = ReadDataFromBuffer(_memoryB, RX_DATA_ADDR, testData.Length, displacement: 4);
            Assert.That(receivedData, Is.EqualTo(testData),
                "Received data should match transmitted data");
        }

        /// <summary>
        /// Three frames from three send blocks into three receive blocks, one frame each. Was ignored as
        /// "RX DMA stops after first frame"; the receiver now moves on to the next empty block after each frame,
        /// and the test passes as written (a planted fault that changes the received bytes fails it).
        /// </summary>
        [Test]
        public void Test_AdapterToAdapter_MultipleFrameTransmission()
        {
            // Arrange: Initialize both adapters
            InitializeDMA(_hdlcA, _memoryA, PARAM_ADDR);
            InitializeDMA(_hdlcB, _memoryB, PARAM_ADDR);

            // Setup multiple TX frames on Adapter A
            byte[][] testFrames = new byte[][]
            {
                new byte[] { 0x10, 0x20, 0x30, 0x40 },
                new byte[] { 0x50, 0x60, 0x70, 0x80, 0x90 },
                new byte[] { 0xA0, 0xB0, 0xC0 }
            };

            uint txListPtr = TX_LIST_PTR;
            uint txDataPtr = TX_DATA_ADDR;
            Console.WriteLine("\n=== SETTING UP TX BUFFERS ===");
            for (int i = 0; i < testFrames.Length; i++)
            {
                Console.WriteLine($"\nFrame {i}: {BitConverter.ToString(testFrames[i])} ({testFrames[i].Length} bytes)");
                SetupTransmitBuffer(_memoryA, txListPtr, txDataPtr, testFrames[i]);

                // DIAGNOSTIC: Verify what was actually written to TX buffer
                Console.WriteLine($"TX DCB @ 0x{txListPtr:X}:");
                ushort txKey = _memoryA.ReadDirectWord(txListPtr);
                ushort txCount = _memoryA.ReadDirectWord(txListPtr + 1);
                Console.WriteLine($"  Key=0x{txKey:X4}, ByteCount={txCount}");

                Console.WriteLine($"TX Data @ 0x{txDataPtr:X} (first 8 words):");
                for (uint w = 0; w < 8; w++)
                {
                    ushort word = _memoryA.ReadDirectWord(txDataPtr + w);
                    Console.WriteLine($"  Word[{w}] = 0x{word:X4} (bytes: 0x{(word >> 8):X2}, 0x{(word & 0xFF):X2})");
                }

                txListPtr += 4; // Next DCB
                txDataPtr += 128; // Next data buffer
            }
            StartTransmitter(_hdlcA, TX_LIST_PTR);

            // Setup multiple RX buffers on Adapter B
            uint rxListPtr = RX_LIST_PTR;
            uint rxDataPtr = RX_DATA_ADDR;
            for (int i = 0; i < testFrames.Length; i++)
            {
                SetupReceiveBuffer(_memoryB, rxListPtr, rxDataPtr, maxSize: 256);
                rxListPtr += 4; // Next DCB
                rxDataPtr += 256; // Next data buffer
            }
            StartReceiver(_hdlcB, RX_LIST_PTR);

            // Act: Tick adapters to transfer all frames
            // Increased to 10000 ticks to allow time for sequential DMA processing of all 3 frames
            var interruptInfo = new InterruptInfo();
            Console.WriteLine("=== MULTIPLE FRAME TRANSMISSION START ===");
            for (int i = 0; i < 10000; i++)
            {
                _hdlcA.Clock();
                interruptInfo.interruptBits |= _hdlcA.InterruptBits;
                _hdlcB.Clock();
                interruptInfo.interruptBits |= _hdlcB.InterruptBits;
                _modemA.Tick();
                _modemB.Tick();

                // DIAGNOSTIC: Check progress every 1000 ticks
                if ((i + 1) % 1000 == 0)
                {
                    Console.WriteLine($"\n=== AFTER {i + 1} TICKS ===");
                    Console.WriteLine($"MemoryChannel A->B: {_channel.AvailableOnB} bytes, B->A: {_channel.AvailableOnA} bytes");
                    Console.WriteLine($"Modem A sent: {_modemA.SendByteCount} bytes, Modem B received: {_modemB.ReceiveByteCount} bytes");

                    // Check DCB states for all 3 frames
                    for (int frame = 0; frame < 3; frame++)
                    {
                        ushort txKey = _memoryA.ReadDirectWord(TX_LIST_PTR + (uint)(frame * 4));
                        ushort rxKey = _memoryB.ReadDirectWord(RX_LIST_PTR + (uint)(frame * 4));
                        Console.WriteLine($"Frame {frame}: TX=0x{txKey:X4} ({(KeyFlags)(txKey & 0xFF00)}), RX=0x{rxKey:X4} ({(KeyFlags)(rxKey & 0xFF00)})");
                    }
                }
            }

            Console.WriteLine("\n=== FINAL MODEM STATS ===");
            Console.WriteLine($"Modem A: Sent {_modemA.SendByteCount} bytes, Received {_modemA.ReceiveByteCount} bytes");
            Console.WriteLine($"Modem B: Sent {_modemB.SendByteCount} bytes, Received {_modemB.ReceiveByteCount} bytes");

            // Assert: Verify all frames transmitted and received
            txListPtr = TX_LIST_PTR;
            rxListPtr = RX_LIST_PTR;
            rxDataPtr = RX_DATA_ADDR;

            for (int i = 0; i < testFrames.Length; i++)
            {
                Console.WriteLine($"\n=== VERIFYING FRAME {i} ===");

                // Verify TX state
                ushort txKeyValue = _memoryA.ReadDirectWord(txListPtr);
                KeyFlags txKey = (KeyFlags)(txKeyValue & 0xFF00);
                Console.WriteLine($"TX DCB: Key=0x{txKeyValue:X4}, ByteCount={_memoryA.ReadDirectWord(txListPtr + 1)}");
                Assert.That(txKey, Is.EqualTo(KeyFlags.AlreadyTransmittedBlock),
                    $"Frame {i}: TX buffer should be marked as AlreadyTransmittedBlock");

                // Verify RX state
                ushort rxKeyValue = _memoryB.ReadDirectWord(rxListPtr);
                ushort rxByteCount = _memoryB.ReadDirectWord(rxListPtr + 1);
                KeyFlags rxKey = (KeyFlags)(rxKeyValue & 0xFF00);
                Console.WriteLine($"RX DCB: Key=0x{rxKeyValue:X4}, ByteCount={rxByteCount}");
                Assert.That(rxKey, Is.EqualTo(KeyFlags.FullReceiverBlock),
                    $"Frame {i}: RX buffer should be marked as FullReceiverBlock");

                // DIAGNOSTIC: Read raw words from RX buffer to see actual data layout
                Console.WriteLine($"Raw RX buffer words (first 8 words from addr 0x{rxDataPtr:X}):");
                for (uint w = 0; w < 8; w++)
                {
                    ushort word = _memoryB.ReadDirectWord(rxDataPtr + w);
                    Console.WriteLine($"  Word[{w}] @ 0x{rxDataPtr + w:X} = 0x{word:X4} (bytes: 0x{(word >> 8):X2}, 0x{(word & 0xFF):X2})");
                }

                // Verify data integrity
                // Using displacement 0 for now - no offset
                byte[] receivedData = ReadDataFromBuffer(_memoryB, rxDataPtr, testFrames[i].Length,
                    displacement: 0);

                Console.WriteLine($"Expected: {BitConverter.ToString(testFrames[i])}");
                Console.WriteLine($"Received: {BitConverter.ToString(receivedData)}");

                Assert.That(receivedData, Is.EqualTo(testFrames[i]),
                    $"Frame {i}: Received data should match transmitted data");

                txListPtr += 4;
                rxListPtr += 4;
                rxDataPtr += 256;
            }
        }

        /// <summary>
        /// One frame split over two send blocks: the first block carries RSOM only, the second REOM only, so the
        /// card sends them as ONE frame (one flag, eight data bytes, one checksum, one flag). It fits one 256-byte
        /// receive block, which comes back full with both RSOM and REOM; the second receive block stays empty.
        /// Before, both send blocks carried RSOM and REOM (two whole frames), so the test passed without testing
        /// the split, and was ignored as incomplete.
        /// </summary>
        [Test]
        public void Test_AdapterToAdapter_FrameBoundaries_RSOM_REOM()
        {
            InitializeDMA(_hdlcA, _memoryA, PARAM_ADDR);
            InitializeDMA(_hdlcB, _memoryB, PARAM_ADDR);

            byte[] part1 = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            byte[] part2 = new byte[] { 0x05, 0x06, 0x07, 0x08 };
            byte[] whole = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

            SetupTransmitBuffer(_memoryA, TX_LIST_PTR, TX_DATA_ADDR, part1,
                (ushort)(KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_RSOM));
            SetupTransmitBuffer(_memoryA, TX_LIST_PTR + 4, TX_DATA_ADDR + 128, part2,
                (ushort)(KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_REOM));
            StartTransmitter(_hdlcA, TX_LIST_PTR);

            SetupReceiveBuffer(_memoryB, RX_LIST_PTR, RX_DATA_ADDR, maxSize: 256);
            SetupReceiveBuffer(_memoryB, RX_LIST_PTR + 4, RX_DATA_ADDR + 256, maxSize: 256);
            StartReceiver(_hdlcB, RX_LIST_PTR);

            for (int i = 0; i < 2000; i++)
            {
                _hdlcA.Clock();
                _hdlcB.Clock();
                _modemA.Tick();
                _modemB.Tick();
            }

            Assert.That(_memoryA.ReadDirectWord(TX_LIST_PTR) & 0xFF00, Is.EqualTo((int)KeyFlags.AlreadyTransmittedBlock & 0xFF00),
                "first send block marked sent");
            Assert.That(_memoryA.ReadDirectWord(TX_LIST_PTR + 4) & 0xFF00, Is.EqualTo((int)KeyFlags.AlreadyTransmittedBlock & 0xFF00),
                "second send block marked sent");

            ushort rxKey1 = _memoryB.ReadDirectWord(RX_LIST_PTR);
            Assert.That(rxKey1 & 0xFF00, Is.EqualTo((int)KeyFlags.FullReceiverBlock & 0xFF00), "first receive block full");
            Assert.That(rxKey1 & (ushort)KeyFlags.RCOST_RSOM, Is.Not.Zero, "first receive block has RSOM");
            Assert.That(rxKey1 & (ushort)KeyFlags.RCOST_REOM, Is.Not.Zero, "first receive block has REOM: the whole frame is in it");
            Assert.That(ReadDataFromBuffer(_memoryB, RX_DATA_ADDR, whole.Length, displacement: 4), Is.EqualTo(whole),
                "the two send blocks arrive as one frame");

            Assert.That(_memoryB.ReadDirectWord(RX_LIST_PTR + 4), Is.EqualTo((ushort)KeyFlags.EmptyReceiverBlock),
                "second receive block untouched: one frame, not two");
        }

        #region Helper Methods

        /// <summary>
        /// ⚠️ DO NOT TOUCH - Original ND100 machine HDLC initialization sequence
        /// This configuration must match the original hardware exactly
        /// </summary>
        private void InitializeDMA(NDBusHDLC hdlc, TestMemoryManager memory, uint paramAddr)
        {
            // Step 1: Write Receiver Transfer Control - Initialization (0x7D)
            // DataAvailableIE | EnableReceiver | EnableReceiverDMA | DMAModuleIE | DeviceClear_SelectMaintenance | DTR
            RTCBits rtc = RTCBits.DataAvailableIE | RTCBits.EnableReceiver | RTCBits.EnableReceiverDMA | RTCBits.DMAModuleIE | RTCBits.DeviceClear_SelectMaintenance | RTCBits.DTR;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc); //0x7D

            // Step 2: Write Parameter Control Register (WPCR) - BCP Mode (0x47)
            // 8-bit characters, strip sync enabled, Basic Control Procedure
            hdlc.Write((int)Register.WritePCR, 0x0047);

            // Step 3: Write Sync/Address Register (WSAR) - Initialization (0xFF)
            hdlc.Write((int)Register.WriteSAR, 0x00FF);

            // Write DMA parameters to memory - USING DISPLACEMENT 0 FOR NOW
            memory.WriteDirectWord(paramAddr + 0, 0x00C6); // Parameter Control Register
            memory.WriteDirectWord(paramAddr + 1, 0x007E); // Sync/Address Register
            memory.WriteDirectWord(paramAddr + 2, 0x0008); // Character Length (8 bits)
            memory.WriteDirectWord(paramAddr + 3, 0x0000); // Displacement1 = 0
            memory.WriteDirectWord(paramAddr + 4, 0x0000); // Displacement2 = 0
            memory.WriteDirectWord(paramAddr + 5, 0x0270); // Max Receiver Block Length (624 bytes)
            memory.WriteDirectWord(paramAddr + 6, 0x0000); // Checksum (will be written by DMA)

            // Execute INITIALIZE command
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(paramAddr & 0xFFFF));
            ushort dmaCmd = (ushort)(((int)DMACommands.INITIALIZE << 8) | ((paramAddr >> 16) & 0x0F));
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);

            // Step 4: Write Receiver Transfer Control - Active Operation (0x3DC)
            // EnableReceiver | EnableReceiverDMA | DMAModuleIE | DTR | ModemStatusChangeIE | BlockEndIE | FrameEndIE
            rtc = RTCBits.EnableReceiver | RTCBits.EnableReceiverDMA | RTCBits.DMAModuleIE | RTCBits.DTR | RTCBits.ModemStatusChangeIE | RTCBits.BlockEndIE | RTCBits.FrameEndIE;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc); // 0x03DC

            // Step 5: Write Transmitter Transfer Control - Enable transmitter
            // TransmitterEnabled | EnableTransmitterDMA | DMAModuleIE | RequestToSend | BlockEndIE | FrameEndIE
            TTCBits ttc = TTCBits.TransmitterEnabled | TTCBits.EnableTransmitterDMA | TTCBits.DMAModuleIE | TTCBits.RequestToSend | TTCBits.BlockEndIE | TTCBits.FrameEndIE;
            hdlc.Write((int)Register.WriteTransmitterTransferControlRegister, (ushort)ttc); //0x037C
        }

        private void SetupTransmitBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, byte[] data)
        {
            // A complete frame in a single block: RSOM and REOM both.
            SetupTransmitBuffer(memory, listPtr, dataAddr, data,
                (ushort)(KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_RSOM | KeyFlags.RCOST_REOM));
        }

        private void SetupTransmitBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, byte[] data, ushort keyValue)
        {
            // Write DCB (DMA Control Block) with the given key: RSOM on a frame's first block, REOM on its last.
            memory.WriteDirectWord(listPtr + 0, keyValue);
            memory.WriteDirectWord(listPtr + 1, (ushort)data.Length);
            memory.WriteDirectWord(listPtr + 2, (ushort)((dataAddr >> 16) & 0xFFFF));
            memory.WriteDirectWord(listPtr + 3, (ushort)(dataAddr & 0xFFFF));

            // Write data to buffer (NO DISPLACEMENT - start at dataAddr)
            uint writeAddr = dataAddr;
            for (int i = 0; i < data.Length; i += 2)
            {
                ushort word = data[i];
                if (i + 1 < data.Length)
                    word = (ushort)((word << 8) | data[i + 1]);
                else
                    word <<= 8;
                memory.WriteDirectWord(writeAddr++, word);
            }
        }

        private void SetupReceiveBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, ushort maxSize)
        {
            // Write RX DCB
            ushort keyValue = (ushort)KeyFlags.EmptyReceiverBlock;
            memory.WriteDirectWord(listPtr + 0, keyValue);
            memory.WriteDirectWord(listPtr + 1, 0x0000); // ByteCount (will be filled by DMA)
            memory.WriteDirectWord(listPtr + 2, (ushort)((dataAddr >> 16) & 0xFFFF));
            memory.WriteDirectWord(listPtr + 3, (ushort)(dataAddr & 0xFFFF));
        }

        private void StartTransmitter(NDBusHDLC hdlc, uint listPtr)
        {
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)(((int)DMACommands.TRANSMITTER_START << 8) | ((listPtr >> 16) & 0x0F));
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);
        }

        private void StartReceiver(NDBusHDLC hdlc, uint listPtr)
        {
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)(((int)DMACommands.RECEIVER_START << 8) | ((listPtr >> 16) & 0x0F));
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);
        }

        private byte[] ReadDataFromBuffer(TestMemoryManager memory, uint dataAddr, int length, int displacement)
        {
            byte[] result = new byte[length];
            uint readAddr = dataAddr; // NO DISPLACEMENT - start at dataAddr

            for (int i = 0; i < length; i += 2)
            {
                ushort word = memory.ReadDirectWord(readAddr++);
                result[i] = (byte)((word >> 8) & 0xFF);
                if (i + 1 < length)
                    result[i + 1] = (byte)(word & 0xFF);
            }

            return result;
        }

        #endregion
    }
}
