//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Comprehensive MMU Configuration Tests for ND-500 CPU
    /// Tests all aspects of the MMU configuration system including:
    /// - Programmatic configuration
    /// - Command-line argument parsing
    /// - Preset configurations
    /// - Segment mapping
    /// - Indirect segment mapping (cross-domain calls)
    /// - ND-100 bridge configuration
    /// - VMUnix kernel loading (pseg/dseg format)
    ///
    /// Test Data Directories:
    /// - TestData/programs/ - Binary test programs for segment loading
    /// - TestData/vmunix/ - VMUnix kernel files (a.out, pseg, dseg format)
    /// - TestData/configs/ - JSON configuration files
    ///
    /// VMUnix Kernel Testing:
    /// Place VMUnix kernel files in: Emulated.Tests/ND500/TestData/vmunix/
    /// - vmunix.aout - Standard Unix a.out format kernel
    /// - vmunix.pseg - Program segment file
    /// - vmunix.dseg - Data segment file
    ///
    /// Reference: ND500_MMU_DOMAIN_MASTER_REFERENCE.md
    /// </summary>
    [TestFixture]
    public class ND500_MMU_Configuration_Tests
    {
        private ISystemBus systemBus;
        private CpuND500 cpu;
        private string testDataPath;
        private GenericMachineMemory _testMem;
        private MemoryMapper _memoryMapper;

        [SetUp]
        public void Setup()
        {
            // Create ND-500 memory (16MB for 24-bit physical addressing)
            _testMem = new GenericMachineMemory(16 * 1024 * 1024);

            // Fill memory with known pattern: each byte equals its address low byte
            // Address 0x0000 = 0x00, 0x0001 = 0x01, ... 0x00FF = 0xFF, 0x0100 = 0x00, etc.
            // This makes it easy to predict read results:
            //   8-bit read at 0x1234 = 0x34
            //   16-bit LE at 0x1234 = 0x3534 (LO=0x34, HI=0x35)
            //   16-bit BE at 0x1234 = 0x3435 (HI=0x34, LO=0x35)
            for (uint addr = 0; addr < 0x10000; addr++)
            {
                _testMem.WriteMemory(addr, (byte)(addr & 0xFF));
            }

            // Setup SystemBus using the adapter pattern (like other tests)
            systemBus = new SystemBusAdapter(_testMem);

            // Create CPU instance
            var registers = new Registers();
            cpu = new CpuND500(registers, systemBus);

            // Setup test data path
            testDataPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "ND500", "TestData");
            Directory.CreateDirectory(testDataPath);
            Directory.CreateDirectory(Path.Combine(testDataPath, "programs"));
            Directory.CreateDirectory(Path.Combine(testDataPath, "vmunix"));
            Directory.CreateDirectory(Path.Combine(testDataPath, "configs"));
        }

        #region Preset Configuration Tests

        [Test]
        [Category("MMU")]
        [Category("Configuration")]
        public void Test_MinimalConfig_Creation()
        {
            // Create minimal configuration
            var config = MMUConfiguration.CreateMinimalConfig();

            // Verify basic properties
            // FALSE, and deliberately so as of 2026-08-28. This preset sets capabilities but
            // never populates a PST entry, so with translation actually on even the segment it
            // claims to map page-faults. It said true for years only because ApplyToCpu ignored
            // the flag; now that the flag is honoured, claiming true would be claiming a working
            // MMU this preset does not build. See MMUConfiguration.CreateMinimalConfig remarks.
            Assert.IsFalse(config.MMUEnabled, "the minimal preset does not build a usable MMU, and now says so");
            Assert.That(config.DefaultIndexMode, Is.EqualTo(0), "Default index mode should be PS_AZI");
            Assert.That(config.PSTBaseAddress, Is.EqualTo(0x20000u), "PST base address");
            Assert.That(config.DITBaseAddress, Is.EqualTo(0x10000u), "DIT base address");
            Assert.That(config.InitialDomain, Is.EqualTo(0), "Initial domain");
            Assert.That(config.PhysicalMemorySize, Is.EqualTo(16 * 1024 * 1024), "Physical memory size");

            // Verify at least one segment mapping exists
            Assert.IsNotEmpty(config.SegmentMappings, "Should have at least one segment mapping");
            Assert.That(config.SegmentMappings[0].Domain, Is.EqualTo(0), "First segment should be domain 0");
            Assert.That(config.SegmentMappings[0].Segment, Is.EqualTo(0), "First segment should be segment 0");
        }

        [Test]
        [Category("MMU")]
        [Category("Configuration")]
        public void Test_MultiDomainConfig_Creation()
        {
            // Create multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();

            // Verify enhanced properties
            // False for the same reason as the minimal preset - capabilities without PST entries.
            Assert.IsFalse(config.MMUEnabled, "the multi-domain preset does not build a usable MMU either");
            Assert.That(config.PhysicalMemorySize, Is.EqualTo(32 * 1024 * 1024), "Should have 32MB RAM");
            Assert.IsTrue(config.LogDomainChanges, "Domain logging should be enabled");
            Assert.IsTrue(config.LogIndirectCalls, "Indirect call logging should be enabled");

            // Verify multiple domains configured
            Assert.GreaterOrEqual(config.SegmentMappings.Count, 4, "Should have mappings for 2 domains");

            // Verify indirect mapping exists (cross-domain call)
            Assert.IsNotEmpty(config.IndirectMappings, "Should have at least one indirect mapping");
            var indirectMapping = config.IndirectMappings[0];
            Assert.That(indirectMapping.SourceDomain, Is.EqualTo(1), "Indirect call from domain 1");
            Assert.That(indirectMapping.TargetDomain, Is.EqualTo(0), "Indirect call to domain 0");
        }

        [Test]
        [Category("MMU")]
        [Category("Configuration")]
        [Category("ND100")]
        public void Test_ND100BridgeConfig_Creation()
        {
            // Create ND-100 bridge configuration
            var config = MMUConfiguration.CreateND100BridgeConfig();

            // Verify ND-100 specific settings
            Assert.That(config.PrivateOffset, Is.EqualTo(0x40000u), "_private offset for ND-100");

            // Verify segment 31 with PC_OMC flag exists
            bool hasSegment31 = false;
            for (int i = 0; i < config.IndirectMappings.Count; i++)
            {
                var mapping = config.IndirectMappings[i];
                if (mapping.SourceSegment == 31 && mapping.IsOtherMachine)
                {
                    hasSegment31 = true;
                    break;
                }
            }
            Assert.IsTrue(hasSegment31, "Should have segment 31 with PC_OMC flag for ND-100 communication");
        }

        #endregion

        #region Configuration Application Tests

        [Test]
        [Category("MMU")]
        [Category("Configuration")]
        public void Test_ApplyConfiguration_ToCP()
        {
            // Create configuration
            var config = MMUConfiguration.CreateMinimalConfig();

            // Apply to CPU
            cpu.ApplyMMUConfiguration(config);

            // Verify registers were set
            Assert.That(cpu.Registers.DITBASE, Is.EqualTo(config.DITBaseAddress), "DITBASE register");
            Assert.That(cpu.Registers.PSTP, Is.EqualTo(config.PSTBaseAddress), "PSTP register");
            Assert.That(cpu.Registers.CAD, Is.EqualTo(config.InitialDomain), "CAD register");
            Assert.That(cpu.Registers.CED, Is.EqualTo(config.InitialDomain), "CED register");

            // Verify ND-100 offset
            Assert.That(cpu.GetND100PrivateOffset(), Is.EqualTo(config.PrivateOffset), "_private offset");
        }

        [Test]
        [Category("MMU")]
        [Category("Configuration")]
        public void Test_NullConfiguration_DoesNotCrash()
        {
            // Apply null configuration (should use defaults)
            Assert.DoesNotThrow(() => cpu.ApplyMMUConfiguration(null), "Null configuration should not crash");
        }

        #endregion

        #region Command-Line Parsing Tests

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        public void Test_Parse_BasicArguments()
        {
            var config = new MMUConfiguration();
            string[] args = new string[]
            {
                "--mmu-enabled", "true",
                "--pst-address", "0x20000",
                "--ditbase", "0x10000",
                "--initial-domain", "0"
            };

            bool success = config.ParseCommandLine(args);

            Assert.IsTrue(success, "Parsing should succeed");
            Assert.IsTrue(config.MMUEnabled, "MMU enabled");
            Assert.That(config.PSTBaseAddress, Is.EqualTo(0x20000u), "PST address");
            Assert.That(config.DITBaseAddress, Is.EqualTo(0x10000u), "DIT address");
            Assert.That(config.InitialDomain, Is.EqualTo(0), "Initial domain");
        }

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        public void Test_Parse_MemorySizeWithSuffixes()
        {
            var config = new MMUConfiguration();

            // Test MB suffix
            config.ParseCommandLine(new string[] { "--physical-memory", "32M" });
            Assert.That(config.PhysicalMemorySize, Is.EqualTo(32 * 1024 * 1024), "32M should be 32MB");

            // Test GB suffix
            config.ParseCommandLine(new string[] { "--physical-memory", "1G" });
            Assert.That(config.PhysicalMemorySize, Is.EqualTo(1024 * 1024 * 1024), "1G should be 1GB");

            // Test KB suffix
            config.ParseCommandLine(new string[] { "--physical-memory", "512K" });
            Assert.That(config.PhysicalMemorySize, Is.EqualTo(512 * 1024), "512K should be 512KB");
        }

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        public void Test_Parse_SegmentMapping()
        {
            var config = new MMUConfiguration();
            string[] args = new string[]
            {
                "--segment-map", "0:1=100,WU,0"
            };

            bool success = config.ParseCommandLine(args);

            Assert.IsTrue(success, "Parsing should succeed");
            Assert.That(config.SegmentMappings.Count, Is.EqualTo(1), "Should have one segment mapping");

            var mapping = config.SegmentMappings[0];
            Assert.That(mapping.Domain, Is.EqualTo(0), "Domain");
            Assert.That(mapping.Segment, Is.EqualTo(1), "Segment");
            Assert.That(mapping.PSN, Is.EqualTo(100), "PSN");
            Assert.IsTrue(mapping.Writable, "Should be writable");
            Assert.IsTrue(mapping.UserAccessible, "Should be user accessible");
            Assert.IsFalse(mapping.Shared, "Should not be shared");
            Assert.That(mapping.IndexMode, Is.EqualTo(0), "Index mode");
        }

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        public void Test_Parse_IndirectMapping()
        {
            var config = new MMUConfiguration();
            string[] args = new string[]
            {
                "--indirect-map", "1:10->0:0"
            };

            bool success = config.ParseCommandLine(args);

            Assert.IsTrue(success, "Parsing should succeed");
            Assert.That(config.IndirectMappings.Count, Is.EqualTo(1), "Should have one indirect mapping");

            var mapping = config.IndirectMappings[0];
            Assert.That(mapping.SourceDomain, Is.EqualTo(1), "Source domain");
            Assert.That(mapping.SourceSegment, Is.EqualTo(10), "Source segment");
            Assert.That(mapping.TargetDomain, Is.EqualTo(0), "Target domain");
            Assert.That(mapping.TargetSegment, Is.EqualTo(0), "Target segment");
            Assert.IsFalse(mapping.IsOtherMachine, "PC_OMC flag should be false");
        }

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        [Category("ND100")]
        public void Test_Parse_IndirectMapping_WithOMC()
        {
            var config = new MMUConfiguration();
            string[] args = new string[]
            {
                "--indirect-map", "0:31->0:0,OMC"
            };

            bool success = config.ParseCommandLine(args);

            Assert.IsTrue(success, "Parsing should succeed");
            Assert.That(config.IndirectMappings.Count, Is.EqualTo(1), "Should have one indirect mapping");

            var mapping = config.IndirectMappings[0];
            Assert.That(mapping.SourceSegment, Is.EqualTo(31), "Should be segment 31");
            Assert.IsTrue(mapping.IsOtherMachine, "PC_OMC flag should be true");
        }

        [Test]
        [Category("MMU")]
        [Category("CommandLine")]
        public void Test_Parse_LoggingFlags()
        {
            var config = new MMUConfiguration();
            string[] args = new string[]
            {
                "--log-domains",
                "--log-indirect",
                "--log-pcb"
            };

            bool success = config.ParseCommandLine(args);

            Assert.IsTrue(success, "Parsing should succeed");
            Assert.IsTrue(config.LogDomainChanges, "Domain logging");
            Assert.IsTrue(config.LogIndirectCalls, "Indirect call logging");
            Assert.IsTrue(config.LogPCBAccess, "PCB access logging");
        }

        #endregion

        #region Segment Loading Tests

        [Test]
        [Category("MMU")]
        [Category("SegmentLoading")]
        public void Test_LoadProgramToSegment_Basic()
        {
            // Apply minimal configuration
            var config = MMUConfiguration.CreateMinimalConfig();
            cpu.ApplyMMUConfiguration(config);

            // Create test program (simple byte sequence)
            byte[] program = new byte[256];
            for (int i = 0; i < program.Length; i++)
            {
                program[i] = (byte)(i & 0xFF);
            }

            // Load program to segment 1, domain 0
            Assert.DoesNotThrow(() =>
            {
                cpu.LoadProgramToSegment(program, segment: 1, domain: 0, writable: true);
            }, "LoadProgramToSegment should not throw");
        }

        [Test]
        [Category("MMU")]
        [Category("SegmentLoading")]
        public void Test_SetupDomainCapability()
        {
            // Apply configuration
            var config = MMUConfiguration.CreateMinimalConfig();
            cpu.ApplyMMUConfiguration(config);

            // Setup capability for domain 1, segment 5
            Assert.DoesNotThrow(() =>
            {
                cpu.SetupDomainCapability(
                    domain: 1,
                    segment: 5,
                    psn: 500,
                    writable: true,
                    isProgram: false,
                    userAccessible: true,
                    shared: false
                );
            }, "SetupDomainCapability should not throw");
        }

        #endregion

        #region Cross-Domain Call Tests

        [Test]
        [Category("MMU")]
        [Category("CrossDomain")]
        public void Test_CreateIndirectSegment()
        {
            // Apply multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            cpu.ApplyMMUConfiguration(config);

            // Create indirect segment from domain 1, segment 10 to domain 0, segment 0
            Assert.DoesNotThrow(() =>
            {
                cpu.CreateIndirectSegment(
                    sourceDomain: 1,
                    sourceSegment: 10,
                    targetDomain: 0,
                    targetSegment: 0,
                    isOtherMachine: false
                );
            }, "CreateIndirectSegment should not throw");
        }

        [Test]
        [Category("MMU")]
        [Category("CrossDomain")]
        public void Test_SetupStartAddressVector()
        {
            // Apply configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            cpu.ApplyMMUConfiguration(config);

            // Setup start address vector with 4 entry points
            uint[] vectorTable = new uint[]
            {
                0x00001000,  // Entry 0
				0x00001200,  // Entry 1
				0x00001400,  // Entry 2
				0x00001600   // Entry 3
			};

            Assert.DoesNotThrow(() =>
            {
                cpu.SetupStartAddressVector(domain: 0, segment: 0, vectorTable);
            }, "SetupStartAddressVector should not throw");
        }

        #endregion

        #region ND-100 Bridge Tests

        [Test]
        [Category("MMU")]
        [Category("ND100")]
        public void Test_ND100_PrivateOffset()
        {
            // Apply ND-100 bridge configuration
            var config = MMUConfiguration.CreateND100BridgeConfig();
            cpu.ApplyMMUConfiguration(config);

            // Verify _private offset
            uint privateOffset = cpu.GetND100PrivateOffset();
            Assert.That(privateOffset, Is.EqualTo(0x40000u), "_private offset should be 256KB");

            // Test setting custom offset
            cpu.SetND100PrivateOffset(0x80000);
            Assert.That(cpu.GetND100PrivateOffset(), Is.EqualTo(0x80000u), "Custom _private offset");
        }

        [Test]
        [Category("MMU")]
        [Category("ND100")]
        public void Test_ND100_AddressMapping()
        {
            // Apply ND-100 bridge configuration
            var config = MMUConfiguration.CreateND100BridgeConfig();
            cpu.ApplyMMUConfiguration(config);

            // Test ND-100 word address 0 → ND-500 byte address
            ushort nd100Address = 0x0000;
            uint nd500Address = cpu.MapND100ToPhysical(nd100Address);
            Assert.That(nd500Address, Is.EqualTo(0x40000u), "ND-100 word 0 should map to 0x40000");

            // Test ND-100 word address 0x100 → ND-500 byte address
            nd100Address = 0x0100;
            nd500Address = cpu.MapND100ToPhysical(nd100Address);
            Assert.That(nd500Address, Is.EqualTo(0x40200u), "ND-100 word 0x100 should map to 0x40200");

            // Test reverse mapping
            ushort reversedAddress = cpu.MapPhysicalToND100(0x40200);
            Assert.That(reversedAddress, Is.EqualTo(0x0100), "Reverse mapping should work");
        }

        [Test]
        [Category("MMU")]
        [Category("ND100")]
        public void Test_ND100_WordReadWrite()
        {
            // Apply ND-100 bridge configuration
            var config = MMUConfiguration.CreateND100BridgeConfig();
            cpu.ApplyMMUConfiguration(config);

            // Write via ND-100 interface
            ushort testValue = 0x1234;
            cpu.WriteND100Word(0x0010, testValue);

            // Read back via ND-100 interface
            ushort readValue = cpu.ReadND100Word(0x0010);
            Assert.That(readValue, Is.EqualTo(testValue), "ND-100 word read/write should work");

            // Verify data is accessible via ND-500 byte addressing
            uint nd500Address = cpu.MapND100ToPhysical(0x0010);
            byte highByte = (byte)systemBus.ReadMemory(nd500Address);
            byte lowByte = (byte)systemBus.ReadMemory(nd500Address + 1);
            ushort nd500Value = (ushort)((highByte << 8) | lowByte);
            Assert.That(nd500Value, Is.EqualTo(testValue), "Data should be consistent between ND-100 and ND-500");
        }

        #endregion

        #region VMUnix Kernel Loading Tests

        /// <summary>
        /// Test loading VMUnix kernel in a.out format
        ///
        /// TO TEST THIS:
        /// Place your VMUnix kernel file in:
        /// Emulated.Tests/ND500/TestData/vmunix/vmunix.aout
        ///
        /// The a.out format consists of:
        /// - Header (32 bytes): magic, text size, data size, bss size, etc.
        /// - Text segment: executable code
        /// - Data segment: initialized data
        /// - Symbol table (optional)
        /// - String table (optional)
        ///
        /// Reference: Unix System V a.out format specification
        /// </summary>
        [Test]
        [Category("MMU")]
        [Category("VMUnix")]
        [Category("KernelLoading")]
        public void Test_LoadVMUnix_AOut_Format()
        {
            // Path to VMUnix kernel file
            string kernelPath = Path.Combine(testDataPath, "vmunix", "vmunix.aout");

            if (!File.Exists(kernelPath))
            {
                Assert.Ignore($"VMUnix kernel not found at: {kernelPath}\n" +
                             "Place your vmunix.aout file in Emulated.Tests/ND500/TestData/vmunix/");
                return;
            }

            // Apply multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            cpu.ApplyMMUConfiguration(config);

            // Load kernel file
            byte[] kernelData = File.ReadAllBytes(kernelPath);
            Assert.Greater(kernelData.Length, 32, "Kernel file should be larger than header");

            // Parse a.out header
            uint magic = BitConverter.ToUInt32(kernelData, 0);
            uint textSize = BitConverter.ToUInt32(kernelData, 4);
            uint dataSize = BitConverter.ToUInt32(kernelData, 8);
            uint bssSize = BitConverter.ToUInt32(kernelData, 12);

            TestContext.WriteLine($"VMUnix a.out header:");
            TestContext.WriteLine($"  Magic: 0x{magic:X8}");
            TestContext.WriteLine($"  Text size: {textSize} bytes");
            TestContext.WriteLine($"  Data size: {dataSize} bytes");
            TestContext.WriteLine($"  BSS size: {bssSize} bytes");

            // Extract text segment (after 32-byte header)
            byte[] textSegment = new byte[textSize];
            Array.Copy(kernelData, 32, textSegment, 0, (int)textSize);

            // Extract data segment
            byte[] dataSegment = new byte[dataSize];
            Array.Copy(kernelData, 32 + (int)textSize, dataSegment, 0, (int)dataSize);

            // Load text segment to domain 0, segment 0 (kernel code)
            cpu.LoadProgramToSegment(textSegment, segment: 0, domain: 0, writable: false);

            // Load data segment to domain 0, segment 1 (kernel data)
            cpu.LoadProgramToSegment(dataSegment, segment: 1, domain: 0, writable: true);

            TestContext.WriteLine("VMUnix kernel loaded successfully!");
            TestContext.WriteLine($"  Text segment → Domain 0, Segment 0 ({textSize} bytes)");
            TestContext.WriteLine($"  Data segment → Domain 0, Segment 1 ({dataSize} bytes)");

            Assert.Pass("VMUnix kernel loaded successfully");
        }

        /// <summary>
        /// Test loading VMUnix kernel in pseg/dseg format
        ///
        /// TO TEST THIS:
        /// Place your VMUnix kernel files in:
        /// - Emulated.Tests/ND500/TestData/vmunix/vmunix.pseg (program segment)
        /// - Emulated.Tests/ND500/TestData/vmunix/vmunix.dseg (data segment)
        ///
        /// The pseg/dseg format is specific to ND systems:
        /// - pseg: Program segment (executable code)
        /// - dseg: Data segment (initialized data)
        ///
        /// These files are typically generated by the ND-500 linker.
        ///
        /// Reference: ND-500 Linker documentation
        /// </summary>
        [Test]
        [Category("MMU")]
        [Category("VMUnix")]
        [Category("KernelLoading")]
        public void Test_LoadVMUnix_PsegDseg_Format()
        {
            // Paths to pseg/dseg files
            string psegPath = Path.Combine(testDataPath, "vmunix", "vmunix.pseg");
            string dsegPath = Path.Combine(testDataPath, "vmunix", "vmunix.dseg");

            if (!File.Exists(psegPath) || !File.Exists(dsegPath))
            {
                Assert.Ignore($"VMUnix pseg/dseg files not found:\n" +
                             $"  pseg: {psegPath}\n" +
                             $"  dseg: {dsegPath}\n" +
                             "Place your vmunix.pseg and vmunix.dseg files in Emulated.Tests/ND500/TestData/vmunix/");
                return;
            }

            // Apply multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            cpu.ApplyMMUConfiguration(config);

            // Load program segment (code)
            byte[] psegData = File.ReadAllBytes(psegPath);
            TestContext.WriteLine($"Loading program segment: {psegData.Length} bytes");
            cpu.LoadProgramToSegment(psegData, segment: 0, domain: 0, writable: false);

            // Load data segment (data)
            byte[] dsegData = File.ReadAllBytes(dsegPath);
            TestContext.WriteLine($"Loading data segment: {dsegData.Length} bytes");
            cpu.LoadProgramToSegment(dsegData, segment: 1, domain: 0, writable: true);

            TestContext.WriteLine("VMUnix kernel loaded successfully!");
            TestContext.WriteLine($"  Program segment → Domain 0, Segment 0 ({psegData.Length} bytes)");
            TestContext.WriteLine($"  Data segment → Domain 0, Segment 1 ({dsegData.Length} bytes)");

            Assert.Pass("VMUnix kernel loaded from pseg/dseg format");
        }

        /// <summary>
        /// Test loading VMUnix kernel with comprehensive domain setup
        ///
        /// This test demonstrates a complete VMUnix boot configuration:
        /// - Domain 0 (kernel): code + data segments
        /// - Domain 1 (init process): code + data + stack segments
        /// - Cross-domain system call interface (domain 1 → domain 0)
        /// - Start address vector for kernel services
        /// </summary>
        [Test]
        [Category("MMU")]
        [Category("VMUnix")]
        [Category("KernelLoading")]
        [Category("Integration")]
        public void Test_LoadVMUnix_CompleteSetup()
        {
            // Apply multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            config.LogDomainChanges = true;
            config.LogIndirectCalls = true;
            cpu.ApplyMMUConfiguration(config);

            // Create mock kernel data (in real scenario, load from vmunix file)
            byte[] kernelCode = new byte[4096];
            byte[] kernelData = new byte[2048];
            byte[] initCode = new byte[1024];
            byte[] initData = new byte[512];

            // Initialize with test patterns
            for (int i = 0; i < kernelCode.Length; i++) kernelCode[i] = (byte)(i & 0xFF);
            for (int i = 0; i < kernelData.Length; i++) kernelData[i] = (byte)((i >> 1) & 0xFF);
            for (int i = 0; i < initCode.Length; i++) initCode[i] = (byte)((i >> 2) & 0xFF);
            for (int i = 0; i < initData.Length; i++) initData[i] = (byte)((i >> 3) & 0xFF);

            // Domain 0 (Kernel) setup
            TestContext.WriteLine("Setting up Domain 0 (Kernel):");
            cpu.LoadProgramToSegment(kernelCode, segment: 0, domain: 0, writable: false);
            cpu.LoadProgramToSegment(kernelData, segment: 1, domain: 0, writable: true);
            TestContext.WriteLine($"  Segment 0: kernel code ({kernelCode.Length} bytes)");
            TestContext.WriteLine($"  Segment 1: kernel data ({kernelData.Length} bytes)");

            // Setup kernel service vector table
            uint[] kernelServices = new uint[]
            {
                0x00001000,  // sys_read
				0x00001200,  // sys_write
				0x00001400,  // sys_open
				0x00001600,  // sys_close
				0x00001800,  // sys_fork
				0x00001A00,  // sys_exec
			};
            cpu.SetupStartAddressVector(domain: 0, segment: 0, kernelServices);
            TestContext.WriteLine($"  Start address vector: {kernelServices.Length} kernel services");

            // Domain 1 (Init process) setup
            TestContext.WriteLine("Setting up Domain 1 (Init process):");
            cpu.LoadProgramToSegment(initCode, segment: 0, domain: 1, writable: false, userAccessible: true);
            cpu.LoadProgramToSegment(initData, segment: 1, domain: 1, writable: true, userAccessible: true);
            TestContext.WriteLine($"  Segment 0: init code ({initCode.Length} bytes)");
            TestContext.WriteLine($"  Segment 1: init data ({initData.Length} bytes)");

            // Setup cross-domain system call interface
            // Domain 1, segment 10 → Domain 0, segment 0 (kernel services)
            cpu.CreateIndirectSegment(
                sourceDomain: 1,
                sourceSegment: 10,
                targetDomain: 0,
                targetSegment: 0,
                isOtherMachine: false
            );
            TestContext.WriteLine("  Cross-domain call: D1:S10 → D0:S0 (syscall interface)");

            // Verify setup
            Assert.That(cpu.Registers.DITBASE, Is.EqualTo(0x10000u), "DITBASE should be set");
            Assert.That(cpu.Registers.PSTP, Is.EqualTo(0x20000u), "PSTP should be set");
            Assert.That(cpu.Registers.CAD, Is.EqualTo(0), "Should start in domain 0");

            TestContext.WriteLine("\nVMUnix complete setup successful!");
            TestContext.WriteLine("  - Kernel domain configured (domain 0)");
            TestContext.WriteLine("  - Init process configured (domain 1)");
            TestContext.WriteLine("  - System call interface established");
            TestContext.WriteLine("  - Ready for kernel boot sequence");

            Assert.Pass("Complete VMUnix setup successful");
        }

        #endregion

        #region Integration Tests

        [Test]
        [Category("MMU")]
        [Category("Integration")]
        public void Test_EndToEnd_MultiDomainExecution()
        {
            // Apply multi-domain configuration
            var config = MMUConfiguration.CreateMultiDomainConfig();
            cpu.ApplyMMUConfiguration(config);

            // Create test programs
            byte[] kernelProgram = new byte[1024];
            byte[] userProgram = new byte[512];

            // Load to respective domains
            cpu.LoadProgramToSegment(kernelProgram, segment: 0, domain: 0, writable: false);
            cpu.LoadProgramToSegment(userProgram, segment: 0, domain: 1, writable: false, userAccessible: true);

            // Create cross-domain call interface
            cpu.CreateIndirectSegment(
                sourceDomain: 1,
                sourceSegment: 10,
                targetDomain: 0,
                targetSegment: 0,
                isOtherMachine: false
            );

            // Setup kernel service vectors
            uint[] serviceVectors = new uint[] { 0x00001000, 0x00001200 };
            cpu.SetupStartAddressVector(domain: 0, segment: 0, serviceVectors);

            // Verify configuration
            Assert.That(cpu.Registers.CAD, Is.EqualTo(0), "Should start in kernel domain");
            Assert.That(cpu.Registers.DITBASE, Is.EqualTo(0x10000u), "DIT base address");
            Assert.That(cpu.Registers.PSTP, Is.EqualTo(0x20000u), "PST base address");

            Assert.Pass("End-to-end multi-domain configuration successful");
        }

        #endregion
    }
}
