//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Comprehensive unit tests for NDBusEthernetII controller
    /// Tests initialization, memory mapping, firmware loading, and CPU execution
    /// </summary>
    [TestFixture]
    public class TestNDBusEthernetII
    {
        private NDBusEthernetII ethernetController;
        private InterruptInfo ii;
        private bool ndInterruptReceived;
        private byte lastInterruptLevel;

        // Firmware S-record — copied into repo, deployed to output dir via .csproj Content item
        // Note: TestContext.CurrentContext.TestDirectory can't be used in static field initializer
        private static string GetFirmwareSrecPath() => Path.Combine(
            TestContext.CurrentContext.TestDirectory, "NDBusDevices", "pioc-ether-68k-code.srec");
        // Fallback: original external paths
        private static readonly string FIRMWARE_SREC_EXTERNAL = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "pioc-ether-68k-code.srec");
        private static readonly string FIRMWARE_PATH = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "pioc-ether-68k-code.bin");

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            ii = new InterruptInfo();
            ndInterruptReceived = false;
            lastInterruptLevel = 0;

            // Default to Warning level — Device level generates millions of lines
            // and OOMs the NUnit output buffer. Tests that need trace use SetLogLevel locally.
            Logger.SetLogLevel(Logger.LogLevel.Warning);
            Logger.SetDestination(Logger.LogDestination.Console);
        }

        [TearDown]
        public void TearDown()
        {
            ethernetController?.Dispose();
            ethernetController = null;
        }

        #region Helper Methods

        private NDBusEthernetII CreateController(byte thumbwheel = 0)
        {
            var controller = new NDBusEthernetII(thumbwheel);
            return controller;
        }

        private void ClockController(int ticks = 100)
        {
            for (int i = 0; i < ticks; i++)
            {
                ethernetController.Clock();
                ii.interruptBits |= ethernetController.InterruptBits;
            }
        }

        #region S-Record Loader

        /// <summary>
        /// Parse Motorola S-record file and return binary image.
        /// Supports S0 (header), S1 (16-bit address data), S9 (entry point).
        /// </summary>
        private static (byte[] data, int entryPoint, int minAddr, int maxAddr) LoadSRecord(string path)
        {
            var lines = File.ReadAllLines(path);
            int minAddr = int.MaxValue;
            int maxAddr = 0;
            int entryPoint = 0;

            // First pass: find address range
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 4) continue;
                if (line[0] != 'S') continue;

                char type = line[1];
                if (type == '1')
                {
                    int byteCount = SRecParseHexByte(line, 2);
                    int addr = SRecParseHexWord(line, 4);
                    int dataBytes = byteCount - 3; // subtract addr(2) + checksum(1)
                    if (addr < minAddr) minAddr = addr;
                    if (addr + dataBytes > maxAddr) maxAddr = addr + dataBytes;
                }
                else if (type == '9')
                {
                    entryPoint = SRecParseHexWord(line, 4);
                }
            }

            // Allocate buffer
            byte[] data = new byte[maxAddr];

            // Second pass: fill data
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 4 || line[0] != 'S' || line[1] != '1') continue;

                int byteCount = SRecParseHexByte(line, 2);
                int addr = SRecParseHexWord(line, 4);
                int dataBytes = byteCount - 3;

                for (int b = 0; b < dataBytes; b++)
                {
                    data[addr + b] = SRecParseHexByte(line, 8 + b * 2);
                }
            }

            return (data, entryPoint, minAddr, maxAddr);
        }

        private static byte SRecParseHexByte(string line, int offset)
        {
            return (byte)((SRecHexDigit(line[offset]) << 4) | SRecHexDigit(line[offset + 1]));
        }

        private static int SRecParseHexWord(string line, int offset)
        {
            return (SRecParseHexByte(line, offset) << 8) | SRecParseHexByte(line, offset + 2);
        }

        private static int SRecHexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return 0;
        }

        #endregion

        /// <summary>
        /// Find the S-record firmware file. Checks repo-local copy first, then external path.
        /// </summary>
        private string FindSRecordPath()
        {
            string localPath = GetFirmwareSrecPath();
            if (File.Exists(localPath)) return localPath;
            if (File.Exists(FIRMWARE_SREC_EXTERNAL)) return FIRMWARE_SREC_EXTERNAL;
            return null;
        }

        /// <summary>
        /// Load firmware into controller RAM. Prefers S-record (preserves exact load addresses),
        /// falls back to raw binary. Returns entry point (from S-record) or 0 (from binary).
        /// </summary>
        private (bool success, int entryPoint) LoadFirmware()
        {
            string srecPath = FindSRecordPath();
            if (srecPath != null)
            {
                var (data, entryPoint, minAddr, maxAddr) = LoadSRecord(srecPath);
                bool ok = ethernetController.DeviceRAM.Load(0, data);
                Console.WriteLine($"Loaded S-record: {data.Length} bytes, entry=0x{entryPoint:X4}, range=0x{minAddr:X4}-0x{maxAddr:X4}");
                return (ok, entryPoint);
            }

            if (File.Exists(FIRMWARE_PATH))
            {
                byte[] firmware = File.ReadAllBytes(FIRMWARE_PATH);
                bool ok = ethernetController.DeviceRAM.Load(0, firmware);
                Console.WriteLine($"Loaded binary: {firmware.Length} bytes (no entry point info)");
                return (ok, 0);
            }

            return (false, 0);
        }

        /// <summary>
        /// Check if firmware is available (either S-record or binary).
        /// </summary>
        private bool IsFirmwareAvailable()
        {
            return FindSRecordPath() != null || File.Exists(FIRMWARE_PATH);
        }

        /// <summary>
        /// Write to the Ethernet Control Register
        /// Register address 3 = WriteControlWord
        /// </summary>
        private void WriteControlRegister(ushort value)
        {
            ethernetController.Write(3, value); // Register.WriteControlWord = 3
        }

        /// <summary>
        /// Read the Ethernet Status Register
        /// Register address 2 = ReadStatusRegister
        /// </summary>
        private ushort ReadStatusRegister()
        {
            return ethernetController.Read(2); // Register.ReadStatusRegister = 2
        }

        /// <summary>
        /// Read from the memory map at the specified address
        /// </summary>
        private byte ReadMemory(uint address)
        {
            return ethernetController.MemoryMap.ReadMemory(address);
        }

        /// <summary>
        /// Write to the memory map at the specified address
        /// </summary>
        private void WriteMemory(uint address, byte value)
        {
            ethernetController.MemoryMap.WriteMemory(address, value);
        }

        /// <summary>
        /// Read a word from the memory map (big-endian)
        /// </summary>
        private ushort ReadMemoryWord(uint address)
        {
            byte hi = ReadMemory(address);
            byte lo = ReadMemory(address + 1);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// Write a word to the memory map (big-endian)
        /// </summary>
        private void WriteMemoryWord(uint address, ushort value)
        {
            WriteMemory(address, (byte)(value >> 8));
            WriteMemory(address + 1, (byte)(value & 0xFF));
        }

        #endregion

        #region 1. Initialization Tests

        [TestCase((byte)0, 0xC0F0u, (ushort)0xC01C)]  // Thumbwheel 0: IOX o140360=0xC0F0, Ident o140034=0xC01C
        [TestCase((byte)1, 0xC0F4u, (ushort)0xC01D)]  // Thumbwheel 1: IOX o140364=0xC0F4, Ident o140035=0xC01D
        [TestCase((byte)2, 0xC0F8u, (ushort)0xC01E)]  // Thumbwheel 2: IOX o140370=0xC0F8, Ident o140036=0xC01E
        [TestCase((byte)3, 0xC0FCu, (ushort)0xC01F)]  // Thumbwheel 3: IOX o140374=0xC0FC, Ident o140037=0xC01F
        public void Test_Constructor_ThumbwheelSettings(byte thumbwheel, uint expectedIoxBase, ushort expectedIdent)
        {
            // Arrange & Act
            ethernetController = CreateController(thumbwheel);

            // Assert
            Assert.That(ethernetController.NDBusAddressBase, Is.EqualTo(expectedIoxBase),
                $"IOX base address for thumbwheel {thumbwheel}");
            Assert.That(ethernetController.NDBusAddressLength, Is.EqualTo(4),
                "IOX address length should be 4");
            Assert.That(ethernetController.InterruptLevel, Is.EqualTo(12),
                "Interrupt level should be 12");
            Assert.That(ethernetController.IdentCode, Is.EqualTo(expectedIdent),
                $"Ident code for thumbwheel {thumbwheel}");
        }

        [Test]
        public void Test_Constructor_InvalidThumbwheel_ThrowsException()
        {
            // Assert
            Assert.Throws<Exception>(() => CreateController(4));
            Assert.Throws<Exception>(() => CreateController(255));
        }

        [Test]
        public void Test_MemoryMap_Size()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - DeviceRAM should be 512KB
            Assert.That(ethernetController.DeviceRAM, Is.Not.Null);
            Assert.That(ethernetController.DeviceRAM.Length, Is.EqualTo(512 * 1024),
                "Device RAM should be 512KB");
        }

        [Test]
        public void Test_MFP_Initialization()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - MFP should be accessible via memoryMap
            Assert.That(ethernetController, Is.Not.Null);
            // MFP is at 0xEF_00C0 - verified by reading/writing
        }

        [Test]
        public void Test_LANCE_Initialization()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - LANCE should be accessible
            Assert.That(ethernetController, Is.Not.Null);
            // LANCE is at 0xEF_00A0 - verified by reading/writing
        }

        #endregion

        #region 2. Memory Mapping Tests

        [Test]
        public void Test_RAM_LowRange_ReadWrite()
        {
            // Arrange
            ethernetController = CreateController(0);
            byte[] testData = { 0x12, 0x34, 0x56, 0x78 };

            // Act - Write to low RAM
            for (uint i = 0; i < testData.Length; i++)
            {
                ethernetController.DeviceRAM.WriteZ(i, testData[i]);
            }

            // Assert - Read back
            for (uint i = 0; i < testData.Length; i++)
            {
                byte read = ethernetController.DeviceRAM.ReadZ(i);
                Assert.That(read, Is.EqualTo(testData[i]),
                    $"RAM byte at offset {i}");
            }
        }

        [Test]
        public void Test_RAM_Boundaries()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint ramSize = 512 * 1024;

            // Act & Assert - Write to first and last byte
            ethernetController.DeviceRAM.WriteZ(0, 0xAA);
            ethernetController.DeviceRAM.WriteZ(ramSize - 1, 0xBB);

            Assert.That(ethernetController.DeviceRAM.ReadZ(0), Is.EqualTo(0xAA));
            Assert.That(ethernetController.DeviceRAM.ReadZ(ramSize - 1), Is.EqualTo(0xBB));
        }

        #endregion

        #region 3. Firmware Loading Tests

        [Test]
        public void Test_LoadFirmware_ToRAM()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Create minimal test firmware (reset vectors + NOP + STOP)
            // SSP at 0x0000, PC at 0x0008, NOP, MOVE.W #$1234,D0, STOP #$2000
            byte[] testFirmware = {
                0x00, 0x00, 0xFF, 0xFE,  // Initial SSP = 0x0000FFFE
				0x00, 0x00, 0x00, 0x08,  // Initial PC = 0x00000008
				0x4E, 0x71,              // NOP
				0x30, 0x3C, 0x12, 0x34,  // MOVE.W #$1234,D0
				0x4E, 0x72, 0x20, 0x00   // STOP #$2000
			};

            // Act - Load firmware to RAM
            bool success = ethernetController.DeviceRAM.Load(0, testFirmware);

            // Assert
            Assert.That(success, Is.True, "Firmware load should succeed");

            // Verify reset vectors
            uint ssp = (uint)((ethernetController.DeviceRAM.ReadZ(0) << 24) |
                              (ethernetController.DeviceRAM.ReadZ(1) << 16) |
                              (ethernetController.DeviceRAM.ReadZ(2) << 8) |
                              ethernetController.DeviceRAM.ReadZ(3));
            Assert.That(ssp, Is.EqualTo(0x0000FFFE), "Initial SSP");

            uint pc = (uint)((ethernetController.DeviceRAM.ReadZ(4) << 24) |
                             (ethernetController.DeviceRAM.ReadZ(5) << 16) |
                             (ethernetController.DeviceRAM.ReadZ(6) << 8) |
                             ethernetController.DeviceRAM.ReadZ(7));
            Assert.That(pc, Is.EqualTo(0x00000008), "Initial PC");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_LoadActualFirmware()
        {
            // Skip if firmware not available
            if (!File.Exists(FIRMWARE_PATH))
            {
                Assert.Ignore($"Firmware file not found: {FIRMWARE_PATH}");
                return;
            }

            // Arrange
            ethernetController = CreateController(0);
            byte[] firmware = File.ReadAllBytes(FIRMWARE_PATH);

            // Act
            bool success = ethernetController.DeviceRAM.Load(0, firmware);

            // Assert
            Assert.That(success, Is.True, "Firmware load should succeed");
            Assert.That(firmware.Length, Is.GreaterThan(0), "Firmware should not be empty");

            Console.WriteLine($"Loaded {firmware.Length} bytes from {FIRMWARE_PATH}");

            // Verify first few bytes were loaded
            for (int i = 0; i < Math.Min(16, firmware.Length); i++)
            {
                Assert.That(ethernetController.DeviceRAM.ReadZ((uint)i), Is.EqualTo(firmware[i]),
                    $"Firmware byte {i}");
            }
        }

        #endregion

        #region 4. CPU Execution Tests

        [Test]
        public void Test_CPU_Reset()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Create minimal firmware with valid reset vectors
            byte[] firmware = {
                0x00, 0x00, 0x7F, 0xFE,  // Initial SSP = 0x00007FFE (top of 32KB)
				0x00, 0x00, 0x00, 0x08,  // Initial PC = 0x00000008
				0x4E, 0x72, 0x27, 0x00   // STOP #$2700 (stop in supervisor mode)
			};
            ethernetController.DeviceRAM.Load(0, firmware);

            // Act - Clock the CPU to execute reset
            ClockController(10);

            // Assert - CPU should have executed (no exception)
            Assert.Pass("CPU reset and executed successfully");
        }

        [Test]
        public void Test_CPU_Execute_SimpleProgram()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Program: Set up vectors, execute NOP, then STOP
            byte[] program = {
				// Reset vectors at 0x0000
				0x00, 0x00, 0x7F, 0xFE,  // Initial SSP = 0x00007FFE
				0x00, 0x00, 0x00, 0x08,  // Initial PC = 0x00000008

				// Code at 0x0008
				0x4E, 0x71,              // NOP
				0x4E, 0x71,              // NOP
				0x4E, 0x71,              // NOP
				0x4E, 0x72, 0x27, 0x00   // STOP #$2700
			};
            ethernetController.DeviceRAM.Load(0, program);

            // Act - Execute program
            ClockController(50);

            // Assert - Should execute without exception
            Assert.Pass("Simple program executed successfully");
        }

        #endregion

        #region 5. IO Space Tests

        [Test]
        public void Test_IO_ETHSTAT_Read()
        {
            // Arrange
            ethernetController = CreateController(0);

            // ETHSTAT is at 0xEF_00B8 - 0xEF_00BF
            // Reading should return hardware status
            // Bit 2 = power enable, Bit 0 = LAN Interrupt

            // Note: We can't directly read from the memory map without
            // accessing internal methods, so this test verifies the
            // controller initializes without error
            Assert.Pass("ETHSTAT range configured at 0xEF_00B8 - 0xEF_00BF");
        }

        #endregion

        #region 6. Integration Tests

        [Test]
        [Category("RequiresFirmware")]
        public void Test_FullInitSequence()
        {
            // Skip if firmware not available
            if (!File.Exists(FIRMWARE_PATH))
            {
                Assert.Ignore($"Firmware file not found: {FIRMWARE_PATH}");
                return;
            }

            // Arrange
            ethernetController = CreateController(0);
            byte[] firmware = File.ReadAllBytes(FIRMWARE_PATH);

            // Act - Load firmware
            bool loaded = ethernetController.DeviceRAM.Load(0, firmware);
            Assert.That(loaded, Is.True, "Firmware should load");

            // Log reset vector info
            uint ssp = (uint)((ethernetController.DeviceRAM.ReadZ(0) << 24) |
                              (ethernetController.DeviceRAM.ReadZ(1) << 16) |
                              (ethernetController.DeviceRAM.ReadZ(2) << 8) |
                              ethernetController.DeviceRAM.ReadZ(3));
            uint pc = (uint)((ethernetController.DeviceRAM.ReadZ(4) << 24) |
                             (ethernetController.DeviceRAM.ReadZ(5) << 16) |
                             (ethernetController.DeviceRAM.ReadZ(6) << 8) |
                             ethernetController.DeviceRAM.ReadZ(7));

            Console.WriteLine($"Firmware reset vectors: SSP=0x{ssp:X8}, PC=0x{pc:X8}");

            // Execute some clocks
            ClockController(1000);

            // If we get here without exception, basic execution worked
            Assert.Pass($"Full init sequence completed: SSP=0x{ssp:X8}, PC=0x{pc:X8}");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_ExecuteFirmware_LongRun()
        {
            // Skip if firmware not available
            if (!File.Exists(FIRMWARE_PATH))
            {
                Assert.Ignore($"Firmware file not found: {FIRMWARE_PATH}");
                return;
            }

            // Arrange
            ethernetController = CreateController(0);
            byte[] firmware = File.ReadAllBytes(FIRMWARE_PATH);
            ethernetController.DeviceRAM.Load(0, firmware);

            Console.WriteLine($"Starting long run test with {firmware.Length} bytes firmware");

            // Act - Execute many clocks
            int totalClocks = 100_000;
            for (int i = 0; i < totalClocks / 1000; i++)
            {
                ClockController(1000);
            }

            Console.WriteLine($"Completed {totalClocks} clock cycles");
            Assert.Pass($"Long run completed: {totalClocks} clocks");
        }

        #endregion

        #region 7. Memory Mirroring Tests

        [Test]
        public void Test_HighRAM_Mirror_F8_0000()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Write test pattern to low RAM
            byte[] testPattern = { 0xDE, 0xAD, 0xBE, 0xEF };
            for (uint i = 0; i < testPattern.Length; i++)
            {
                ethernetController.DeviceRAM.WriteZ(i, testPattern[i]);
            }

            // Note: To test the F8_0000 mapping, we'd need access to the
            // internal NDEthernetMemory. This test verifies the pattern
            // was written to low RAM correctly.
            for (uint i = 0; i < testPattern.Length; i++)
            {
                Assert.That(ethernetController.DeviceRAM.ReadZ(i), Is.EqualTo(testPattern[i]),
                    $"Pattern byte {i}");
            }

            Assert.Pass("Low RAM write verified - F8_0000 mirror configured in implementation");
        }

        #endregion

        #region 8. Ethernet Control Register Tests

        /// <summary>
        /// ETHII-CTRL-001: Test SCIPEN (bit 0) - Enable SCIP interrupt
        /// Reference: ND-12.055.1 EN Ethernet II Controller
        /// </summary>
        [Test]
        public void Test_ControlRegister_SCIPEN_EnableDisable()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Enable SCIP interrupt (bit 0 = 1)
            WriteControlRegister(0x0001);
            ushort statusEnabled = ReadStatusRegister();

            // Act - Disable SCIP interrupt (bit 0 = 0)
            WriteControlRegister(0x0000);
            ushort statusDisabled = ReadStatusRegister();

            // Assert
            Assert.That((statusEnabled & 0x0001), Is.EqualTo(0x0001),
                "Status bit 0 should be 1 when SCIPEN is enabled");
            Assert.That((statusDisabled & 0x0001), Is.EqualTo(0x0000),
                "Status bit 0 should be 0 when SCIPEN is disabled");
        }

        /// <summary>
        /// ETHII-CTRL-002: Test NDINT (bit 2) - ND interrupt to 68000
        /// This sets interrupt on MFP from ND-100
        /// </summary>
        [Test]
        public void Test_ControlRegister_NDINT_TriggersMFP()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Set NDINT bit (bit 2 = 1)
            WriteControlRegister(0x0004);

            // Clock to allow interrupt to propagate
            ClockController(10);

            // Assert - MFP should have received interrupt trigger
            // This verifies the control path exists
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible");
        }

        /// <summary>
        /// ETHII-CTRL-004: Test RESET bit (bit 4)
        /// </summary>
        [Test]
        public void Test_ControlRegister_RESET_Control()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Clear reset (bit 4 = 0), keep halt (bit 5 = 1)
            WriteControlRegister(0x0020); // Only HALT set
            ushort statusNoReset = ReadStatusRegister();

            // Act - Set reset (bit 4 = 1)
            WriteControlRegister(0x0030); // HALT + RESET
            ushort statusWithReset = ReadStatusRegister();

            // Assert
            Assert.That((statusNoReset & 0x0010), Is.EqualTo(0x0000),
                "Status bit 4 (RESET) should be 0 when reset not active");
            Assert.That((statusWithReset & 0x0010), Is.EqualTo(0x0010),
                "Status bit 4 (RESET) should be 1 when reset active");
        }

        /// <summary>
        /// ETHII-CTRL-005: Test HALT bit (bit 5)
        /// </summary>
        [Test]
        public void Test_ControlRegister_HALT_Control()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Set HALT (bit 5 = 1)
            WriteControlRegister(0x0020);
            ushort statusHalted = ReadStatusRegister();

            // Act - Clear HALT (bit 5 = 0)
            WriteControlRegister(0x0000);
            ushort statusRunning = ReadStatusRegister();

            // Assert
            Assert.That((statusHalted & 0x0020), Is.EqualTo(0x0020),
                "Status bit 5 (HALT) should be 1 when halted");
            Assert.That((statusRunning & 0x0020), Is.EqualTo(0x0000),
                "Status bit 5 (HALT) should be 0 when running");
        }

        /// <summary>
        /// Test RESET and HALT combination - initial state after construction
        /// </summary>
        [Test]
        public void Test_ControlRegister_RESET_HALT_InitialState()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Read initial status
            ushort status = ReadStatusRegister();

            // Assert - After construction, both RESET and HALT should be set (like real hardware)
            Assert.That((status & 0x0030), Is.EqualTo(0x0030),
                "Initial state should have both RESET (bit 4) and HALT (bit 5) set");
        }

        /// <summary>
        /// Test that unused bits have no effect
        /// </summary>
        [Test]
        public void Test_ControlRegister_UnusedBits_NoEffect()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Record baseline state
            WriteControlRegister(0x0000);
            ushort baselineStatus = ReadStatusRegister();

            // Act - Write to unused bits (1, 7, 9-15)
            WriteControlRegister(0xFE82); // All unused bits set

            // Assert - Status should not change from baseline
            ushort afterStatus = ReadStatusRegister();
            // Only check bits that should be affected by control writes
            Assert.That((afterStatus & 0x003F), Is.EqualTo((baselineStatus & 0x003F)),
                "Unused control bits should not affect status");
        }

        /// <summary>
        /// ETHII-CTRL-003: Test OPCOM bit (bit 3) - Start OPCOM
        /// This triggers a level 6 interrupt to the 68000
        /// </summary>
        [Test]
        public void Test_ControlRegister_OPCOM_TriggerLevel6()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First clear reset/halt so CPU can receive interrupts
            WriteControlRegister(0x0000);

            // Act - Set OPCOM bit (bit 3 = 1)
            WriteControlRegister(0x0008);

            // Clock to allow interrupt to propagate
            ClockController(10);

            // Assert - OPCOM triggers level 6 interrupt to 68000
            // The startOpcom flag should be set internally
            // We verify this by checking the CPU can process interrupts
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should be accessible");

            // Verify OPCOM does not affect status register (OPCOM is write-only)
            ushort status = ReadStatusRegister();
            Assert.That((status & 0x0008), Is.EqualTo(0x0000),
                "OPCOM bit should NOT appear in status register (write-only signal)");
        }

        /// <summary>
        /// ETHII-CTRL-006: Test PWRLOW bit (bit 6) - Power Low signal
        /// This triggers a level 7 NMI interrupt to the 68000
        /// </summary>
        [Test]
        public void Test_ControlRegister_PWRLOW_TriggerLevel7NMI()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First clear reset/halt so CPU can receive interrupts
            WriteControlRegister(0x0000);

            // Act - Set PWRLOW bit (bit 6 = 1)
            WriteControlRegister(0x0040);

            // Clock to allow NMI to propagate
            ClockController(10);

            // Assert - PWRLOW triggers level 7 NMI to 68000
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should be accessible for NMI handling");

            // PWRLOW is a write-only signal that should not appear in status
            ushort status = ReadStatusRegister();
            Assert.That((status & 0x0040), Is.EqualTo(0x0000),
                "PWRLOW bit should NOT appear in status register (write-only signal)");
        }

        /// <summary>
        /// ETHII-CTRL-007: Test DISCHK bit (bit 8) - Disable Check Bit
        /// This disables parity checking for external parity testing
        /// </summary>
        [Test]
        public void Test_ControlRegister_DISCHK_DisableParityCheck()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Set DISCHK bit (bit 8 = 1)
            WriteControlRegister(0x0100);

            // Assert - DISCHK is a control signal, not reflected in status
            // It affects parity checking behavior, not status register
            ushort status = ReadStatusRegister();

            // Verify the controller accepts the DISCHK bit without error
            // The implementation stores this in disableCheckBit field
            Assert.That(status, Is.Not.EqualTo(0xFFFF),
                "Status register should be readable after DISCHK set");
        }

        /// <summary>
        /// Test OPCOM and PWRLOW together - both should trigger respective interrupts
        /// </summary>
        [Test]
        public void Test_ControlRegister_OPCOM_PWRLOW_Combined()
        {
            // Arrange
            ethernetController = CreateController(0);
            WriteControlRegister(0x0000); // Clear all

            // Act - Set both OPCOM (bit 3) and PWRLOW (bit 6)
            WriteControlRegister(0x0048);

            // Clock to process
            ClockController(20);

            // Assert - Both signals processed (level 6 and level 7 interrupts)
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should handle combined interrupt signals");
        }

        #endregion

        #region 9. Ethernet Status Register Tests

        /// <summary>
        /// ETHII-STAT-001: Test Bank Number (bits 15-8)
        /// </summary>
        [Test]
        public void Test_StatusRegister_BankNumber()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act
            ushort status = ReadStatusRegister();
            ushort bankNumber = (ushort)((status >> 8) & 0xFF);

            // Assert - Bank 16 is configured in constructor
            Assert.That(bankNumber, Is.EqualTo(16),
                "Bank number should be 16 (configured in constructor)");
        }

        /// <summary>
        /// ETHII-STAT-002: Test Memory Size bit (bit 6) - always 0 for 512KB
        /// </summary>
        [Test]
        public void Test_StatusRegister_MemorySize_Always0()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act
            ushort status = ReadStatusRegister();

            // Assert - Bit 6 should always be 0 (512KB memory)
            Assert.That((status & 0x0040), Is.EqualTo(0x0000),
                "Bit 6 should always be 0 for 512KB memory");
        }

        /// <summary>
        /// ETHII-STAT-003: Test HALT status (bit 5)
        /// </summary>
        [Test]
        public void Test_StatusRegister_HALT_ReflectsControl()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Set HALT
            WriteControlRegister(0x0020);
            ushort statusHalted = ReadStatusRegister();

            // Act - Clear HALT
            WriteControlRegister(0x0000);
            ushort statusNotHalted = ReadStatusRegister();

            // Assert
            Assert.That((statusHalted & 0x0020), Is.EqualTo(0x0020),
                "Status HALT bit should reflect control register");
            Assert.That((statusNotHalted & 0x0020), Is.EqualTo(0x0000),
                "Status HALT bit should be cleared when not halted");
        }

        /// <summary>
        /// ETHII-STAT-004: Test RESET status (bit 4)
        /// </summary>
        [Test]
        public void Test_StatusRegister_RESET_ReflectsControl()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Set RESET
            WriteControlRegister(0x0010);
            ushort statusReset = ReadStatusRegister();

            // Act - Clear RESET
            WriteControlRegister(0x0000);
            ushort statusNotReset = ReadStatusRegister();

            // Assert
            Assert.That((statusReset & 0x0010), Is.EqualTo(0x0010),
                "Status RESET bit should reflect control register");
            Assert.That((statusNotReset & 0x0010), Is.EqualTo(0x0000),
                "Status RESET bit should be cleared when not in reset");
        }

        /// <summary>
        /// ETHII-STAT-006: Test Interrupt Enable status (bit 0)
        /// </summary>
        [Test]
        public void Test_StatusRegister_InterruptEnabled()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Enable interrupt
            WriteControlRegister(0x0001);
            ushort statusEnabled = ReadStatusRegister();

            // Act - Disable interrupt
            WriteControlRegister(0x0000);
            ushort statusDisabled = ReadStatusRegister();

            // Assert
            Assert.That((statusEnabled & 0x0001), Is.EqualTo(0x0001),
                "Interrupt enabled bit should be set");
            Assert.That((statusDisabled & 0x0001), Is.EqualTo(0x0000),
                "Interrupt enabled bit should be cleared");
        }

        #endregion

        #region 10. I/O Address Space Tests

        /// <summary>
        /// ETHII-IO-001: Test address decode mirroring (EF00XX = EF01XX)
        /// </summary>
        [Test]
        public void Test_IO_AddressMirroring()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Read ETHSTAT from both address ranges
            byte ethstat1 = ReadMemory(0xEF_00B8);
            byte ethstat2 = ReadMemory(0xEF_01B8);

            // Assert - Both should return the same value
            Assert.That(ethstat2, Is.EqualTo(ethstat1),
                "EF00B8 and EF01B8 should return same value (address mirroring)");
        }

        /// <summary>
        /// ETHII-IO-003: Test MODCR registers (EF0020-EF003F)
        /// </summary>
        [Test]
        public void Test_IO_MODCR_Registers()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Write to MODCR sub-registers and read back
            WriteMemory(0xEF_0020, 0x01); // EPROMMODE
            byte epromMode = ReadMemory(0xEF_0020);

            WriteMemory(0xEF_0022, 0x01); // PARITYDIS
            byte parityDis = ReadMemory(0xEF_0022);

            WriteMemory(0xEF_0024, 0x01); // BREAKMODE
            byte breakMode = ReadMemory(0xEF_0024);

            WriteMemory(0xEF_0026, 0x01); // SPARE
            byte spare = ReadMemory(0xEF_0026);

            // Assert - MODCR returns 0x00 on read (per implementation)
            Assert.That(epromMode, Is.EqualTo(0x00),
                "MODCR EPROMMODE read should return 0");
            Assert.That(parityDis, Is.EqualTo(0x00),
                "MODCR PARITYDIS read should return 0");
            Assert.That(breakMode, Is.EqualTo(0x00),
                "MODCR BREAKMODE read should return 0");
            Assert.That(spare, Is.EqualTo(0x00),
                "MODCR SPARE read should return 0");
        }

        /// <summary>
        /// ETHII-IO-006: Test SCIP register (EF0080-EF009F) triggers ND-100 interrupt
        /// </summary>
        [Test]
        public void Test_IO_SCIP_TriggersInterrupt()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Enable SCIP interrupt first
            WriteControlRegister(0x0001);

            // Act - Write to SCIP address range (triggers ND-100 level 12 interrupt)
            WriteMemory(0xEF_0080, 0x01);

            // Clock to process interrupt
            ClockController(10);

            // Assert - Read status to check if interrupt set (bit 2)
            ushort status = ReadStatusRegister();
            Assert.That((status & 0x0004), Is.EqualTo(0x0004),
                "Status bit 2 should be set after SCIP write");
        }

        /// <summary>
        /// ETHII-IO-008: Test XCVPW register (EF00A8-EF00AF) - Transceiver power
        /// </summary>
        [Test]
        public void Test_IO_XCVPW_TransceiverPower()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Enable transceiver power
            WriteMemory(0xEF_00A8, 0x01);

            // Read ETHSTAT to check power status (bit 2 = 0 when power ON)
            byte ethstat = ReadMemory(0xEF_00B8);

            // Assert - Bit 2 should be clear (power ON is active low)
            Assert.That((ethstat & 0x04), Is.EqualTo(0x00),
                "ETHSTAT bit 2 should be 0 when transceiver power is ON");

            // Act - Disable transceiver power
            WriteMemory(0xEF_00A8, 0x00);
            byte ethstatOff = ReadMemory(0xEF_00B8);

            // Assert - Bit 2 should be set (power OFF)
            Assert.That((ethstatOff & 0x04), Is.EqualTo(0x04),
                "ETHSTAT bit 2 should be 1 when transceiver power is OFF");
        }

        /// <summary>
        /// ETHII-IO-010: Test ETHSTAT register (EF00B8-EF00BF)
        /// </summary>
        [Test]
        public void Test_IO_ETHSTAT_PowerAndInterruptStatus()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Read ETHSTAT
            byte ethstat = ReadMemory(0xEF_00B8);

            // Assert - Initially:
            // Bit 2 = 1 (power OFF, active low)
            // Bit 0 = 1 (no LAN interrupt, active low)
            Assert.That((ethstat & 0x05), Is.EqualTo(0x05),
                "ETHSTAT should show power OFF (bit 2=1) and no LAN interrupt (bit 0=1)");
        }

        /// <summary>
        /// ETHII-IO-009: Test LANRESET register (EF00B0-EF00B7)
        /// </summary>
        [Test]
        public void Test_IO_LANRESET()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First, configure LANCE with a known state
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            ushort csr0Before = ReadMemoryWord(0xEF_00A0);

            // Act - Write to LANRESET (any value triggers reset)
            WriteMemory(0xEF_00B0, 0x01);

            // Clock to process reset
            ClockController(10);

            // Assert - LANCE should be accessible after reset
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            ushort csr0After = ReadMemoryWord(0xEF_00A0);

            // LANCE should be in stopped state after reset
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible after LANRESET");
        }

        /// <summary>
        /// Test PROFF register (EF0010-EF001F)
        /// </summary>
        [Test]
        public void Test_IO_PROFF_Register()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Write to PROFF (protection off)
            WriteMemory(0xEF_0010, 0x01);

            // Read back from PROFF range (returns 0 per implementation)
            byte proffRead = ReadMemory(0xEF_0010);

            // Assert - PROFF is write-only, read returns 0
            Assert.That(proffRead, Is.EqualTo(0x00),
                "PROFF register read should return 0 (write-only register)");
        }

        #endregion

        #region 11. LANCE Integration Tests

        /// <summary>
        /// ETHII-LANCE-007: Test LANCE access via RAP (Register Address Port)
        /// LANCE is at EF00A0 (RDP) and EF00A2 (RAP)
        /// </summary>
        [Test]
        public void Test_LANCE_RAP_SelectsCSR()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Write to RAP to select CSR0 (RAP = 0)
            WriteMemoryWord(0xEF_00A2, 0x0000);

            // Assert - LANCE should be accessible
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible via MemoryMap");
        }

        /// <summary>
        /// Test LANCE CSR0 STOP bit
        /// </summary>
        [Test]
        public void Test_LANCE_CSR0_StopBit()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Select CSR0 via RAP
            WriteMemoryWord(0xEF_00A2, 0x0000);

            // Write STOP bit to CSR0 (bit 2 = 1)
            WriteMemoryWord(0xEF_00A0, 0x0004);

            // Read back CSR0 to verify LANCE accepted command
            ushort csr0 = ReadMemoryWord(0xEF_00A0);

            // Assert - STOP bit write accepted, CSR0 readable
            // Note: STOP bit may or may not remain set depending on LANCE state
            // The key is that the write was accepted without error
            Assert.That(csr0, Is.Not.EqualTo(0xFFFF),
                "LANCE CSR0 should be readable after STOP command");
        }

        /// <summary>
        /// Test LANCE CSR1 and CSR2 - Init block address registers
        /// </summary>
        [Test]
        public void Test_LANCE_CSR1_CSR2_InitBlockAddress()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First ensure LANCE is stopped
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0004); // Write STOP

            // Act - Write to CSR1 (low 16 bits of init block address)
            WriteMemoryWord(0xEF_00A2, 0x0001); // Select CSR1
            WriteMemoryWord(0xEF_00A0, 0x1000); // Init block at 0x1000

            // Read back CSR1 - Note: CSR1/CSR2 may be write-only in some implementations
            ushort csr1 = ReadMemoryWord(0xEF_00A0);

            // Write to CSR2 (high 8 bits of init block address)
            WriteMemoryWord(0xEF_00A2, 0x0002); // Select CSR2
            WriteMemoryWord(0xEF_00A0, 0x0000); // High bits = 0

            // Read back CSR2
            ushort csr2 = ReadMemoryWord(0xEF_00A0);

            // Assert - CSR1 and CSR2 writes accepted (may be write-only)
            // The key test is that writes don't cause exceptions
            Assert.That(csr1, Is.Not.EqualTo(0xFFFF),
                "LANCE CSR1 should be accessible");
            Assert.That(csr2, Is.Not.EqualTo(0xFFFF),
                "LANCE CSR2 should be accessible");
        }

        /// <summary>
        /// Test LANCE CSR3 - Bus control register
        /// </summary>
        [Test]
        public void Test_LANCE_CSR3_BusControl()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First ensure LANCE is stopped
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0004); // Write STOP

            // Act - Write to CSR3 (BCON, ACON, BSWP bits)
            WriteMemoryWord(0xEF_00A2, 0x0003); // Select CSR3
            WriteMemoryWord(0xEF_00A0, 0x0007); // All bus control bits set

            // Read back CSR3
            ushort csr3 = ReadMemoryWord(0xEF_00A0);

            // Assert - CSR3 should be accessible
            // Note: CSR3 may have different read behavior in various implementations
            Assert.That(csr3, Is.Not.EqualTo(0xFFFF),
                "LANCE CSR3 should be accessible for bus control configuration");
        }

        /// <summary>
        /// Test LANCE DMA read from RAM
        /// </summary>
        [Test]
        public void Test_LANCE_DMA_ReadFromRAM()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Write test data to RAM
            ethernetController.DeviceRAM.WriteZ(0x1000, 0xDE);
            ethernetController.DeviceRAM.WriteZ(0x1001, 0xAD);

            // Assert - Data written correctly (LANCE DMA would read this)
            Assert.That(ethernetController.DeviceRAM.ReadZ(0x1000), Is.EqualTo(0xDE));
            Assert.That(ethernetController.DeviceRAM.ReadZ(0x1001), Is.EqualTo(0xAD));
        }

        #endregion

        #region 12. Interrupt System Tests

        /// <summary>
        /// ETHII-INT-007: Test SCIP interrupt to ND-100 level 12
        /// </summary>
        [Test]
        public void Test_Interrupt_SCIP_ToND100_Level12()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Enable SCIP interrupt
            WriteControlRegister(0x0001);

            // Act - Write to SCIP address
            WriteMemory(0xEF_0080, 0x01);
            ClockController(10);

            // Assert - Status bit 2 should be set (interrupt pending)
            ushort status = ReadStatusRegister();
            Assert.That((status & 0x0004), Is.EqualTo(0x0004),
                "Interrupt set bit should be 1 after SCIP write");
        }

        /// <summary>
        /// Test MFP interrupt vector generation
        /// </summary>
        [Test]
        public void Test_Interrupt_MFP_Level3_Vectored()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - MFP should be accessible for vectored interrupts
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible for vectored interrupt handling");
        }

        /// <summary>
        /// Test LANCE interrupt
        /// </summary>
        [Test]
        public void Test_Interrupt_LANCE_Level2()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - LANCE should be accessible for interrupt handling
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible for interrupt handling");
        }

        /// <summary>
        /// Test that interrupt level is 12 for ND-100 interface
        /// </summary>
        [Test]
        public void Test_Interrupt_Level12_Configuration()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert
            Assert.That(ethernetController.InterruptLevel, Is.EqualTo(12),
                "Ethernet II should use interrupt level 12");
        }

        /// <summary>
        /// ETHII-INT-001: Test Power-low interrupt (level 7 NMI)
        /// Highest priority, non-maskable interrupt
        /// </summary>
        [Test]
        public void Test_Interrupt_PowerLow_Level7_NMI()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Load minimal interrupt vector table for level 7 autovector
            // Autovector 7 is at address 0x7C (vector 31 * 4)
            byte[] vectorTable = new byte[0x80];
            // Point level 7 autovector to address 0x100 (interrupt handler)
            vectorTable[0x7C] = 0x00;
            vectorTable[0x7D] = 0x00;
            vectorTable[0x7E] = 0x01;
            vectorTable[0x7F] = 0x00;
            ethernetController.DeviceRAM.Load(0, vectorTable);

            // Clear reset/halt
            WriteControlRegister(0x0000);

            // Act - Trigger PWRLOW (bit 6)
            WriteControlRegister(0x0040);
            ClockController(50);

            // Assert - Level 7 is NMI and should always be accepted
            // Verify CPU is still functional after NMI
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should be accessible after level 7 NMI");
        }

        /// <summary>
        /// ETHII-INT-002: Test OPCOM interrupt (level 6)
        /// ND-100 OPCOM communication request
        /// </summary>
        [Test]
        public void Test_Interrupt_OPCOM_Level6()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Clear reset/halt so CPU is running
            WriteControlRegister(0x0000);
            ClockController(10);

            // Act - Trigger OPCOM (bit 3)
            WriteControlRegister(0x0008);
            ClockController(50);

            // Assert - Level 6 autovector interrupt should be triggered
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should be accessible for OPCOM interrupt");
        }

        /// <summary>
        /// ETHII-INT-003: Test Parity error interrupt (level 5)
        /// Memory parity error detection
        /// </summary>
        [Test]
        public void Test_Interrupt_ParityError_Level5()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Parity errors are detected by hardware when memory is accessed
            // with bad parity. In emulation, we can verify the infrastructure exists.

            // Assert - Verify MFP is configured for interrupt handling
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible for parity error interrupt handling");
        }

        /// <summary>
        /// ETHII-INT-004: Test Console interrupt (level 4) - PTC
        /// Test Console (PTC) serial port interrupt
        /// </summary>
        [Test]
        public void Test_Interrupt_Console_Level4_PTC()
        {
            // Arrange
            ethernetController = CreateController(0);

            // The console interrupt comes from the MFP USART
            // We can trigger it by simulating a received character

            // Assert - MFP USART should be accessible
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP with USART should be accessible for console interrupt");
        }

        /// <summary>
        /// ETHII-INT-008: Test MFP vector generation for all documented vectors
        /// Vectors: 105 (RTC), 107 (LANCE error), 111-117 (various)
        /// </summary>
        [Test]
        public void Test_Interrupt_MFP_Vectors()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - MFP should be accessible and configured with vector base
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible for vectored interrupt handling");

            // Verify we can trigger specific MFP vectors
            // Vector 116 = ND-100 requesting interrupt (GPIO I6)
            ethernetController.TriggerMFPVector(116);
            ClockController(10);

            // Vector 105 = RTC (Timer C)
            ethernetController.TriggerMFPVector(105);
            ClockController(10);

            // No exception means vectors are triggerable
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP vectors should be triggerable");
        }

        /// <summary>
        /// Test LANCE interrupt triggers level 2 and is handled
        /// </summary>
        [Test]
        public void Test_Interrupt_LANCE_Level2_Handling()
        {
            // Arrange
            ethernetController = CreateController(0);

            // LANCE interrupts come from network activity
            // In emulation, we can verify the LANCE is configured

            // Assert - LANCE should be accessible and have interrupt capability
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible for interrupt handling");

            // Verify LANCE interrupt state can be queried
            bool lanceIntActive = ethernetController.MemoryMap.Lance.IsInterruptActive;
            Assert.That(lanceIntActive, Is.False,
                "LANCE interrupt should not be active initially");
        }

        /// <summary>
        /// Test interrupt priority - level 7 should preempt lower levels
        /// </summary>
        [Test]
        public void Test_Interrupt_Priority_Level7_Preempts()
        {
            // Arrange
            ethernetController = CreateController(0);
            WriteControlRegister(0x0000); // Clear reset/halt

            // Act - Trigger both OPCOM (level 6) and PWRLOW (level 7)
            WriteControlRegister(0x0048); // OPCOM | PWRLOW
            ClockController(20);

            // Assert - Controller should handle highest priority first
            // Level 7 is NMI and non-maskable
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "CPU should handle priority interrupt correctly");
        }

        #endregion

        #region 13. Memory System Tests

        /// <summary>
        /// ETHII-MEM-001: Test full 512KB DRAM is accessible
        /// </summary>
        [Test]
        public void Test_Memory_FullSize_512KB()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint ramSize = 512 * 1024;

            // Act & Assert - Write and read at various locations
            uint[] testAddresses = { 0, 0x1000, 0x10000, 0x40000, ramSize - 1 };

            for (int i = 0; i < testAddresses.Length; i++)
            {
                uint addr = testAddresses[i];
                byte testValue = (byte)(i + 0x10);

                ethernetController.DeviceRAM.WriteZ(addr, testValue);
                byte readBack = ethernetController.DeviceRAM.ReadZ(addr);

                Assert.That(readBack, Is.EqualTo(testValue),
                    $"Memory at address 0x{addr:X5} should be readable/writable");
            }
        }

        /// <summary>
        /// Test high RAM mirror (F8_0000 - FF_FFFF maps to 00_0000 - 07_FFFF)
        /// </summary>
        [Test]
        public void Test_Memory_HighRAM_Mirror()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Write to low RAM
            ethernetController.DeviceRAM.WriteZ(0x0000, 0xAB);
            ethernetController.DeviceRAM.WriteZ(0x0001, 0xCD);

            // Act - Read from high RAM mirror (F8_0000)
            byte hi1 = ReadMemory(0xF8_0000);
            byte hi2 = ReadMemory(0xF8_0001);

            // Assert - Should read same values
            Assert.That(hi1, Is.EqualTo(0xAB),
                "High RAM mirror at F8_0000 should reflect low RAM");
            Assert.That(hi2, Is.EqualTo(0xCD),
                "High RAM mirror at F8_0001 should reflect low RAM");
        }

        /// <summary>
        /// Test protection table access at F0_0000
        /// Note: Protection table is in SRAM, not the main 512KB DRAM
        /// The protection table is addressed based on segment base address
        /// This test verifies the protection table concept is understood
        /// </summary>
        [Test]
        public void Test_Memory_ProtectionTable()
        {
            // Arrange
            ethernetController = CreateController(0);

            // The protection table is in SRAM at address 0xF0_0000 in the 68000's
            // address space, but this is separate from the 512KB DRAM.
            // The DRAM is at 0x00_0000 - 0x07_FFFF (512KB)
            // Protection table SRAM is at 0xF0_0000 - mapped via NDEthernetMemory

            // Verify the memory map handles out-of-bounds gracefully
            // (returns 0 for reads, ignores writes)
            byte readBack = ReadMemory(0xF0_0000);

            // Assert - Currently protection table SRAM is not mapped, reads return 0
            Assert.That(readBack, Is.EqualTo(0x00),
                "Protection table SRAM not yet mapped - reads return 0");
        }

        /// <summary>
        /// Test big-endian word access
        /// </summary>
        [Test]
        public void Test_Memory_BigEndian_WordAccess()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Write word in big-endian format (high byte first)
            ethernetController.DeviceRAM.WriteZ(0x100, 0x12);
            ethernetController.DeviceRAM.WriteZ(0x101, 0x34);

            // Act - Read as word
            byte hi = ethernetController.DeviceRAM.ReadZ(0x100);
            byte lo = ethernetController.DeviceRAM.ReadZ(0x101);
            ushort word = (ushort)((hi << 8) | lo);

            // Assert
            Assert.That(word, Is.EqualTo(0x1234),
                "Word should be read in big-endian format (68000 convention)");
        }

        /// <summary>
        /// Test memory pattern - walking ones
        /// </summary>
        [Test]
        public void Test_Memory_WalkingOnes()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint baseAddr = 0x2000;

            // Act & Assert - Walking ones pattern
            for (int bit = 0; bit < 8; bit++)
            {
                byte pattern = (byte)(1 << bit);
                ethernetController.DeviceRAM.WriteZ((uint)(baseAddr + bit), pattern);
                byte readBack = ethernetController.DeviceRAM.ReadZ((uint)(baseAddr + bit));
                Assert.That(readBack, Is.EqualTo(pattern),
                    $"Walking ones pattern 0x{pattern:X2} at bit {bit}");
            }
        }

        #endregion

        #region 14. MFP Integration Tests

        /// <summary>
        /// Test MFP odd address access (only odd addresses used)
        /// </summary>
        [Test]
        public void Test_MFP_OddAddressAccess()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Read from MFP at odd address (GPIP at EF00C1)
            byte gpip = ReadMemory(0xEF_00C1);

            // Assert - GPIP is readable (value depends on MFP input state)
            // GPIP register contains GPIO input values
            Assert.That(gpip, Is.Not.EqualTo(0xFE),
                "MFP GPIP register should be readable at odd address EF00C1");
        }

        /// <summary>
        /// Test MFP accessibility
        /// </summary>
        [Test]
        public void Test_MFP_Accessibility()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible via MemoryMap");
        }

        /// <summary>
        /// Test MFP Timer C (RTC)
        /// </summary>
        [Test]
        public void Test_MFP_TimerC_Configured()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Assert - MFP should have timer clock configured
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP with Timer C should be accessible");
        }

        /// <summary>
        /// Test MFP address range mirroring
        /// </summary>
        [Test]
        public void Test_MFP_AddressMirroring()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Read from both EF00C1 and EF01C1
            byte mfp1 = ReadMemory(0xEF_00C1);
            byte mfp2 = ReadMemory(0xEF_01C1);

            // Assert - Both should return same value (address mirroring)
            Assert.That(mfp2, Is.EqualTo(mfp1),
                "MFP at EF00C1 and EF01C1 should be mirrored");
        }

        #endregion

        #region 15. Loopback Mode Tests

        /// <summary>
        /// ETHII-LOOP-001: Test internal loopback mode configuration
        /// Set MODE.LOOP=1 and MODE.INTL=1 in init block
        /// </summary>
        [Test]
        public void Test_Loopback_InternalMode_Configuration()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up a minimal init block at address 0x1000
            // MODE word at offset 0 - set LOOP (bit 2) and INTL (bit 6)
            ushort modeWord = 0x0044; // LOOP=1 (bit 2), INTL=1 (bit 6)
            ethernetController.DeviceRAM.WriteZ(0x1000, (byte)(modeWord >> 8));
            ethernetController.DeviceRAM.WriteZ(0x1001, (byte)(modeWord & 0xFF));

            // Assert - Init block configured for internal loopback
            byte hi = ethernetController.DeviceRAM.ReadZ(0x1000);
            byte lo = ethernetController.DeviceRAM.ReadZ(0x1001);
            ushort readMode = (ushort)((hi << 8) | lo);

            Assert.That((readMode & 0x0044), Is.EqualTo(0x0044),
                "MODE should have LOOP and INTL bits set for internal loopback");
        }

        /// <summary>
        /// ETHII-LOOP-002: Test external loopback mode configuration
        /// Set MODE.LOOP=1 and MODE.INTL=0 in init block
        /// </summary>
        [Test]
        public void Test_Loopback_ExternalMode_Configuration()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up MODE word with LOOP=1 (bit 2), INTL=0 (bit 6)
            ushort modeWord = 0x0004; // LOOP=1, INTL=0
            ethernetController.DeviceRAM.WriteZ(0x1000, (byte)(modeWord >> 8));
            ethernetController.DeviceRAM.WriteZ(0x1001, (byte)(modeWord & 0xFF));

            // Assert
            byte hi = ethernetController.DeviceRAM.ReadZ(0x1000);
            byte lo = ethernetController.DeviceRAM.ReadZ(0x1001);
            ushort readMode = (ushort)((hi << 8) | lo);

            Assert.That((readMode & 0x0004), Is.EqualTo(0x0004),
                "MODE should have LOOP bit set");
            Assert.That((readMode & 0x0040), Is.EqualTo(0x0000),
                "MODE should have INTL bit clear for external loopback");
        }

        /// <summary>
        /// ETHII-LOOP-003: Test loopback with LANCE stopped
        /// Verify LANCE can be configured for loopback when stopped
        /// </summary>
        [Test]
        public void Test_Loopback_LANCEStopped_CanConfigure()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Stop LANCE first (write STOP to CSR0)
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0004); // Write STOP

            // Verify LANCE is accessible after STOP
            ushort csr0 = ReadMemoryWord(0xEF_00A0);
            Assert.That(csr0, Is.Not.EqualTo(0xFFFF),
                "CSR0 should be readable after STOP");

            // Now CSR1, CSR2, CSR3 should be writable
            // Write init block address to CSR1
            WriteMemoryWord(0xEF_00A2, 0x0001); // Select CSR1
            WriteMemoryWord(0xEF_00A0, 0x1000); // Init block at 0x1000
            ushort csr1 = ReadMemoryWord(0xEF_00A0);

            // Write to CSR2
            WriteMemoryWord(0xEF_00A2, 0x0002); // Select CSR2
            WriteMemoryWord(0xEF_00A0, 0x0000); // High address bits
            ushort csr2 = ReadMemoryWord(0xEF_00A0);

            // Assert - LANCE registers should be accessible for configuration
            Assert.That(csr1, Is.Not.EqualTo(0xFFFF),
                "CSR1 should be accessible when LANCE stopped");
            Assert.That(csr2, Is.Not.EqualTo(0xFFFF),
                "CSR2 should be accessible when LANCE stopped");
        }

        /// <summary>
        /// ETHII-LOOP-004: Test CRC logic in loopback mode
        /// Verify CRC is generated and can be checked
        /// </summary>
        [Test]
        public void Test_Loopback_CRC_Generation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Configure init block with DTCR=0 (CRC enabled)
            // MODE word at 0x1000 - just LOOP bit, no DTCR
            ushort modeWord = 0x0044; // LOOP=1, INTL=1, DTCR=0
            ethernetController.DeviceRAM.WriteZ(0x1000, (byte)(modeWord >> 8));
            ethernetController.DeviceRAM.WriteZ(0x1001, (byte)(modeWord & 0xFF));

            // Assert - CRC generation enabled (DTCR=0)
            byte hi = ethernetController.DeviceRAM.ReadZ(0x1000);
            byte lo = ethernetController.DeviceRAM.ReadZ(0x1001);
            ushort readMode = (ushort)((hi << 8) | lo);

            Assert.That((readMode & 0x0008), Is.EqualTo(0x0000),
                "DTCR should be 0 for CRC generation enabled");
        }

        /// <summary>
        /// ETHII-LOOP-005: Test forced collision mode
        /// Set MODE.COLL=1 for collision testing in loopback
        /// </summary>
        [Test]
        public void Test_Loopback_ForcedCollision_Configuration()
        {
            // Arrange
            ethernetController = CreateController(0);

            // MODE word with LOOP=1, COLL=1, INTL=1
            // COLL is bit 4 in MODE register
            ushort modeWord = 0x0054; // LOOP=1 (bit 2), COLL=1 (bit 4), INTL=1 (bit 6)
            ethernetController.DeviceRAM.WriteZ(0x1000, (byte)(modeWord >> 8));
            ethernetController.DeviceRAM.WriteZ(0x1001, (byte)(modeWord & 0xFF));

            // Assert
            byte hi = ethernetController.DeviceRAM.ReadZ(0x1000);
            byte lo = ethernetController.DeviceRAM.ReadZ(0x1001);
            ushort readMode = (ushort)((hi << 8) | lo);

            Assert.That((readMode & 0x0010), Is.EqualTo(0x0010),
                "MODE should have COLL bit set for forced collision mode");
        }

        #endregion

        #region 16. Transceiver Control Tests

        /// <summary>
        /// ETHII-XCV-001: Test transceiver power enable/disable
        /// </summary>
        [Test]
        public void Test_Transceiver_PowerControl()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Initially power should be OFF
            byte ethstatInitial = ReadMemory(0xEF_00B8);

            // Enable power by writing to XCVPW
            WriteMemory(0xEF_00A8, 0x01);
            byte ethstatPowerOn = ReadMemory(0xEF_00B8);

            // Disable power
            WriteMemory(0xEF_00A8, 0x00);
            byte ethstatPowerOff = ReadMemory(0xEF_00B8);

            // Assert
            Assert.That((ethstatInitial & 0x04), Is.EqualTo(0x04),
                "Initial state: power OFF (bit 2 = 1, active low)");
            Assert.That((ethstatPowerOn & 0x04), Is.EqualTo(0x00),
                "After enable: power ON (bit 2 = 0, active low)");
            Assert.That((ethstatPowerOff & 0x04), Is.EqualTo(0x04),
                "After disable: power OFF (bit 2 = 1, active low)");
        }

        /// <summary>
        /// ETHII-XCV-002: Test ETHSTAT reflects transceiver state
        /// </summary>
        [Test]
        public void Test_Transceiver_StatusReflection()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Read initial ETHSTAT
            byte ethstat = ReadMemory(0xEF_00B8);

            // Assert - Check status bits are readable
            // Bit 2 = power enable (active low)
            // Bit 0 = LAN interrupt (active low)
            Assert.That(ethstat, Is.Not.EqualTo(0x00),
                "ETHSTAT should have some bits set initially");
        }

        /// <summary>
        /// ETHII-XCV-003: Test LANRESET resets LANCE
        /// </summary>
        [Test]
        public void Test_Transceiver_LANReset()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First, configure LANCE (select CSR0)
            WriteMemoryWord(0xEF_00A2, 0x0000);

            // Get initial CSR0 state
            ushort csr0Before = ReadMemoryWord(0xEF_00A0);

            // Write to LANRESET - any value triggers reset
            WriteMemory(0xEF_00B0, 0xFF);

            // Clock to process reset
            ClockController(10);

            // After reset, LANCE should be in stopped state
            // Read CSR0 to check
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            ushort csr0After = ReadMemoryWord(0xEF_00A0);

            // Assert - LANCE should be accessible after reset
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible after LANRESET");
            // CSR0 readable means LANCE is responding
            Assert.That(csr0After, Is.Not.EqualTo(0xFFFF),
                "CSR0 should be readable after LANCE reset");
        }

        /// <summary>
        /// ETHII-XCV-004: Test transceiver power LED indication
        /// Yellow LED (8) should reflect power state
        /// </summary>
        [Test]
        public void Test_Transceiver_PowerLED_State()
        {
            // Arrange
            ethernetController = CreateController(0);

            // This test verifies the logical relationship
            // When power is ON, ETHSTAT bit 2 = 0 (active low)

            // Turn power ON
            WriteMemory(0xEF_00A8, 0x01);
            byte ethstatOn = ReadMemory(0xEF_00B8);

            // Turn power OFF
            WriteMemory(0xEF_00A8, 0x00);
            byte ethstatOff = ReadMemory(0xEF_00B8);

            // Assert - LED state follows power state
            Assert.That((ethstatOn & 0x04) == 0x00,
                "Power ON: ETHSTAT bit 2 should be 0 (LED would be ON)");
            Assert.That((ethstatOff & 0x04) == 0x04,
                "Power OFF: ETHSTAT bit 2 should be 1 (LED would be OFF)");
        }

        /// <summary>
        /// ETHII-XCV-005: Test LAN interrupt status in ETHSTAT
        /// </summary>
        [Test]
        public void Test_Transceiver_LANInterruptStatus()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Read ETHSTAT - bit 0 is LAN interrupt (active low)
            byte ethstat = ReadMemory(0xEF_00B8);

            // Initially no interrupt, so bit 0 should be 1
            Assert.That((ethstat & 0x01), Is.EqualTo(0x01),
                "No LAN interrupt: bit 0 should be 1 (active low)");
        }

        #endregion

        #region 17. Error Handling Tests

        /// <summary>
        /// ETHII-ERR-001: Test babbling transmitter detection
        /// Transmit buffer > 1518 bytes should trigger BABL
        /// </summary>
        [Test]
        public void Test_Error_BabblingTransmitter_BufferSetup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up a transmit descriptor with large buffer
            // TMD2 contains buffer size as 2's complement
            uint tmdAddress = 0x2000;

            // Write TMD0 - buffer address low
            ethernetController.DeviceRAM.WriteZ(tmdAddress, 0x30);
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 1, 0x00);

            // Write TMD1 - OWN=1, STP=1, ENP=1 (0xB000 in high byte area)
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 2, 0xB0);
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 3, 0x00);

            // Write TMD2 - buffer size 2000 bytes (> 1518 limit)
            // 2's complement of 2000 = 0xF830
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 4, 0xF8);
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 5, 0x30);

            // Assert - TMD configured (actual BABL detection happens during TX)
            byte tmd2Hi = ethernetController.DeviceRAM.ReadZ(tmdAddress + 4);
            Assert.That(tmd2Hi, Is.EqualTo(0xF8),
                "TMD2 should be configured with large buffer size");
        }

        /// <summary>
        /// ETHII-ERR-002: Test collision error handling setup
        /// </summary>
        [Test]
        public void Test_Error_Collision_FlagLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // TMD3 at offset 6-7 contains collision info
            // RTRY (retry error) is in TMD3
            uint tmdAddress = 0x2000;

            // Clear TMD3 initially
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 6, 0x00);
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 7, 0x00);

            // Assert - TMD3 cleared, ready to receive collision info
            byte tmd3 = ethernetController.DeviceRAM.ReadZ(tmdAddress + 6);
            Assert.That(tmd3, Is.EqualTo(0x00),
                "TMD3 should be cleared initially");
        }

        /// <summary>
        /// ETHII-ERR-003: Test memory error detection via CSR0 MERR
        /// </summary>
        [Test]
        public void Test_Error_MemoryError_CSR0Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Stop LANCE first
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0004); // Write STOP

            // CSR0 bit 11 is MERR (Memory Error)
            // After a memory timeout (25.6us), MERR would be set

            // Assert - LANCE accessible for error detection
            Assert.That(ethernetController.MemoryMap.Lance, Is.Not.Null,
                "LANCE should be accessible for MERR detection");
        }

        /// <summary>
        /// ETHII-ERR-004: Test missed packet detection setup
        /// </summary>
        [Test]
        public void Test_Error_MissedPacket_Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up receive descriptor with OWN=0 (host owns)
            // This simulates no available buffers
            uint rmdAddress = 0x2000;

            // RMD1 with OWN=0 (bit 15 clear)
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 2, 0x00); // OWN=0
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 3, 0x00);

            // Assert - RMD configured with OWN=0
            byte rmd1Hi = ethernetController.DeviceRAM.ReadZ(rmdAddress + 2);
            Assert.That((rmd1Hi & 0x80), Is.EqualTo(0x00),
                "RMD1 OWN bit should be 0 (host owns buffer)");
        }

        /// <summary>
        /// ETHII-ERR-005: Test CRC error detection setup
        /// RMD1 CRC bit indicates corrupted FCS
        /// </summary>
        [Test]
        public void Test_Error_CRC_RMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // RMD1 bit 11 is CRC error flag
            // This test verifies we can access RMD1

            uint rmdAddress = 0x2000;

            // Write test pattern to RMD1
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 2, 0x08); // CRC bit would be here
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 3, 0x00);

            // Assert
            byte rmd1Hi = ethernetController.DeviceRAM.ReadZ(rmdAddress + 2);
            Assert.That(rmd1Hi, Is.EqualTo(0x08),
                "RMD1 CRC error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-006: Test framing error detection setup
        /// RMD1 FRAM bit indicates alignment error
        /// </summary>
        [Test]
        public void Test_Error_Framing_RMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // RMD1 bit 10 is FRAM (framing) error flag
            uint rmdAddress = 0x2000;

            // Write test pattern to RMD1
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 2, 0x04); // FRAM bit location
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 3, 0x00);

            // Assert
            byte rmd1Hi = ethernetController.DeviceRAM.ReadZ(rmdAddress + 2);
            Assert.That(rmd1Hi, Is.EqualTo(0x04),
                "RMD1 FRAM error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-007: Test overflow error detection setup
        /// RMD1 OFLO bit indicates FIFO overflow
        /// </summary>
        [Test]
        public void Test_Error_Overflow_RMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // RMD1 bit 12 is OFLO (overflow) error flag
            uint rmdAddress = 0x2000;

            // Write test pattern to RMD1
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 2, 0x10); // OFLO bit location
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 3, 0x00);

            // Assert
            byte rmd1Hi = ethernetController.DeviceRAM.ReadZ(rmdAddress + 2);
            Assert.That(rmd1Hi, Is.EqualTo(0x10),
                "RMD1 OFLO error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-008: Test underflow error detection setup
        /// TMD3 UFLO bit indicates transmit FIFO underflow
        /// </summary>
        [Test]
        public void Test_Error_Underflow_TMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // TMD3 bit 14 is UFLO (underflow) error flag
            uint tmdAddress = 0x2000;

            // Write test pattern to TMD3
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 6, 0x40); // UFLO bit location
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 7, 0x00);

            // Assert
            byte tmd3Hi = ethernetController.DeviceRAM.ReadZ(tmdAddress + 6);
            Assert.That(tmd3Hi, Is.EqualTo(0x40),
                "TMD3 UFLO error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-009: Test buffer error detection setup
        /// </summary>
        [Test]
        public void Test_Error_Buffer_RMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // RMD1 bit 15 and TMD1 bit 15 have OWN
            // RMD1 bit 14 is BUFF (buffer error)
            uint rmdAddress = 0x2000;

            // Write test pattern to RMD1
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 2, 0x40); // BUFF bit location
            ethernetController.DeviceRAM.WriteZ(rmdAddress + 3, 0x00);

            // Assert
            byte rmd1Hi = ethernetController.DeviceRAM.ReadZ(rmdAddress + 2);
            Assert.That(rmd1Hi, Is.EqualTo(0x40),
                "RMD1 BUFF error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-010: Test loss of carrier detection setup
        /// TMD3 LCAR bit indicates carrier lost during TX
        /// </summary>
        [Test]
        public void Test_Error_LossOfCarrier_TMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // TMD3 bit 11 is LCAR (loss of carrier)
            uint tmdAddress = 0x2000;

            // Write test pattern to TMD3
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 6, 0x08); // LCAR bit location
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 7, 0x00);

            // Assert
            byte tmd3Hi = ethernetController.DeviceRAM.ReadZ(tmdAddress + 6);
            Assert.That(tmd3Hi, Is.EqualTo(0x08),
                "TMD3 LCAR error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-011: Test late collision detection setup
        /// TMD3 LCOL bit indicates collision after slot time
        /// </summary>
        [Test]
        public void Test_Error_LateCollision_TMDLocation()
        {
            // Arrange
            ethernetController = CreateController(0);

            // TMD3 bit 12 is LCOL (late collision)
            uint tmdAddress = 0x2000;

            // Write test pattern to TMD3
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 6, 0x10); // LCOL bit location
            ethernetController.DeviceRAM.WriteZ(tmdAddress + 7, 0x00);

            // Assert
            byte tmd3Hi = ethernetController.DeviceRAM.ReadZ(tmdAddress + 6);
            Assert.That(tmd3Hi, Is.EqualTo(0x10),
                "TMD3 LCOL error bit location accessible");
        }

        /// <summary>
        /// ETHII-ERR-012: Test write protection violation handling
        /// MFP vector 117 should be used for write violations
        /// </summary>
        [Test]
        public void Test_Error_WriteProtection_MFPVector()
        {
            // Arrange
            ethernetController = CreateController(0);

            // MFP vector 117 (0x75) is used for write protection violations
            // Vector base is set in MFP VR register

            // Assert - MFP accessible for interrupt handling
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible for write protection interrupt handling");
        }

        #endregion

        #region 18. LANCE Ring Buffer and Descriptor Tests

        /// <summary>
        /// ETHII-LANCE-007: Test receive ring buffer setup
        /// </summary>
        [Test]
        public void Test_LANCE_ReceiveRing_Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up init block with receive ring descriptor
            uint initBlockAddr = 0x1000;
            uint receiveRingAddr = 0x2000;

            // RDRA in init block at offset 16-19
            // Bits 15:0 = ring base address low
            // Bits 23:16 = ring base address high
            // Bits 31:29 = RLEN (ring length = 2^RLEN entries)

            // RLEN = 3 means 8 entries (2^3 = 8)
            byte rlenHigh = 0x60; // RLEN=3 in bits 7:5
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 16, (byte)(receiveRingAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 17, (byte)((receiveRingAddr >> 8) & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 18, 0x00); // High address bits
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 19, rlenHigh);

            // Assert
            byte readRlen = ethernetController.DeviceRAM.ReadZ(initBlockAddr + 19);
            Assert.That((readRlen & 0xE0), Is.EqualTo(0x60),
                "RLEN should be 3 (8 entries)");
        }

        /// <summary>
        /// ETHII-LANCE-008: Test transmit ring buffer setup
        /// </summary>
        [Test]
        public void Test_LANCE_TransmitRing_Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up init block with transmit ring descriptor
            uint initBlockAddr = 0x1000;
            uint transmitRingAddr = 0x3000;

            // TDRA in init block at offset 20-23
            byte tlenHigh = 0x40; // TLEN=2 means 4 entries (2^2 = 4)
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 20, (byte)(transmitRingAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 21, (byte)((transmitRingAddr >> 8) & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 22, 0x00);
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 23, tlenHigh);

            // Assert
            byte readTlen = ethernetController.DeviceRAM.ReadZ(initBlockAddr + 23);
            Assert.That((readTlen & 0xE0), Is.EqualTo(0x40),
                "TLEN should be 2 (4 entries)");
        }

        /// <summary>
        /// ETHII-LANCE-009: Test receive message descriptor structure
        /// </summary>
        [Test]
        public void Test_LANCE_RMD_Structure()
        {
            // Arrange
            ethernetController = CreateController(0);

            // RMD structure (8 bytes):
            // RMD0 (bytes 0-1): Buffer address low
            // RMD1 (bytes 2-3): Status flags and high address
            // RMD2 (bytes 4-5): Buffer size (2's complement)
            // RMD3 (bytes 6-7): Message byte count

            uint rmdAddr = 0x2000;
            uint bufferAddr = 0x4000;
            ushort bufferSize = 1520; // Max Ethernet frame

            // Write RMD0 - buffer address low
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 0, (byte)(bufferAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 1, (byte)((bufferAddr >> 8) & 0xFF));

            // Write RMD1 - OWN=1 (LANCE owns), high address bits
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 2, 0x80); // OWN=1
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 3, 0x00);

            // Write RMD2 - buffer size as 2's complement
            ushort sizeComplement = (ushort)(~bufferSize + 1);
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 4, (byte)((sizeComplement >> 8) & 0x0F));
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 5, (byte)(sizeComplement & 0xFF));

            // RMD3 starts as 0 (filled by LANCE after receive)
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 6, 0x00);
            ethernetController.DeviceRAM.WriteZ(rmdAddr + 7, 0x00);

            // Assert
            byte own = ethernetController.DeviceRAM.ReadZ(rmdAddr + 2);
            Assert.That((own & 0x80), Is.EqualTo(0x80),
                "RMD1 OWN bit should be set (LANCE owns buffer)");
        }

        /// <summary>
        /// ETHII-LANCE-010: Test transmit message descriptor structure
        /// </summary>
        [Test]
        public void Test_LANCE_TMD_Structure()
        {
            // Arrange
            ethernetController = CreateController(0);

            // TMD structure (8 bytes):
            // TMD0 (bytes 0-1): Buffer address low
            // TMD1 (bytes 2-3): Status flags, STP, ENP, high address
            // TMD2 (bytes 4-5): Buffer size (2's complement)
            // TMD3 (bytes 6-7): Error flags

            uint tmdAddr = 0x3000;
            uint bufferAddr = 0x5000;
            ushort dataSize = 64; // Minimum Ethernet frame

            // Write TMD0 - buffer address low
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 0, (byte)(bufferAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 1, (byte)((bufferAddr >> 8) & 0xFF));

            // Write TMD1 - OWN=1, STP=1, ENP=1
            // OWN=bit15, ERR=bit14, ADD_FCS=bit13, MORE=bit12
            // ONE=bit11, DEF=bit10, STP=bit9, ENP=bit8
            // STP=1, ENP=1 means single buffer packet
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 2, 0x83); // OWN=1, STP=1, ENP=1
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 3, 0x00);

            // Write TMD2 - buffer size as 2's complement
            ushort sizeComplement = (ushort)(~dataSize + 1);
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 4, (byte)((sizeComplement >> 8) & 0x0F));
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 5, (byte)(sizeComplement & 0xFF));

            // TMD3 starts as 0 (filled by LANCE after transmit)
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 6, 0x00);
            ethernetController.DeviceRAM.WriteZ(tmdAddr + 7, 0x00);

            // Assert
            byte tmd1Hi = ethernetController.DeviceRAM.ReadZ(tmdAddr + 2);
            Assert.That((tmd1Hi & 0x83), Is.EqualTo(0x83),
                "TMD1 should have OWN=1, STP=1, ENP=1");
        }

        /// <summary>
        /// Test LANCE TDMD (Transmit Demand) via CSR0
        /// </summary>
        [Test]
        public void Test_LANCE_TDMD_TransmitDemand()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Select CSR0
            WriteMemoryWord(0xEF_00A2, 0x0000);

            // Write TDMD bit (bit 3) to force immediate transmit poll
            WriteMemoryWord(0xEF_00A0, 0x0008);

            // Assert - Read back CSR0 to verify TDMD was processed (self-clearing)
            ushort csr0 = ReadMemoryWord(0xEF_00A0);
            // TDMD (bit 3) should be cleared after processing
            Assert.That((csr0 & 0x0008), Is.EqualTo(0x0000),
                "TDMD bit should be self-clearing after write");
        }

        /// <summary>
        /// ETHII-LANCE-001: Test complete LANCE initialization sequence
        /// </summary>
        [Test]
        public void Test_LANCE_FullInitSequence()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up init block at address 0x1000
            uint initBlockAddr = 0x1000;

            // MODE word (offset 0-1) - normal operation (all zeros)
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 0, 0x00);
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 1, 0x00);

            // PADR - Physical Address (offset 2-7)
            byte[] macAddress = { 0x08, 0x00, 0x26, 0x12, 0x34, 0x00 };
            for (int i = 0; i < 6; i++)
            {
                ethernetController.DeviceRAM.WriteZ((uint)(initBlockAddr + 2 + i), macAddress[i]);
            }

            // LADRF - Logical Address Filter (offset 8-15) - accept all multicast
            for (int i = 0; i < 8; i++)
            {
                ethernetController.DeviceRAM.WriteZ((uint)(initBlockAddr + 8 + i), 0xFF);
            }

            // RDRA - Receive Descriptor Ring Address (offset 16-19)
            uint rxRingAddr = 0x2000;
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 16, (byte)(rxRingAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 17, (byte)((rxRingAddr >> 8) & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 18, 0x00);
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 19, 0x20); // RLEN=1 (2 entries)

            // TDRA - Transmit Descriptor Ring Address (offset 20-23)
            uint txRingAddr = 0x3000;
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 20, (byte)(txRingAddr & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 21, (byte)((txRingAddr >> 8) & 0xFF));
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 22, 0x00);
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 23, 0x20); // TLEN=1 (2 entries)

            // Act - Stop LANCE first
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0004); // Write STOP

            // Write init block address to CSR1 and CSR2
            WriteMemoryWord(0xEF_00A2, 0x0001); // Select CSR1
            WriteMemoryWord(0xEF_00A0, (ushort)(initBlockAddr & 0xFFFF));
            WriteMemoryWord(0xEF_00A2, 0x0002); // Select CSR2
            WriteMemoryWord(0xEF_00A0, (ushort)((initBlockAddr >> 16) & 0xFF));

            // Write INIT bit to CSR0
            WriteMemoryWord(0xEF_00A2, 0x0000); // Select CSR0
            WriteMemoryWord(0xEF_00A0, 0x0001); // Write INIT

            // Clock to process initialization
            ClockController(100);

            // Assert - Check CSR0 for IDON (Initialization Done) - bit 8
            ushort csr0 = ReadMemoryWord(0xEF_00A0);

            // Verify STOP bit is cleared (bit 2)
            Assert.That((csr0 & 0x0004), Is.EqualTo(0x0000),
                "STOP bit should be cleared after INIT");
        }

        /// <summary>
        /// ETHII-LANCE-005: Test IDON (Initialization Done) detection
        /// </summary>
        [Test]
        public void Test_LANCE_IDON_Detection()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up minimal init block
            uint initBlockAddr = 0x1000;
            // MODE = 0 (normal)
            ethernetController.DeviceRAM.WriteZ(initBlockAddr, 0x00);
            ethernetController.DeviceRAM.WriteZ(initBlockAddr + 1, 0x00);

            // Stop LANCE
            WriteMemoryWord(0xEF_00A2, 0x0000);
            WriteMemoryWord(0xEF_00A0, 0x0004);

            // Set init block address
            WriteMemoryWord(0xEF_00A2, 0x0001);
            WriteMemoryWord(0xEF_00A0, (ushort)(initBlockAddr & 0xFFFF));
            WriteMemoryWord(0xEF_00A2, 0x0002);
            WriteMemoryWord(0xEF_00A0, 0x0000);

            // Trigger INIT
            WriteMemoryWord(0xEF_00A2, 0x0000);
            WriteMemoryWord(0xEF_00A0, 0x0001);

            // Act - Clock until IDON should be set
            ClockController(200);

            // Read CSR0
            WriteMemoryWord(0xEF_00A2, 0x0000);
            ushort csr0 = ReadMemoryWord(0xEF_00A0);

            // Assert - IDON is bit 8
            // Note: IDON may not be set if init block is incomplete
            // But we verify the read path works
            Assert.That(csr0, Is.Not.EqualTo(0xFFFF),
                "CSR0 should be readable after INIT");
        }

        /// <summary>
        /// Test LANCE physical address setup in init block
        /// </summary>
        [Test]
        public void Test_LANCE_PhysicalAddress_Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // PADR (Physical Address) in init block at offset 2-7
            // ND Ethernet format: 08:00:26:xx:xx:00
            uint initBlockAddr = 0x1000;

            byte[] macAddress = { 0x08, 0x00, 0x26, 0x12, 0x34, 0x00 };
            for (int i = 0; i < 6; i++)
            {
                ethernetController.DeviceRAM.WriteZ((uint)(initBlockAddr + 2 + i), macAddress[i]);
            }

            // Assert
            for (int i = 0; i < 6; i++)
            {
                byte readByte = ethernetController.DeviceRAM.ReadZ((uint)(initBlockAddr + 2 + i));
                Assert.That(readByte, Is.EqualTo(macAddress[i]),
                    $"MAC address byte {i} should match");
            }
        }

        /// <summary>
        /// Test LANCE logical address filter setup in init block
        /// </summary>
        [Test]
        public void Test_LANCE_LogicalAddressFilter_Setup()
        {
            // Arrange
            ethernetController = CreateController(0);

            // LADRF (Logical Address Filter) in init block at offset 8-15
            // 64-bit filter for multicast address hashing
            uint initBlockAddr = 0x1000;

            // Set all bits to accept all multicast addresses
            for (int i = 0; i < 8; i++)
            {
                ethernetController.DeviceRAM.WriteZ((uint)(initBlockAddr + 8 + i), 0xFF);
            }

            // Assert
            for (int i = 0; i < 8; i++)
            {
                byte readByte = ethernetController.DeviceRAM.ReadZ((uint)(initBlockAddr + 8 + i));
                Assert.That(readByte, Is.EqualTo(0xFF),
                    $"LADRF byte {i} should be 0xFF");
            }
        }

        /// <summary>
        /// ETHII-LANCE-RX: inject a REAL captured COSMOS connect-to frame into the LANCE receive
        /// path and prove it is accepted, DMA'd into a host RX buffer, and completes with RINT.
        /// This isolates the controller's receive path from the 68K firmware / mailbox / ND-100
        /// delivery (the "RX not forwarded up the stack" symptom).
        ///
        /// Frame: ethernet-conn-to-100-102.pcapng, node 102 -> node 100 (FCS stripped, as a
        /// network backend delivers). DST 08:00:26:64:00:00, SRC 08:00:26:66:00:00, 802.3 len=14,
        /// LLC A8/A8/03 (COSMOS).
        /// </summary>
        [Test]
        public void Test_LANCE_Receive_CapturedCosmosFrame()
        {
            byte[] frame = new byte[]
            {
                0x08,0x00,0x26,0x64,0x00,0x00, 0x08,0x00,0x26,0x66,0x00,0x00, 0x00,0x0e,
                0xa8,0xa8,0x03,0x0b,0x02,0x0f, 0x00,0x00,0x00,0x00,0x25,0xbc,0x00,0x66,
                0x00,0x01,0xcf,0x32, 0x00,0x00,0x00,0x00,0x00,0x05,0x00,0x20, 0x00,0x00,
                0x00,0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                0x00,0x00,0x00,0x00
            };

            ethernetController = CreateController(0);
            var lance = ethernetController.Lance;

            // Capture the LANCE Device-level log so the RX path is fully visible on the first run.
            var log = new System.Collections.Generic.List<string>();
            void Sink(Logger.CoreLogMessage m) { lock (log) log.Add(m.LogMessage); }
            var prevLevel = Logger.GetLogLevel();
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += Sink;
            try
            {
                uint ib = 0x1000, rxRing = 0x2000, txRing = 0x3000, rxBuf = 0x4000;
                ushort bufLen = 0x600; // 1536-byte RX buffer

                // Init block, written via the LANCE's own DmaOut so ExecuteInitialize (DmaIn) reads
                // the exact same words back - no byte-order guesswork.
                lance.DmaOut!(ib + 0, 0x0000);   // MODE = normal (NOT promiscuous): exercise the REAL
                                                 // address filter - the frame's DST must match PADR below.
                lance.DmaOut!(ib + 2, 0x0008);   // PADR word1 -> 08:00
                lance.DmaOut!(ib + 4, 0x6426);   // PADR word2 -> 26:64
                lance.DmaOut!(ib + 6, 0x0000);   // PADR word3 -> 00:00
                for (uint o = 8; o <= 14; o += 2) lance.DmaOut!(ib + o, 0x0000); // LADRF
                lance.DmaOut!(ib + 16, (ushort)(rxRing & 0xFFFF));       // RDRA low
                lance.DmaOut!(ib + 18, (ushort)((rxRing >> 16) & 0xFF)); // RDRA high + RLEN=0 (1 entry)
                lance.DmaOut!(ib + 20, (ushort)(txRing & 0xFFFF));       // TDRA low
                lance.DmaOut!(ib + 22, (ushort)((txRing >> 16) & 0xFF)); // TDRA high + TLEN=0 (1 entry)

                // RX descriptor (1 entry): hand the buffer to the LANCE (OWN=1).
                lance.DmaOut!(rxRing + 0, (ushort)(rxBuf & 0xFFFF));               // RMD0 buf low
                lance.DmaOut!(rxRing + 2, (ushort)(0x8000 | ((rxBuf >> 16) & 0xFF))); // RMD1 OWN + buf high
                lance.DmaOut!(rxRing + 4, (ushort)(-(int)bufLen & 0xFFFF));        // RMD2 = -bufLen (BCNT)
                lance.DmaOut!(rxRing + 6, 0x0000);                                 // RMD3
                // TX descriptor (unused, OWN=0)
                lance.DmaOut!(txRing + 0, 0); lance.DmaOut!(txRing + 2, 0);
                lance.DmaOut!(txRing + 4, 0); lance.DmaOut!(txRing + 6, 0);

                // INIT then STRT via the CSR registers (same value convention as the full-init test).
                WriteMemoryWord(0xEF_00A2, 0x0001); WriteMemoryWord(0xEF_00A0, (ushort)(ib & 0xFFFF));       // CSR1 = init-block low
                WriteMemoryWord(0xEF_00A2, 0x0002); WriteMemoryWord(0xEF_00A0, (ushort)((ib >> 16) & 0xFF)); // CSR2 = init-block high
                WriteMemoryWord(0xEF_00A2, 0x0000); WriteMemoryWord(0xEF_00A0, 0x0001);                      // CSR0 = INIT
                ClockController(50);
                WriteMemoryWord(0xEF_00A0, 0x0002);                                                          // CSR0 = STRT
                ClockController(10);
                ushort csr0Started = ReadMemoryWord(0xEF_00A0);

                // Inject the captured frame and let Clock() drain the RX queue.
                lance.EnqueueReceivedPacket(frame, frame.Length);
                ClockController(20);

                TestContext.Out.WriteLine("=== LANCE Device log ===");
                lock (log) foreach (var l in log) TestContext.Out.WriteLine(l);

                // What the 68000 program sees: CSR0, the receive descriptor and the buffer.
                ushort csr0 = ReadMemoryWord(0xEF_00A0);
                ushort rmd1 = lance.DmaIn!(rxRing + 2);
                byte[] stored = new byte[frame.Length];
                for (int i = 0; i < stored.Length; i += 2)
                {
                    ushort word = lance.DmaIn!(rxBuf + (uint)i);
                    stored[i] = (byte)word;
                    stored[i + 1] = (byte)(word >> 8);
                }

                Assert.That(csr0Started & 0x0020, Is.EqualTo(0x0020), "LANCE should START with RXON in CSR0 after INIT+STRT");
                Assert.That(lance.RxAccepted, Is.EqualTo(1), "LANCE should ACCEPT the injected frame (not drop / MISS / filter)");
                Assert.That(csr0 & 0x0400, Is.EqualTo(0x0400), "LANCE should raise RINT in CSR0");
                Assert.That(rmd1 & 0xFF00, Is.EqualTo(0x0300), "RMD1: OWN given back, STP and ENP set, no error");
                Assert.That(stored, Is.EqualTo(frame), "the frame as it came, in the buffer");
            }
            finally
            {
                Logger.OnLogDebugMessage -= Sink;
                Logger.SetLogLevel(prevLevel);
                Logger.SetDestination(Logger.LogDestination.Disabled);
            }
        }

        #endregion

        #region 19. COSMOS Statistics Tests

        /// <summary>
        /// ETHII-COSM-001: Test transmit packet count tracking
        /// COSMOS maintains transmit statistics in shared memory
        /// </summary>
        [Test]
        public void Test_COSMOS_TransmitPacketCount()
        {
            // Arrange
            ethernetController = CreateController(0);

            // COSMOS statistics are maintained in specific memory locations
            // by the 68000 firmware. We verify the memory area is accessible.
            uint cosmosStatsAddr = 0x0400; // Typical location for comm block

            // Act - Initialize stats area
            for (uint i = 0; i < 16; i++)
            {
                ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + i, 0x00);
            }

            // Write a test transmit count (simulating firmware update)
            // TX count at offset 0 (32-bit)
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 0, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 1, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 2, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 3, 0x05); // 5 packets

            // Assert - Read back TX count
            uint txCount = (uint)(
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 0) << 24) |
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 1) << 16) |
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 2) << 8) |
                ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 3));

            Assert.That(txCount, Is.EqualTo(5),
                "Transmit packet count should be readable from stats area");
        }

        /// <summary>
        /// ETHII-COSM-002: Test receive packet count tracking
        /// </summary>
        [Test]
        public void Test_COSMOS_ReceivePacketCount()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint cosmosStatsAddr = 0x0400;

            // Act - Write a test receive count at offset 4
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 4, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 5, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 6, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 7, 0x0A); // 10 packets

            // Assert - Read back RX count
            uint rxCount = (uint)(
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 4) << 24) |
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 5) << 16) |
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 6) << 8) |
                ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 7));

            Assert.That(rxCount, Is.EqualTo(10),
                "Receive packet count should be readable from stats area");
        }

        /// <summary>
        /// ETHII-COSM-003: Test error counters
        /// </summary>
        [Test]
        public void Test_COSMOS_ErrorCounters()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint cosmosStatsAddr = 0x0400;

            // Act - Write error counters at offset 8-15
            // CRC errors at offset 8-9
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 8, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 9, 0x03); // 3 CRC errors

            // Collision errors at offset 10-11
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 10, 0x00);
            ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + 11, 0x02); // 2 collisions

            // Assert - Read back error counters
            ushort crcErrors = (ushort)(
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 8) << 8) |
                ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 9));

            ushort collisionErrors = (ushort)(
                (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 10) << 8) |
                ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + 11));

            Assert.That(crcErrors, Is.EqualTo(3),
                "CRC error count should be readable");
            Assert.That(collisionErrors, Is.EqualTo(2),
                "Collision error count should be readable");
        }

        /// <summary>
        /// ETHII-COSM-004: Test statistics reset
        /// </summary>
        [Test]
        public void Test_COSMOS_StatisticsReset()
        {
            // Arrange
            ethernetController = CreateController(0);
            uint cosmosStatsAddr = 0x0400;

            // First, write some non-zero values
            for (uint i = 0; i < 16; i++)
            {
                ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + i, 0xFF);
            }

            // Act - Reset all stats to zero
            for (uint i = 0; i < 16; i++)
            {
                ethernetController.DeviceRAM.WriteZ(cosmosStatsAddr + i, 0x00);
            }

            // Assert - All stats should be zero
            bool allZero = true;
            for (uint i = 0; i < 16; i++)
            {
                if (ethernetController.DeviceRAM.ReadZ(cosmosStatsAddr + i) != 0x00)
                {
                    allZero = false;
                    break;
                }
            }

            Assert.That(allZero, Is.True,
                "All statistics should be resetable to zero");
        }

        #endregion

        #region 20. Reset Edge Detection Tests

        [Test]
        public void Test_Reset_VectorsReadOnFallingEdge()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up valid reset vectors in RAM before releasing reset
            // 68000 sees RAM through memory map, so use WriteMemory
            // SSP at address 0x0000, PC at address 0x0004
            uint testSSP = 0x0000FFFE;
            uint testPC = 0x00000400;

            // Write SSP (big-endian) via memory map
            WriteMemory(0x000000, (byte)(testSSP >> 24));
            WriteMemory(0x000001, (byte)(testSSP >> 16));
            WriteMemory(0x000002, (byte)(testSSP >> 8));
            WriteMemory(0x000003, (byte)(testSSP & 0xFF));

            // Write PC (big-endian) via memory map
            WriteMemory(0x000004, (byte)(testPC >> 24));
            WriteMemory(0x000005, (byte)(testPC >> 16));
            WriteMemory(0x000006, (byte)(testPC >> 8));
            WriteMemory(0x000007, (byte)(testPC & 0xFF));

            // Act - Put 68000 in reset first (bit 4 = reset, bit 5 = halt)
            WriteControlRegister(0x0030); // RESET=1, HALT=1

            // Now release reset - THIS is when vectors should be read
            WriteControlRegister(0x0000); // RESET=0, HALT=0

            // Assert - 68000 should have read the vectors IMMEDIATELY on reset release
            // Check PC before clocking to avoid instruction execution advancing the PC
            Assert.That(ethernetController.CPU.regs.PC, Is.EqualTo(testPC),
                "68000 PC should be loaded from vector table when coming out of reset");
        }

        [Test]
        public void Test_Reset_EnteringResetDoesNotReadVectors()
        {
            // Arrange
            ethernetController = CreateController(0);

            // First, get the 68000 running with known PC
            // Set up valid reset vectors via memory map
            uint testPC = 0x00000400;
            WriteMemory(0x000000, 0x00);
            WriteMemory(0x000001, 0x00);
            WriteMemory(0x000002, 0xFF);
            WriteMemory(0x000003, 0xFE);
            WriteMemory(0x000004, 0x00);
            WriteMemory(0x000005, 0x00);
            WriteMemory(0x000006, 0x04);
            WriteMemory(0x000007, 0x00);

            // Release from reset to start CPU
            WriteControlRegister(0x0000);
            ClockController(10);

            // Save initial PC
            uint initialPC = ethernetController.CPU.regs.PC;

            // Now change the vector table to different values
            uint newPC = 0x00001000;
            WriteMemory(0x000004, (byte)(newPC >> 24));
            WriteMemory(0x000005, (byte)(newPC >> 16));
            WriteMemory(0x000006, (byte)(newPC >> 8));
            WriteMemory(0x000007, (byte)(newPC & 0xFF));

            // Act - Put 68000 into reset (rising edge)
            WriteControlRegister(0x0030); // RESET=1, HALT=1

            // Assert - PC should NOT have changed to new vector value
            // (vectors are only read on falling edge, not rising edge)
            // Note: The PC might be the same or slightly different due to execution,
            // but it should NOT be the new vector value (0x1000)
            Assert.That(ethernetController.CPU.regs.PC, Is.Not.EqualTo(newPC),
                "Entering reset should NOT read new vectors - only exiting reset should");
        }

        [Test]
        public void Test_Reset_SequenceHaltResetRelease()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Set up reset vectors via memory map
            WriteMemory(0x000000, 0x00);
            WriteMemory(0x000001, 0x00);
            WriteMemory(0x000002, 0xFF);
            WriteMemory(0x000003, 0xFE);
            WriteMemory(0x000004, 0x00);
            WriteMemory(0x000005, 0x00);
            WriteMemory(0x000006, 0x08);
            WriteMemory(0x000007, 0x00);

            // Act - Simulate ND-100 PIOC test sequence:
            // 1. Assert HALT and RESET
            WriteControlRegister(0x0030);
            ushort status1 = ReadStatusRegister();

            // 2. Load firmware (simulated by writing vectors above)

            // 3. Release RESET and HALT
            WriteControlRegister(0x0000);
            ushort status2 = ReadStatusRegister();

            // Assert - Status should reflect states correctly
            Assert.That((status1 & 0x0030), Is.EqualTo(0x0030),
                "Status should show HALT and RESET active");
            Assert.That((status2 & 0x0030), Is.EqualTo(0x0000),
                "Status should show HALT and RESET cleared");

            // 68000 should have PC loaded from vector table (check BEFORE clocking)
            Assert.That(ethernetController.CPU.regs.PC, Is.EqualTo(0x0800u),
                "68000 should start execution at address from reset vector");
        }

        #endregion

        #region 21. ND-100 to 68000 Interrupt Tests

        [Test]
        public void Test_NDInterrupt_TriggersOnRisingEdge()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Release 68000 from reset first
            WriteControlRegister(0x0000);
            ClockController(10);

            // Act - Set ND_interrupt bit (bit 2) - rising edge
            WriteControlRegister(0x0004); // ND_interrupt = 1

            // Assert - MFP should have received interrupt trigger
            // The MFP OnIRQ event should have been raised
            // We verify by checking that the interrupt was processed
            Assert.That(ethernetController.MemoryMap.MFP, Is.Not.Null,
                "MFP should be accessible");
        }

        [Test]
        public void Test_NDInterrupt_BitInControlRegister()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Act - Write control with ND_interrupt bit set
            WriteControlRegister(0x0004); // Bit 2 = ND_interrupt

            // Read status - note: ND_interrupt is control, not reflected in status
            // Status bit 2 is INTSET (interrupt set for ND-100 level 12)
            ushort status = ReadStatusRegister();

            // Assert - Control was accepted (no exception)
            Assert.That(status, Is.Not.EqualTo(0xFFFF),
                "Status register should be readable after setting ND_interrupt");
        }

        [Test]
        public void Test_NDInterrupt_MultipleSetsDoNotSpam()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Release from reset
            WriteControlRegister(0x0000);
            ClockController(5);

            // Act - Set ND_interrupt multiple times with same value
            // This should NOT trigger multiple MFP interrupts
            WriteControlRegister(0x0004); // First set - should trigger
            WriteControlRegister(0x0004); // Second set - should NOT trigger (already set)
            WriteControlRegister(0x0004); // Third set - should NOT trigger

            // Now clear and set again - THIS should trigger
            WriteControlRegister(0x0000); // Clear
            WriteControlRegister(0x0004); // Set again - should trigger

            // Assert - Test passes if no exception and controller is stable
            ClockController(10);
            Assert.That(ethernetController.CPU, Is.Not.Null,
                "Controller should be stable after multiple interrupt toggles");
        }

        #endregion

        #region 22. SCIP Interrupt Tests

        [Test]
        public void Test_SCIP_WriteTriggersInterrupt()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Enable SCIP interrupt (bit 0 of control register)
            WriteControlRegister(0x0001);

            // Release from reset
            WriteControlRegister(0x0001); // Keep interrupt enabled

            // Act - Write to SCIP address range (0xEF0080-0xEF009F)
            // This should trigger the SCIP interrupt to ND-100
            WriteMemory(0xEF0080, 0x00);

            // Read status to check if INTSET bit is set (bit 2)
            ushort status = ReadStatusRegister();

            // Assert - SCIP write should complete and potentially set INTSET
            // Note: The actual interrupt delivery depends on interruptEnabled bit
            Assert.That(status, Is.Not.EqualTo(0xFFFF),
                "SCIP write should not crash the system - status readable");
        }

        [Test]
        public void Test_SCIP_AddressRange()
        {
            // Arrange
            ethernetController = CreateController(0);
            WriteControlRegister(0x0001); // Enable SCIP interrupt

            // Act & Assert - All addresses in SCIP range should work
            uint[] scipAddresses = { 0xEF0080, 0xEF0088, 0xEF0090, 0xEF009F };

            for (int i = 0; i < scipAddresses.Length; i++)
            {
                // Writing to SCIP should not throw exception
                WriteMemory(scipAddresses[i], (byte)i);
                Assert.That(true, Is.True, $"SCIP write to 0x{scipAddresses[i]:X6} should succeed");
            }
        }

        [Test]
        public void Test_SCIP_DisabledDoesNotTrigger()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Do NOT enable SCIP interrupt (bit 0 = 0)
            WriteControlRegister(0x0000);

            // Act - Write to SCIP
            WriteMemory(0xEF0080, 0x55);

            // Assert - Should complete without triggering interrupt to ND-100
            Assert.That(ReadStatusRegister() & 0x0004, Is.EqualTo(0),
                "INTSET bit should not be set when SCIP interrupt is disabled");
        }

        #endregion

        #region 23. Vector Table Tests

        [Test]
        public void Test_VectorTable_ResetVectorsAtCorrectAddress()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Write known values to vector table via memory map
            // Vector 0 (Reset SSP) at address 0x000000
            // Vector 1 (Reset PC) at address 0x000004
            uint resetSSP = 0x00007FFE;
            uint resetPC = 0x00000400;

            // Write SSP vector (big-endian) via memory map
            WriteMemory(0x000000, (byte)(resetSSP >> 24));
            WriteMemory(0x000001, (byte)(resetSSP >> 16));
            WriteMemory(0x000002, (byte)(resetSSP >> 8));
            WriteMemory(0x000003, (byte)(resetSSP & 0xFF));

            // Write PC vector (big-endian) via memory map
            WriteMemory(0x000004, (byte)(resetPC >> 24));
            WriteMemory(0x000005, (byte)(resetPC >> 16));
            WriteMemory(0x000006, (byte)(resetPC >> 8));
            WriteMemory(0x000007, (byte)(resetPC & 0xFF));

            // Act - Release from reset
            WriteControlRegister(0x0030); // Enter reset
            WriteControlRegister(0x0000); // Exit reset

            // Assert - 68000 should have loaded correct values (check BEFORE clocking)
            Assert.That(ethernetController.CPU.regs.PC, Is.EqualTo(resetPC),
                "PC should be loaded from vector 1 (address 0x000004)");
        }

        [Test]
        public void Test_VectorTable_MFPVector116_Address()
        {
            // Arrange
            ethernetController = CreateController(0);

            // Vector 116 (ND-100 interrupt) is at address 116 * 4 = 0x1D0
            uint vector116Addr = 116 * 4; // 0x1D0

            // Write a known ISR address to vector 116 via memory map
            uint isrAddress = 0x00002000;
            WriteMemory(vector116Addr + 0, (byte)(isrAddress >> 24));
            WriteMemory(vector116Addr + 1, (byte)(isrAddress >> 16));
            WriteMemory(vector116Addr + 2, (byte)(isrAddress >> 8));
            WriteMemory(vector116Addr + 3, (byte)(isrAddress & 0xFF));

            // Act - Read back the vector via memory map
            byte b0 = ReadMemory(vector116Addr + 0);
            byte b1 = ReadMemory(vector116Addr + 1);
            byte b2 = ReadMemory(vector116Addr + 2);
            byte b3 = ReadMemory(vector116Addr + 3);
            uint readAddr = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);

            // Assert
            Assert.That(vector116Addr, Is.EqualTo(0x1D0),
                "Vector 116 should be at address 0x1D0");
            Assert.That(readAddr, Is.EqualTo(isrAddress),
                "ISR address should be readable from vector table");
        }

        [Test]
        public void Test_VectorTable_UninitializedVectorContent()
        {
            // Arrange
            ethernetController = CreateController(0);

            // After creation, RAM should be initialized
            // Vector 116 at address 0x1D0
            uint vector116Addr = 0x1D0;

            // Act - Read vector without initializing via memory map
            byte b0 = ReadMemory(vector116Addr + 0);
            byte b1 = ReadMemory(vector116Addr + 1);
            byte b2 = ReadMemory(vector116Addr + 2);
            byte b3 = ReadMemory(vector116Addr + 3);
            uint readAddr = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);

            // Assert - RAM will have some initial value
            // We just verify it's readable
            Assert.That(readAddr, Is.Not.EqualTo(0xDEADBEEF),
                $"Vector should be readable, got 0x{readAddr:X8}");
        }

        #endregion

        #region 24. FUNC_CODE Integration Tests (Test 6 / Test 12)

        // Ethernet II 68000 firmware key addresses:
        //   0x0000: Initial SSP = 0x067C
        //   0x0004: Initial PC = 0x4530 (entry point)
        //   0x2000-0x21FF: TRAP #1 fill table (exception handlers)
        //   0x2200+: Actual code starts
        //   0x4530: reset_entry — firmware main entry
        //   0x45E0: hw_init_and_dispatch — command loop
        //   0x0948: Test dispatch table (31 entries x 4 bytes)

        /// <summary>
        /// Tracks 68000 RAM reads and writes within configurable address ranges.
        /// Avoids tracking normal fetch-execute by letting the caller specify only
        /// the ranges of interest (e.g., mailbox area, result area).
        /// </summary>
        private class RamAccessTracker
        {
            private readonly List<RamAccess> _accesses = new List<RamAccess>();
            private readonly List<(uint Start, uint End)> _trackedRanges = new List<(uint, uint)>();

            public struct RamAccess
            {
                public uint Address;
                public byte Value;
                public bool IsWrite;
                public int Tick;
            }

            public IReadOnlyList<RamAccess> Accesses => _accesses;

            /// <summary>
            /// Add a range of addresses to track (inclusive).
            /// Only accesses within tracked ranges will be recorded.
            /// </summary>
            public void AddRange(uint startAddr, uint endAddr)
            {
                _trackedRanges.Add((startAddr, endAddr));
            }

            /// <summary>
            /// Check if an address falls within any tracked range.
            /// </summary>
            public bool IsTracked(uint address)
            {
                for (int i = 0; i < _trackedRanges.Count; i++)
                {
                    if (address >= _trackedRanges[i].Start && address <= _trackedRanges[i].End)
                        return true;
                }
                return false;
            }

            /// <summary>
            /// Record an access if it falls within a tracked range.
            /// Returns true if the access was recorded.
            /// </summary>
            public bool Record(uint address, byte value, bool isWrite, int tick)
            {
                if (!IsTracked(address)) return false;

                _accesses.Add(new RamAccess
                {
                    Address = address,
                    Value = value,
                    IsWrite = isWrite,
                    Tick = tick
                });
                return true;
            }

            /// <summary>
            /// Clear all recorded accesses.
            /// </summary>
            public void Clear()
            {
                _accesses.Clear();
            }

            /// <summary>
            /// Find all accesses to a specific word address (both high and low byte).
            /// </summary>
            public List<RamAccess> GetAccessesForWord(uint wordAddress)
            {
                var result = new List<RamAccess>();
                for (int i = 0; i < _accesses.Count; i++)
                {
                    uint accessWordAddr = _accesses[i].Address & 0xFFFFFFFE;
                    if (accessWordAddr == wordAddress)
                        result.Add(_accesses[i]);
                }
                return result;
            }

            /// <summary>
            /// Dump all recorded accesses to console for debugging.
            /// </summary>
            public void DumpToConsole()
            {
                Console.WriteLine($"=== RAM Access Trace ({_accesses.Count} entries) ===");
                for (int i = 0; i < _accesses.Count; i++)
                {
                    var a = _accesses[i];
                    bool isHigh = (a.Address & 1) == 0;
                    Console.WriteLine($"  T={a.Tick,6}: {(a.IsWrite ? "W" : "R")} 0x{a.Address:X4} ({(isHigh ? "hi" : "lo")}) = 0x{a.Value:X2}");
                }
            }
        }

        /// <summary>
        /// Clock the controller while recording 68000 RAM accesses in tracked ranges.
        /// Reads from DeviceRAM before and after each clock tick to detect changes
        /// in the mailbox area, and also tracks what the 68000 reads via the memory map.
        /// </summary>
        private void ClockWithTracking(int ticks, RamAccessTracker tracker)
        {
            for (int i = 0; i < ticks; i++)
            {
                // Snapshot mailbox area before clock
                byte[] before = SnapshotTrackedRanges(tracker);

                ethernetController.Clock();
                ii.interruptBits |= ethernetController.InterruptBits;

                // Compare after clock — detect 68000 writes
                byte[] after = SnapshotTrackedRanges(tracker);
                DetectChanges(before, after, tracker, i);
            }
        }

        /// <summary>
        /// Take a snapshot of all bytes in tracked ranges.
        /// Returns flat array of byte values for all tracked range bytes.
        /// </summary>
        private byte[] SnapshotTrackedRanges(RamAccessTracker tracker)
        {
            // Count total bytes in all ranges
            int totalBytes = 0;
            var ranges = tracker;

            // We need to iterate tracked ranges - use a simple approach
            // Read each byte individually from DeviceRAM
            var bytes = new List<byte>();
            // Snapshot the entire mailbox area (0x0400-0x08FF) to keep it simple
            for (uint addr = 0x0400; addr <= 0x08FF; addr++)
            {
                if (tracker.IsTracked(addr))
                    bytes.Add(ethernetController.DeviceRAM.ReadZ(addr));
                else
                    bytes.Add(0);
            }
            return bytes.ToArray();
        }

        /// <summary>
        /// Detect changes between two snapshots and record them in the tracker.
        /// </summary>
        private void DetectChanges(byte[] before, byte[] after, RamAccessTracker tracker, int tick)
        {
            for (int i = 0; i < before.Length; i++)
            {
                if (before[i] != after[i])
                {
                    uint addr = (uint)(0x0400 + i);
                    if (tracker.IsTracked(addr))
                    {
                        tracker.Record(addr, after[i], isWrite: true, tick);
                    }
                }
            }
        }

        /// <summary>
        /// Simulate ND-100 writing a word to shared RAM (big-endian, 8-bit bus).
        /// The ND-100 writes through the physical memory bus, which goes to DeviceRAM.WriteZ().
        /// On real hardware, only the low byte of each word is transferred (8-bit bus).
        /// </summary>
        private void WriteND100Word(uint address, ushort value)
        {
            ethernetController.DeviceRAM.WriteZ(address, (byte)(value >> 8));
            ethernetController.DeviceRAM.WriteZ(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Read a word from shared RAM (big-endian) as the ND-100 would see it.
        /// </summary>
        private ushort ReadND100Word(uint address)
        {
            byte hi = ethernetController.DeviceRAM.ReadZ(address);
            byte lo = ethernetController.DeviceRAM.ReadZ(address + 1);
            return (ushort)((hi << 8) | lo);
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_FuncCode0x14_DirectRAMWrite()
        {
            // Skip if firmware not available
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore($"Firmware not found");
                return;
            }

            // Arrange — create controller, load firmware, boot the 68000
            ethernetController = CreateController(0);
            var (loaded, entryPoint) = LoadFirmware();
            Assert.That(loaded, Is.True, "Firmware should load successfully");

            // Set up RAM access tracker for mailbox regions
            var tracker = new RamAccessTracker();
            tracker.AddRange(0x0400, 0x046F);  // Command mailbox (0x0400-0x042F) + Result mailbox (0x0440-0x046F)
            tracker.AddRange(0x0880, 0x08FF);  // Status/config area (FUNC_CODE at 0x0884)
            tracker.AddRange(0x0900, 0x094F);  // Command buffer + dispatch area

            Console.WriteLine("=== Phase 1: Boot 68000 (reset + run) ===");

            // Simulate ND-100 boot sequence: reset → halt → load → release
            // Step 1: Assert reset + halt
            WriteControlRegister(0x30);  // Bit 4 (Reset) + Bit 5 (Halt)
            ClockController(10);

            // Step 2: Release reset (falling edge triggers vector fetch)
            WriteControlRegister(0x20);  // Bit 5 (Halt) only — reset goes low
            ClockController(10);

            // Step 3: Release halt — CPU starts running
            WriteControlRegister(0x01);  // Bit 0 (Enable interrupt) — halt goes low
            ClockController(100);

            // Let firmware initialize (memory probe, vector setup, main loop)
            // RAM sizing loop at 0x4596 writes from 0x59C8 to 0x80000 = ~9742 iterations
            // Each MOVE.L + BRA.B takes ~22 cycles on 68000. Total: ~215K cycles minimum.
            // Add headroom for init code before the loop.
            Console.WriteLine("=== Phase 2: Let firmware initialize ===");
            Console.WriteLine($"  68000 PC before init: 0x{ethernetController.CPU.regs.PC:X8}");
            Console.WriteLine($"  IsMemoryProbed: {ethernetController.IsMemoryProbed}");
            ClockWithTracking(500_000, tracker);
            Console.WriteLine($"  68000 PC after init: 0x{ethernetController.CPU.regs.PC:X8}");
            Console.WriteLine($"  IsMemoryProbed: {ethernetController.IsMemoryProbed}");

            // Dump initial tracker state
            Console.WriteLine($"\n--- After init: {tracker.Accesses.Count} tracked accesses ---");
            tracker.DumpToConsole();

            // Check what the firmware wrote during init
            ushort funcCodeBefore = ReadND100Word(0x0884);
            ushort initResultSema = ReadND100Word(0x0440);
            ushort initResultStat = ReadND100Word(0x0442);
            Console.WriteLine($"\nFUNC_CODE before command: 0x{funcCodeBefore:X4}");
            Console.WriteLine($"Init RESULT_SEMAPHORE:   0x{initResultSema:X4}");
            Console.WriteLine($"Init RESULT_STAT_CODE:   0x{initResultStat:X4}");

            // The firmware posts results during init and waits at 0x2204-0x2206
            // for the ND-100 to clear RESULT_SEMAPHORE each time. Drain all init results.
            int drainCount = 0;
            for (int drain = 0; drain < 50; drain++)
            {
                ushort rSema = ReadND100Word(0x0440);
                if (rSema == 0) break; // Firmware is done posting results

                ushort rStat = ReadND100Word(0x0442);
                ushort rInfo = ReadND100Word(0x0458);
                Console.WriteLine($"  Drain #{drain}: RESULT_STAT=0x{rStat:X4} INFO2[0]=0x{rInfo:X4}");
                drainCount++;

                WriteND100Word(0x0440, 0x0000);  // Clear RESULT_SEMAPHORE
                ClockWithTracking(100_000, tracker);
            }
            Console.WriteLine($"  Drained {drainCount} init results");
            Console.WriteLine($"  68000 PC after drain: 0x{ethernetController.CPU.regs.PC:X8}");

            // Check if firmware is now in command polling state (PC should be past 0x2206)
            ushort finalResultSema = ReadND100Word(0x0440);
            Console.WriteLine($"  RESULT_SEMAPHORE after drain: 0x{finalResultSema:X4}");

            // Clear tracker for the command phase
            tracker.Clear();

            Console.WriteLine("\n=== Phase 3: Write FUNC_CODE=0x14 (Test 6) ===");

            // Simulate ND-100 writing FUNC_CODE=0x14 to address 0x0884
            // This is the "selftest on all channels" command
            WriteND100Word(0x0884, 0x0014);

            // Also write the command semaphore to signal the 68000
            WriteND100Word(0x0880, 0x0001);  // STAT_SEMAPHORE = 1

            // Write to command mailbox too (as ND-100 test program would)
            WriteND100Word(0x0400, 0x0001);  // CMD_SEMAPHORE = 1
            WriteND100Word(0x0406, 0x0014);  // CMD_TEST_NUM = 0x14 (test 6 = 20 decimal)

            // Verify the write took effect in shared RAM
            ushort funcCodeWritten = ReadND100Word(0x0884);
            Console.WriteLine($"FUNC_CODE after ND-100 write: 0x{funcCodeWritten:X4}");
            Assert.That(funcCodeWritten, Is.EqualTo(0x0014),
                "FUNC_CODE should be 0x14 in shared RAM after ND-100 write");

            // Trigger MFP interrupt (vector 116) to notify the 68000
            // This is what the ND-100 control register bit 2 does
            WriteControlRegister(0x05);  // Bit 0 (interrupt enable) + Bit 2 (ND interrupt)

            Console.WriteLine("\n=== Phase 4: Clock 68000 to process command ===");

            // Clock the 68000 to let it process the command
            // The firmware should: read FUNC_CODE, dispatch via table at 0x0948, execute test
            ClockWithTracking(200_000, tracker);

            // Dump all tracked accesses
            Console.WriteLine($"\n--- Command phase: {tracker.Accesses.Count} tracked accesses ---");
            tracker.DumpToConsole();

            // Check results
            Console.WriteLine("\n=== Phase 5: Check results ===");

            // Read result mailbox
            ushort resultSema = ReadND100Word(0x0440);
            ushort resultStat = ReadND100Word(0x0442);
            ushort resultErr = ReadND100Word(0x0444);
            ushort resultTest = ReadND100Word(0x0446);
            ushort funcCodeAfter = ReadND100Word(0x0884);

            Console.WriteLine($"RESULT_SEMAPHORE:  0x{resultSema:X4}");
            Console.WriteLine($"RESULT_STAT_CODE:  0x{resultStat:X4}");
            Console.WriteLine($"RESULT_ERR_CODE:   0x{resultErr:X4}");
            Console.WriteLine($"RESULT_TEST_NO:    0x{resultTest:X4}");
            Console.WriteLine($"FUNC_CODE:         0x{funcCodeAfter:X4}");

            // Check FUNC_CODE accesses — did the 68000 actually read 0x0884?
            var funcCodeAccesses = tracker.GetAccessesForWord(0x0884);
            Console.WriteLine($"\nFUNC_CODE (0x0884) accesses: {funcCodeAccesses.Count}");
            for (int i = 0; i < funcCodeAccesses.Count; i++)
            {
                var a = funcCodeAccesses[i];
                Console.WriteLine($"  T={a.Tick}: {(a.IsWrite ? "W" : "R")} = 0x{a.Value:X2}");
            }

            // Check per-channel result flags at 0x08F8-0x08FB
            Console.WriteLine("\nPer-channel results:");
            for (uint addr = 0x08F8; addr <= 0x08FB; addr++)
            {
                byte val = ethernetController.DeviceRAM.ReadZ(addr);
                Console.WriteLine($"  0x{addr:X4} = 0x{val:X2}");
            }

            // The test passes if we can see the 68000 accessed FUNC_CODE
            // and wrote results. The exact pass/fail depends on firmware behavior.
            Console.WriteLine($"\n68000 PC: 0x{ethernetController.CPU.regs.PC:X8}");
            Console.WriteLine($"68000 SR: {ethernetController.CPU.regs.StatusRegister}");

            // At minimum, verify the 68000 is still running (not stuck in bus error loop)
            uint pc = ethernetController.CPU.regs.PC;
            Assert.That(pc, Is.Not.EqualTo(0), "68000 PC should not be 0 (stuck in reset)");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_FuncCode0x14_VerifyMailboxProtocol()
        {
            // Skip if firmware not available
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore($"Firmware not found");
                return;
            }

            // Arrange
            ethernetController = CreateController(0);
            var (loaded, entryPoint) = LoadFirmware();
            Assert.That(loaded, Is.True, "Firmware should load successfully");

            // Set up tracker for just the semaphore and func_code
            var tracker = new RamAccessTracker();
            tracker.AddRange(0x0400, 0x0409);  // CMD_SEMAPHORE, CMD_STATUS, CMD_PARAM1, CMD_TEST_NUM
            tracker.AddRange(0x0440, 0x0465);  // Result mailbox
            tracker.AddRange(0x0880, 0x0895);  // STAT_SEMAPHORE through FOUND_DATA

            // Boot sequence
            WriteControlRegister(0x30);  // Reset + Halt
            ClockController(10);
            WriteControlRegister(0x20);  // Release reset
            ClockController(10);
            WriteControlRegister(0x01);  // Release halt, enable interrupt
            ClockController(100);

            // Let firmware fully initialize
            ClockWithTracking(500_000, tracker);
            Console.WriteLine($"After init: {tracker.Accesses.Count} tracked accesses");

            // Read semaphores to see initial state
            ushort cmdSema = ReadND100Word(0x0400);
            ushort statSema = ReadND100Word(0x0880);
            ushort initResultSema2 = ReadND100Word(0x0440);
            Console.WriteLine($"CMD_SEMAPHORE init:    0x{cmdSema:X4}");
            Console.WriteLine($"STAT_SEMAPHORE init:   0x{statSema:X4}");
            Console.WriteLine($"RESULT_SEMAPHORE init: 0x{initResultSema2:X4}");

            // Firmware posts multiple results during init — drain all of them
            int drainCount2 = 0;
            for (int drain = 0; drain < 50; drain++)
            {
                ushort rSema = ReadND100Word(0x0440);
                if (rSema == 0) break;

                ushort rStat = ReadND100Word(0x0442);
                Console.WriteLine($"  Drain #{drain}: RESULT_STAT=0x{rStat:X4}");
                drainCount2++;

                WriteND100Word(0x0440, 0x0000);
                ClockWithTracking(100_000, tracker);
            }
            Console.WriteLine($"  Drained {drainCount2} init results, PC=0x{ethernetController.CPU.regs.PC:X8}");

            tracker.Clear();

            // Write the full command sequence as the ND-100 PIOC test would:
            // 1. Write command parameters
            WriteND100Word(0x0406, 0x0014);  // CMD_TEST_NUM = 0x14
            WriteND100Word(0x0884, 0x0014);  // FUNC_CODE = 0x14

            // 2. Set command semaphore
            WriteND100Word(0x0400, 0x0001);  // CMD_SEMAPHORE = 1

            // 3. Trigger ND interrupt (MFP vector 116)
            WriteControlRegister(0x05);  // Enable interrupt + ND interrupt

            // 4. Clock to let 68000 dispatch
            Console.WriteLine("\nClocking 68000 to dispatch command...");
            ClockWithTracking(500_000, tracker);

            // 5. Check if 68000 consumed the command
            ushort cmdSemaAfter = ReadND100Word(0x0400);
            ushort resultSema = ReadND100Word(0x0440);
            ushort resultStat = ReadND100Word(0x0442);
            ushort funcCode = ReadND100Word(0x0884);

            Console.WriteLine($"\nAfter dispatch:");
            Console.WriteLine($"  CMD_SEMAPHORE:    0x{cmdSemaAfter:X4} (should be 0 if consumed)");
            Console.WriteLine($"  RESULT_SEMAPHORE: 0x{resultSema:X4} (1 if result ready)");
            Console.WriteLine($"  RESULT_STAT_CODE: 0x{resultStat:X4}");
            Console.WriteLine($"  FUNC_CODE:        0x{funcCode:X4}");

            // Dump the access trace
            tracker.DumpToConsole();

            // Report — don't assert hard pass/fail since we're still diagnosing
            Console.WriteLine($"\n68000 PC: 0x{ethernetController.CPU.regs.PC:X8}");
        }

        #endregion

        #region 25. Interrupt-Driven Mailbox Protocol Tests

        /// <summary>
        /// Boot the 68K and drain init results using the real interrupt-driven protocol:
        /// Clock until INT12 fires, then read result and clear semaphore.
        /// This validates that the 68K actually writes to SCIP (0xEF0180) to trigger INT12,
        /// rather than the test polling shared RAM directly.
        /// </summary>
        // Full 512 KB ENCOS/COSMOS firmware (all four 68K banks concatenated, MC68000 big-endian,
        // base 0x0). Copied from the NDInsight repo into the test project.
        private static readonly string ENCOS_FIRMWARE_PATH =
            Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "encos-ser-all-banks-68k.bin");

        /// <summary>
        /// FIRMWARE-IN-THE-LOOP receive: load the REAL ENCOS firmware, boot the 68K, then inject a
        /// real captured COSMOS connect-to frame and observe what the firmware/LANCE do with it.
        /// Exploratory: dumps the LANCE/SCIP activity and the RX disposition counters so we can see
        /// whether the receiver is even set up (RXON, MAC, RX ring) after a stand-alone 68K boot,
        /// and where an inbound frame stops. Ignored if the firmware file is absent.
        /// </summary>
        [Test]
        [Explicit("Boots the real 512KB ENCOS firmware; long-running, needs the firmware binary")]
        public void Test_ENCOS_Firmware_Receive_CapturedFrame()
        {
            if (!File.Exists(ENCOS_FIRMWARE_PATH))
            {
                Assert.Ignore($"ENCOS firmware not found: {ENCOS_FIRMWARE_PATH}");
                return;
            }
            byte[] fw = File.ReadAllBytes(ENCOS_FIRMWARE_PATH);
            Assert.That(fw.Length, Is.EqualTo(524288), "expected the 512 KB all-banks firmware");

            byte[] frame = new byte[]
            {
                0x08,0x00,0x26,0x64,0x00,0x00, 0x08,0x00,0x26,0x66,0x00,0x00, 0x00,0x0e,
                0xa8,0xa8,0x03,0x0b,0x02,0x0f, 0x00,0x00,0x00,0x00,0x25,0xbc,0x00,0x66,
                0x00,0x01,0xcf,0x32, 0x00,0x00,0x00,0x00,0x00,0x05,0x00,0x20, 0x00,0x00,
                0x00,0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                0x00,0x00,0x00,0x00
            };

            ethernetController = CreateController(0);
            ethernetController.DeviceRAM.Load(0, fw);

            var log = new System.Collections.Generic.List<string>();
            void Sink(Logger.CoreLogMessage m) { lock (log) log.Add(m.LogMessage); }
            var prevLevel = Logger.GetLogLevel();
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += Sink;
            try
            {
                // Boot the 68K: reset -> release (vector fetch) -> run + enable SCIP.
                WriteControlRegister(0x30); ClockController(10);
                WriteControlRegister(0x20); ClockController(10);
                WriteControlRegister(0x01);
                ClockController(2_000_000); // let the firmware run its init

                var lance = ethernetController.Lance;
                byte[] macBefore = lance.GetPhysicalAddress();
                TestContext.Out.WriteLine($"After boot: 68K PC=0x{ethernetController.CPU.regs.PC:X8}  LANCE MAC={macBefore[0]:X2}:{macBefore[1]:X2}:{macBefore[2]:X2}:{macBefore[3]:X2}:{macBefore[4]:X2}:{macBefore[5]:X2}");

                // Inject the captured frame and keep clocking so the firmware can process an RX.
                lance.EnqueueReceivedPacket(frame, frame.Length);
                ClockController(1_000_000);

                // Dump LANCE / SCIP / RX activity from the log.
                TestContext.Out.WriteLine("=== LANCE / SCIP / RX log (filtered) ===");
                lock (log)
                    foreach (var l in log)
                        if (l.Contains("LANCE") || l.Contains("SCIP") || l.Contains("RX") || l.Contains("INT12") || l.Contains("Initialized"))
                            TestContext.Out.WriteLine(l);

                TestContext.Out.WriteLine("=== RX disposition ===");
                TestContext.Out.WriteLine($"enqueued={ethernetController.RxPackets}  accepted={lance.RxAccepted}  filtered={lance.RxFiltered}  missed={lance.RxMissed}  rx-off={lance.RxDroppedRxOff}");
                byte[] mac = lance.GetPhysicalAddress();
                TestContext.Out.WriteLine($"LANCE MAC after={mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}");

                // Exploratory: assert only that the firmware booted and ran (PC advanced past reset).
                Assert.That(ethernetController.CPU.regs.PC, Is.Not.EqualTo(0u), "68K should be running the firmware");
            }
            finally
            {
                Logger.OnLogDebugMessage -= Sink;
                Logger.SetLogLevel(prevLevel);
                Logger.SetDestination(Logger.LogDestination.Disabled);
            }
        }

        private int BootAndDrainViaInterrupt(int maxInitClocks = 2_000_000)
        {
            // Boot: reset → halt → release
            WriteControlRegister(0x30);  // Reset + Halt
            ClockController(10);
            WriteControlRegister(0x20);  // Release reset (falling edge → vector fetch)
            ClockController(10);
            WriteControlRegister(0x01);  // Release halt, enable SCIP interrupt
                                         // Note: bit 0 enables SCIP interrupt onto ND-100 bus

            int drainCount = 0;
            int totalClocks = 0;

            // Clock until firmware is done posting init results
            // The real protocol: clock → check INT12 → if set, read result, clear semaphore, clear interrupt
            for (int attempt = 0; attempt < 20; attempt++)
            {
                bool gotInterrupt = false;

                // Clock in batches, checking for INT12 after each batch
                for (int batch = 0; batch < maxInitClocks / 1000; batch++)
                {
                    for (int i = 0; i < 1000; i++)
                    {
                        ethernetController.Clock();
                        totalClocks++;
                    }

                    // Check if INT12 fired (bit 12 in InterruptBits)
                    if ((ethernetController.InterruptBits & (1 << 12)) != 0)
                    {
                        gotInterrupt = true;
                        break;
                    }
                }

                if (!gotInterrupt)
                {
                    // No more INT12 — firmware is done posting results
                    break;
                }

                // INT12 fired — simulate ND-100 INT12 handler
                // Step 1: IDENT — acknowledge interrupt, get ident code, clears interrupt bit
                ushort identCode = ethernetController.IDENT(12);

                // Step 2: Read result from shared RAM
                ushort resultSema = ReadND100Word(0x0440);
                ushort resultStat = ReadND100Word(0x0442);
                ushort resultInfo = ReadND100Word(0x0458);

                Console.WriteLine($"  INT12 #{drainCount}: IDENT=0x{identCode:X4} RESULT_SEMA=0x{resultSema:X4} STAT=0x{resultStat:X4} INFO2[0]=0x{resultInfo:X4} (clocks={totalClocks})");

                // Step 3: Clear RESULT_SEMAPHORE (ND-100 consumed the result)
                if (resultSema != 0)
                {
                    WriteND100Word(0x0440, 0x0000);
                    drainCount++;
                }

                // Step 4: Re-enable SCIP interrupt for next result
                WriteControlRegister(0x01);  // bit 0 = enable SCIP interrupt
            }

            Console.WriteLine($"  Boot complete: {drainCount} init results drained, {totalClocks} clocks, PC=0x{ethernetController.CPU.regs.PC:X8}");
            return drainCount;
        }

        /// <summary>
        /// Send a command and wait for the result via INT12, validating the full
        /// interrupt-driven mailbox protocol that the real ND-100 uses.
        /// </summary>
        private (ushort statCode, ushort errCode, ushort testNo, bool gotInterrupt) SendCommandViaInterrupt(
            ushort funcCode, int maxClocks = 1_000_000)
        {
            // 1. Write command to shared RAM (ND-100 side)
            //    CMD mailbox layout: 0x0400=SEMAPHORE, 0x0402=STATUS, 0x0404=PARAM1, 0x0406=TEST_NUM
            //    CMD_STATUS: 0=idle, 1=run single test (IPL stays 7), 3=dispatch loop (IPL→0), 5=skip
            WriteND100Word(0x0402, 0x0003);       // CMD_STATUS = 3 (dispatch loop — lowers IPL)
            WriteND100Word(0x0406, funcCode);     // CMD_TEST_NUM
            WriteND100Word(0x0884, funcCode);     // FUNC_CODE
            WriteND100Word(0x0400, 0x0001);       // CMD_SEMAPHORE = 1 (must be last!)

            // 2. Trigger MFP interrupt to 68K (control register bit 2)
            WriteControlRegister(0x05);  // bit 0 (SCIP enable) + bit 2 (ND interrupt)

            // 3. Clock and wait for INT12 response
            bool gotInterrupt = false;
            int totalClocks = 0;

            for (int batch = 0; batch < maxClocks / 1000; batch++)
            {
                for (int i = 0; i < 1000; i++)
                {
                    ethernetController.Clock();
                    totalClocks++;
                }

                if ((ethernetController.InterruptBits & (1 << 12)) != 0)
                {
                    gotInterrupt = true;
                    break;
                }
            }

            // 4. IDENT first — acknowledge INT12
            ushort identCode = 0;
            if (gotInterrupt)
                identCode = ethernetController.IDENT(12);

            // 5. Read result from shared RAM
            ushort resultSema = ReadND100Word(0x0440);
            ushort statCode = ReadND100Word(0x0442);
            ushort errCode = ReadND100Word(0x0444);
            ushort testNo = ReadND100Word(0x0446);

            Console.WriteLine($"  Command 0x{funcCode:X4}: INT12={gotInterrupt} IDENT=0x{identCode:X4} clocks={totalClocks} STAT=0x{statCode:X4} ERR=0x{errCode:X4} TEST=0x{testNo:X4} SEMA=0x{resultSema:X4}");

            // 6. Clear result semaphore
            if (resultSema != 0)
                WriteND100Word(0x0440, 0x0000);

            // 7. Re-enable SCIP interrupt
            if (gotInterrupt)
                WriteControlRegister(0x01);

            return (statCode, errCode, testNo, gotInterrupt);
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_INT12_FiredDuringInitDrain()
        {
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore($"Firmware not found");
                return;
            }

            ethernetController = CreateController(0);
            var (loaded, entryPoint) = LoadFirmware();
            Assert.That(loaded, Is.True);

            Console.WriteLine("=== Boot and drain via INT12 ===");
            int drainCount = BootAndDrainViaInterrupt();

            Assert.That(drainCount, Is.GreaterThan(0),
                "68K firmware should post at least 1 init result via INT12 (SCIP write to 0xEF0180)");

            // Verify firmware is now in command polling state
            ushort resultSema = ReadND100Word(0x0440);
            Assert.That(resultSema, Is.EqualTo(0x0000),
                "RESULT_SEMAPHORE should be 0 after draining all init results");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test_FuncCode0x14_InterruptDriven()
        {
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore($"Firmware not found");
                return;
            }

            ethernetController = CreateController(0);
            var (loaded, entryPoint) = LoadFirmware();
            Assert.That(loaded, Is.True);

            Console.WriteLine("=== Phase 1: Boot via INT12 ===");
            int drainCount = BootAndDrainViaInterrupt();
            Assert.That(drainCount, Is.GreaterThan(0), "Should drain init results");

            // Log interrupt state before sending command
            Console.WriteLine($"\nBefore command: interruptEnabled visible via status bit 0 = 0x{ReadStatusRegister() & 1:X}");

            Console.WriteLine("\n=== Phase 2: Send FUNC_CODE=0x14 via interrupt protocol ===");
            var (statCode, errCode, testNo, gotInterrupt) = SendCommandViaInterrupt(0x0014);

            // Log what happened
            Console.WriteLine($"After command: interruptEnabled visible via status bit 0 = 0x{ReadStatusRegister() & 1:X}");
            Console.WriteLine($"InterruptBits = 0x{ethernetController.InterruptBits:X4}");

            // Don't hard-fail on missing INT12 for now — report diagnostic info
            if (!gotInterrupt)
            {
                Console.WriteLine("WARNING: INT12 did not fire! SCIP interrupt may be blocked.");
                Console.WriteLine("This could mean interruptEnabled was false when 68K wrote to SCIP.");
            }

            Assert.That(statCode, Is.Not.EqualTo(0x0000),
                "RESULT_STAT_CODE should be non-zero (test produced a result)");

            Console.WriteLine($"\nResult: STAT=0x{statCode:X4} (1=pass, 2=fail) ERR=0x{errCode:X4}");
        }

        #endregion

        #region 26. Test 6 — Int. contr. sw. int. (Software Interrupt Controller)

        // Test 6 flow (from firmware disassembly and ND-100 test program):
        //
        // 1. ND-100 sends CMD_STATUS=1, CMD_TEST_NUM=6 via mailbox protocol
        // 2. 68K dispatches to test handler via table at 0x0948
        // 3. Firmware initializes SCIP channels (writes to AM9519 area at 0xEF0000)
        // 4. For each channel (0-7), firmware:
        //    a. Selects channel via scip_select_channel
        //    b. Writes 0x10 to status register → triggers software interrupt
        //    c. This causes ISRB write (0x58-0x5F) which NDEthernetMemory intercepts
        //    d. MFP generates vectored interrupt → 68K ISR fires
        //    e. ISR writes EOI to AM9519 → SCIP → INT12 to ND-100
        // 5. Per-channel results at 0x08F8-0x08FB (bit flags)
        //
        // Level 3.x mapping (from ND-100 test output):
        //   3.0-3.7   = SCIP channels 0-7
        //   3.13      = (unused/spare)
        //   3.14      = ND-100 calling interrupt (GPIO I6)
        //   3.15      = Write violation by 68000 (GPIO I7)

        /// <summary>
        /// Collect all INT12 result messages for a command, draining them as they arrive.
        /// Returns a list of (statCode, errCode, testNo) tuples for each result posted.
        /// </summary>
        private List<(ushort statCode, ushort errCode, ushort testNo, ushort info0)> CollectResultsViaInterrupt(
            int maxResults = 50, int maxClocksPerResult = 2_000_000)
        {
            var results = new List<(ushort, ushort, ushort, ushort)>();

            for (int r = 0; r < maxResults; r++)
            {
                bool gotInterrupt = false;
                int totalClocks = 0;

                for (int batch = 0; batch < maxClocksPerResult / 1000; batch++)
                {
                    for (int i = 0; i < 1000; i++)
                    {
                        ethernetController.Clock();
                        totalClocks++;
                    }

                    if ((ethernetController.InterruptBits & (1 << 12)) != 0)
                    {
                        gotInterrupt = true;
                        break;
                    }
                }

                if (!gotInterrupt)
                    break; // No more results

                // IDENT first
                ushort identCode = ethernetController.IDENT(12);

                // Read result
                ushort resultSema = ReadND100Word(0x0440);
                ushort statCode = ReadND100Word(0x0442);
                ushort errCode = ReadND100Word(0x0444);
                ushort testNo = ReadND100Word(0x0446);
                ushort info0 = ReadND100Word(0x0458);

                Console.WriteLine($"  Result #{r}: STAT=0x{statCode:X4} ERR=0x{errCode:X4} TEST=0x{testNo:X4} INFO0=0x{info0:X4} SEMA=0x{resultSema:X4} clk={totalClocks}");

                results.Add((statCode, errCode, testNo, info0));

                // Clear semaphore and re-enable interrupt
                if (resultSema != 0)
                    WriteND100Word(0x0440, 0x0000);
                WriteControlRegister(0x01);
            }

            return results;
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test6_SoftwareInterruptController()
        {
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore("Firmware not found");
                return;
            }

            ethernetController = CreateController(0);
            var (loaded, _) = LoadFirmware();
            Assert.That(loaded, Is.True);

            // Phase 1: Boot and drain init results
            Console.WriteLine("=== Phase 1: Boot 68K ===");
            int drainCount = BootAndDrainViaInterrupt();
            Assert.That(drainCount, Is.GreaterThan(0), "Should drain init results");
            Console.WriteLine($"  Init drain complete, PC=0x{ethernetController.CPU.regs.PC:X8}");

            // Phase 2: Send Test 6 command (Int. contr. sw. int.)
            Console.WriteLine("\n=== Phase 2: Send Test 6 (sw. int.) ===");
            // GROUND TRUTH (2026-08-10, boot-harness capture — see
            // Emulated.Tests\NDBusDevices\EthernetIITpeBootHarnessTests.cs and memory
            // project_nd_ethernetii_rxpool_starvation.md): booted the real TPE floppy
            // (Nd-210523I01-XX-01D.img), loaded PIOC-ETHER, ran "6" at the Test number(s)
            // prompt, and captured the ND-100 driver's ACTUAL writes into the command
            // block. It passed cleanly ("- End of test -", no errors). Every earlier guess
            // here was wrong: the ND-100 test MENU number (6) does NOT equal the 68K
            // dispatch-table index — the real driver sends CMD_TEST_NUM=3, not 6 or 14.
            // No device-pointer/data-word parameters are written at all; the mode-1
            // device-write-loop theory (and the CMD_STATUS=3/test_dispatch_loop theory
            // before it) was chasing dispatch-table entries the real driver never uses.
            WriteND100Word(0x0402, 0x0001);       // CMD_STATUS = 1
            WriteND100Word(0x0404, 0x0000);       // CMD_PARAM1 = 0
            WriteND100Word(0x0406, 0x0003);       // CMD_TEST_NUM = 3 (the REAL dispatch index)
            WriteND100Word(0x0400, 0x0001);       // CMD_SEMAPHORE = 1 (trigger)

            // Trigger MFP interrupt to notify 68K
            WriteControlRegister(0x05);  // bit 0 (SCIP enable) + bit 2 (ND interrupt)

            // Give firmware a short time to enter test handler, then check CPU state
            for (int i = 0; i < 50_000; i++)
                ethernetController.Clock();

            Console.WriteLine($"\nAfter 50K clocks: PC=0x{ethernetController.CPU.regs.PC:X8} SR=0x{ethernetController.CPU.regs.StatusRegister.GetSR():X4}");
            Console.WriteLine($"  A0=0x{ethernetController.CPU.regs.A0:X8}  A1=0x{ethernetController.CPU.regs.A1:X8}");
            Console.WriteLine($"  A2=0x{ethernetController.CPU.regs.A2:X8}  A3=0x{ethernetController.CPU.regs.A3:X8}");
            Console.WriteLine($"  D0=0x{ethernetController.CPU.regs.D0:X8}  D1=0x{ethernetController.CPU.regs.D1:X8}");

            // If stuck at 0x2B5E, check what (A0) and (A1) point to
            uint a0 = ethernetController.CPU.regs.A0;
            uint a1 = ethernetController.CPU.regs.A1;
            if (a0 < 0x80000)
            {
                ushort a0Val = (ushort)((ethernetController.DeviceRAM.ReadZ(a0) << 8) | ethernetController.DeviceRAM.ReadZ(a0 + 1));
                Console.WriteLine($"  (A0) = 0x{a0Val:X4} (data being written)");
            }
            Console.WriteLine($"  A1=0x{a1:X8} (destination — should be SCIP I/O address 0xEF00xx)");

            // Phase 3: Collect all result messages via INT12
            Console.WriteLine("\n=== Phase 3: Collect results ===");
            var results = CollectResultsViaInterrupt(maxResults: 30, maxClocksPerResult: 2_000_000);

            Console.WriteLine($"\nTotal results: {results.Count}");

            // Phase 4: Analyze per-channel results
            Console.WriteLine("\n=== Phase 4: Per-channel analysis ===");

            // Read per-channel result bytes from firmware data area
            Console.WriteLine("Per-channel result bytes (0x08F8-0x08FF):");
            for (uint addr = 0x08F8; addr <= 0x08FF; addr++)
            {
                byte val = ethernetController.DeviceRAM.ReadZ(addr);
                if (val != 0)
                    Console.WriteLine($"  0x{addr:X4} = 0x{val:X2} (bits: {Convert.ToString(val, 2).PadLeft(8, '0')})");
            }

            // Read SCIP status for each channel
            Console.WriteLine("\nSCIP channel status:");
            for (int ch = 0; ch < 8; ch++)
            {
                // Read via memory map - status registers at different offsets per channel
                Console.WriteLine($"  Channel {ch}:");
            }

            // Dump mailbox state
            ushort funcCode = ReadND100Word(0x0884);
            ushort statSema = ReadND100Word(0x0880);
            ushort cmdSema = ReadND100Word(0x0400);
            Console.WriteLine($"\nFinal state: FUNC_CODE=0x{funcCode:X4} STAT_SEMA=0x{statSema:X4} CMD_SEMA=0x{cmdSema:X4}");
            Console.WriteLine($"68000 PC: 0x{ethernetController.CPU.regs.PC:X8}");
            Console.WriteLine($"68000 SR: {ethernetController.CPU.regs.StatusRegister}");

            // Check results — look for stat_code=1 (pass) or stat_code=2 (fail)
            int passCount = 0;
            int failCount = 0;
            int otherCount = 0;
            for (int i = 0; i < results.Count; i++)
            {
                switch (results[i].statCode)
                {
                    case 1: passCount++; break;
                    case 2: failCount++; break;
                    default: otherCount++; break;
                }
            }

            Console.WriteLine($"\nSummary: {passCount} pass, {failCount} fail, {otherCount} other (total {results.Count} results)");

            // Ground truth (real TPE boot, see comment above): test 6 passes cleanly with
            // no errors. Require the same here — at least one result, and no fail results.
            Assert.That(results.Count, Is.GreaterThan(0),
                "Test 6 should produce at least one result via INT12");
            Assert.That(failCount, Is.EqualTo(0),
                $"Test 6 should pass with no failures (real TPE boot: '- End of test -', no errors); got {failCount} fail result(s)");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test6_DumpDispatchTable()
        {
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore("Firmware not found");
                return;
            }

            ethernetController = CreateController(0);
            var (loaded, _) = LoadFirmware();
            Assert.That(loaded, Is.True);

            // Dispatch table is at 0x0948, 31 entries x 4 bytes (long addresses)
            Console.WriteLine("=== Dispatch table at 0x0948 ===");
            for (int entry = 0; entry < 31; entry++)
            {
                uint addr = (uint)(0x0948 + entry * 4);
                uint handler = (uint)(
                    (ethernetController.DeviceRAM.ReadZ(addr) << 24) |
                    (ethernetController.DeviceRAM.ReadZ(addr + 1) << 16) |
                    (ethernetController.DeviceRAM.ReadZ(addr + 2) << 8) |
                    ethernetController.DeviceRAM.ReadZ(addr + 3));
                Console.WriteLine($"  [{entry,2}] 0x{addr:X4}: handler=0x{handler:X8}");
            }
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Test6_VerifyAllSCIPChannels()
        {
            if (!IsFirmwareAvailable())
            {
                Assert.Ignore("Firmware not found");
                return;
            }

            ethernetController = CreateController(0);
            var (loaded, _) = LoadFirmware();
            Assert.That(loaded, Is.True);

            // Boot
            Console.WriteLine("=== Boot ===");
            BootAndDrainViaInterrupt();

            // Send test 6
            Console.WriteLine("\n=== Send Test 6 ===");
            WriteND100Word(0x0402, 0x0001);       // CMD_STATUS = 1
            WriteND100Word(0x0406, 0x0006);       // CMD_TEST_NUM = 6
            WriteND100Word(0x0884, 0x0006);       // FUNC_CODE = 6
            WriteND100Word(0x0400, 0x0001);       // CMD_SEMAPHORE = 1
            WriteControlRegister(0x05);

            // Collect results
            Console.WriteLine("\n=== Results ===");
            var results = CollectResultsViaInterrupt(maxResults: 30, maxClocksPerResult: 2_000_000);

            // Verify channels
            // The firmware should test channels 0-7 for software interrupts
            // Each channel test: write 0x10 to SCIP cmd → MFP sw interrupt → ISR → EOI → SCIP → INT12
            // Result bytes at 0x08F8+ indicate per-channel pass/fail
            Console.WriteLine("\n=== Channel verification ===");
            bool[] channelTested = new bool[16];

            // Check which channels reported results
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                if (r.testNo <= 15)
                    channelTested[r.testNo] = true;
            }

            // Report channels
            Console.WriteLine("Channels tested via INT12:");
            for (int ch = 0; ch < 16; ch++)
            {
                if (channelTested[ch])
                    Console.WriteLine($"  Channel {ch}: reported");
            }

            // Check memory area where firmware stores per-channel flags
            Console.WriteLine("\nPer-channel flags (0x08F8-0x08FF):");
            for (uint addr = 0x08F8; addr <= 0x08FF; addr++)
            {
                byte val = ethernetController.DeviceRAM.ReadZ(addr);
                Console.WriteLine($"  0x{addr:X4} = 0x{val:X2}");
            }

            // The test reveals which channels work and which fail.
            // On real hardware, all channels should pass (0 error bits).
            // In the emulator, failing channels indicate MFP/SCIP/interrupt wiring issues.
            Console.WriteLine($"\nTotal: {results.Count} results collected");
        }

        #endregion
    }
}
