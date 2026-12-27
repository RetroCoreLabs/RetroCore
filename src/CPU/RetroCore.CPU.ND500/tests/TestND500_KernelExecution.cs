//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND500;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// ND-500 Kernel Execution Analysis Test Suite
    ///
    /// ============================================================================
    /// PURPOSE
    /// ============================================================================
    /// This test suite loads and analyzes a real ND-500 kernel binary, providing:
    /// - Complete disassembly of kernel code
    /// - Source code comparison
    /// - Step-by-step execution analysis with full register visibility
    /// - MMU-enabled execution environment
    ///
    /// ============================================================================
    /// ZIP FILE FORMAT (TestData/kernel.zip)
    /// ============================================================================
    /// The test expects a zip file containing these files:
    ///
    /// 1. kernel (REQUIRED)
    ///    - ND-500 a.out format executable (IMAGIC format 0x0109)
    ///    - Contains: header, text segment, data segment, symbol table
    ///    - This is the primary file used for execution testing
    ///
    /// 2. kernel.c (OPTIONAL but recommended)
    ///    - C source code for the kernel
    ///    - Displayed alongside disassembly for comparison
    ///    - Helps understand what the compiled code is doing
    ///
    /// 3. kernel.pseg (OPTIONAL - for reference only)
    ///    - Pure program segment (instruction bytes)
    ///    - Not used by test (a.out file contains this data)
    ///    - Useful for manual inspection/comparison
    ///
    /// 4. kernel.dseg (OPTIONAL - for reference only)
    ///    - Pure data segment
    ///    - Not used by test (a.out file contains this data)
    ///    - Useful for manual inspection/comparison
    ///
    /// ============================================================================
    /// HOW TO UPDATE THE KERNEL
    /// ============================================================================
    /// 1. Replace d:\kernel.zip with your new kernel build
    /// 2. Copy it to: RetroCore.CPU.ND500.Tests\TestData\kernel.zip
    /// 3. Run the test - it will automatically:
    ///    - Extract the new zip file
    ///    - Load the new kernel binary
    ///    - Disassemble and analyze the new code
    ///
    /// OR simply replace the zip file and rebuild - the .csproj is configured
    /// to copy kernel.zip to the output directory automatically.
    ///
    /// ============================================================================
    /// MEMORY LAYOUT
    /// ============================================================================
    /// Physical Memory:  32MB RAM (0x00000000 - 0x02000000)
    /// Kernel Load Base: 0x00100000 (1MB offset)
    ///
    /// MMU Configuration:
    ///   PST Base: 0x00020000 (Page Segment Table)
    ///   DIT Base: 0x00010000 (Domain Index Table)
    ///   Domain:   0 (kernel domain)
    ///
    /// Segments loaded from a.out:
    ///   Text: Loaded at 0x00100000 + offset from a.out
    ///   Data: Loaded after text segment
    ///   BSS:  Zeroed memory after data segment
    ///
    /// ============================================================================
    /// TEST METHODS
    /// ============================================================================
    ///
    /// Test_Kernel_DisassembleAndCompare()
    /// ------------------------------------
    /// Disassembles the entire kernel text segment and displays:
    /// - Complete source code (kernel.c)
    /// - Full disassembly with addresses, bytes, and mnemonics
    /// - Symbol table with all exported/imported symbols
    ///
    /// Output shows instruction bytes and decoded assembly side-by-side.
    /// Useful for verifying compiler output and understanding code generation.
    ///
    /// Test_Kernel_StepThroughExecution()
    /// -----------------------------------
    /// Steps through kernel execution instruction-by-instruction:
    /// - Executes up to MAX_STEPS instructions (default 100)
    /// - Shows disassembly of each instruction before execution
    /// - Displays register state every 10 instructions (I1-I4, PC)
    /// - Shows CPU flags after each instruction
    /// - Stops automatically after MAX_STEPS to prevent infinite loops
    ///
    /// Useful for:
    /// - Debugging kernel initialization
    /// - Understanding boot sequence
    /// - Tracking register usage and data flow
    /// - Identifying where kernel gets stuck or loops
    ///
    /// ============================================================================
    /// TECHNICAL DETAILS
    /// ============================================================================
    ///
    /// A.OUT File Format (ND-500 IMAGIC):
    ///   Magic:     0x0109 (ND-500 specific)
    ///   Header:    32 bytes (text size, data size, BSS size, symbols, entry point)
    ///   Text:      Executable code segment
    ///   Data:      Initialized data segment
    ///   Symbols:   Symbol table with names, types, addresses
    ///   Strings:   String table for symbol names
    ///
    /// The AOUT500 loader handles:
    ///   - Parsing the a.out header
    ///   - Loading text/data segments at correct addresses
    ///   - Zeroing BSS segment
    ///   - Extracting and parsing symbol table
    ///   - Setting PC to entry point
    ///
    /// CPU Configuration:
    ///   - ND-500 CPU with full instruction set
    ///   - Big-endian memory access (SystemBusAdapter configured)
    ///   - MMU enabled (program and data translation)
    ///   - Initial PC set to kernel entry point (from a.out header)
    ///
    /// Disassembler:
    ///   - Uses CpuContext with CPU, Registers, and SystemBus
    ///   - Decodes ND-500 instructions to mnemonics
    ///   - Shows addressing modes and operands
    ///   - Indicates UNKNOWN for unrecognized opcodes
    ///
    /// ============================================================================
    /// EXAMPLE OUTPUT
    /// ============================================================================
    ///
    /// Disassembly test shows:
    ///   0x00100000: 0xB8 0x00    ents $0           ; Entry to subroutine
    ///   0x00100002: 0xCF 0x00    if<=go $0         ; Conditional branch
    ///   ...
    ///
    /// Execution test shows:
    ///   Step 1: 0x00100000  ents $0
    ///   Registers: I1=0x00000000 I2=0x00000000 I3=0x00000000 PC=0x00100002
    ///   Flags: Z
    ///   ...
    ///
    /// ============================================================================
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Kernel")]
    [Category("MMU")]
    public class TestND500_KernelExecution
    {
        private SystemBusAdapter systemBus;
        private CpuND500 cpu;
        private Registers regs;
        private GenericMachineMemory mem;
        private RAM testRam;
        private MemoryMapper memoryMapper;
        private AOUT500 aoutLoader;
        private DisAssembler disassembler;

        // Extracted kernel files
        private string kernelExtractPath;
        private string kernelAoutPath;
        private string sourceCode;          // kernel.c source

        // Kernel info from a.out
        private uint textBaseAddress;
        private uint dataBaseAddress;
        private uint entryPoint;
        private AOUT500.AoutSymbolInfo[] symbols;

        // Test configuration
        private const uint RAM_SIZE = 32 * 1024 * 1024;  // 32MB
        private const uint PST_BASE = 0x20000;           // Page Segment Table base
        private const uint DIT_BASE = 0x10000;           // Domain Index Table base
        private const uint LOAD_BASE = 0x00000000;       // Where to load kernel (address 0)
        private const uint ENTRY_POINT = 0x00000004;     // Kernel entry point override

        [SetUp]
        public void Setup()
        {
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine("ND-500 Kernel Execution Test Setup");
            TestContext.WriteLine("=".PadRight(80, '='));

            // Setup extraction path in test output directory
            kernelExtractPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "KernelExtracted");
            Directory.CreateDirectory(kernelExtractPath);

            // Extract kernel.zip
            ExtractKernelZip();

            // Initialize memory and system bus
            testRam = new RAM(0x0000, RAM_SIZE, "ND-500 RAM");
            memoryMapper = new MemoryMapper();
            memoryMapper.InstallDevice(testRam, "ND-500 RAM");

            mem = new GenericMachineMemory(RAM_SIZE);
            systemBus = new SystemBusAdapter(mem);
            systemBus.SetEndian(Endian.BigEndian);  // ND-500 is big-endian

            // Initialize CPU
            cpu = new CpuND500(new Registers(), systemBus);
            regs = cpu.Registers;

            // Configure MMU
            ConfigureMMU();

            // Load kernel a.out file
            LoadKernelAout();

            // Initialize disassembler
            var cpuContext = new CpuContext
            {
                Cpu = cpu,
                Registers = regs,
                SystemBus = systemBus
            };
            disassembler = new DisAssembler(cpuContext);

            TestContext.WriteLine("\nSetup complete - kernel ready for execution");
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine("");
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            testRam = null;
            memoryMapper = null;
            aoutLoader = null;
            disassembler = null;
        }

        /// <summary>
        /// Extract kernel.zip to temporary directory
        /// Supports updating the zip file - always extracts fresh copy
        /// </summary>
        private void ExtractKernelZip()
        {
            string zipPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "kernel.zip");

            if (!File.Exists(zipPath))
            {
                // Fallback: try to find in source directory
                string sourceZipPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "TestData", "kernel.zip");
                if (File.Exists(sourceZipPath))
                {
                    zipPath = sourceZipPath;
                }
                else
                {
                    Assert.Fail($"kernel.zip not found at {zipPath}\nPlace d:\\kernel.zip in the project TestData folder");
                }
            }

            TestContext.WriteLine($"Extracting kernel from: {zipPath}");

            // Clear previous extraction
            if (Directory.Exists(kernelExtractPath))
            {
                Directory.Delete(kernelExtractPath, true);
                Directory.CreateDirectory(kernelExtractPath);
            }

            // Extract zip
            ZipFile.ExtractToDirectory(zipPath, kernelExtractPath);

            TestContext.WriteLine($"Extracted to: {kernelExtractPath}");

            // List extracted files
            string[] files = Directory.GetFiles(kernelExtractPath);
            TestContext.WriteLine($"Extracted files ({files.Length}):");
            for (int i = 0; i < files.Length; i++)
            {
                FileInfo fi = new FileInfo(files[i]);
                TestContext.WriteLine($"  {fi.Name} ({fi.Length} bytes)");
            }

            // Find kernel a.out file
            kernelAoutPath = Path.Combine(kernelExtractPath, "kernel");
            if (!File.Exists(kernelAoutPath))
            {
                Assert.Fail($"kernel (a.out) not found in {kernelExtractPath}");
            }

            // Load source code (optional)
            string sourcePath = Path.Combine(kernelExtractPath, "kernel.c");
            if (File.Exists(sourcePath))
            {
                sourceCode = File.ReadAllText(sourcePath);
                TestContext.WriteLine($"\nSource code loaded: {sourceCode.Length} characters");
            }
            else
            {
                TestContext.WriteLine("\nSource code: not found (optional)");
                sourceCode = "";
            }
        }

        /// <summary>
        /// Configure ND-500 MMU for kernel execution
        /// Based on kernel.init script from nd500x emulator:
        ///   mmu enable
        ///   mmu identity 0x00000000 0x00FFFFFF rwx   (identity map low 16MB)
        ///   mmu map 0xE8000000 0xE8FFFFFF 0x00000000 rw  (U-area/kernel stack)
        ///   reg ST1 0x00000002  (privileged mode)
        /// </summary>
        private void ConfigureMMU()
        {
            TestContext.WriteLine("\nConfiguring MMU (based on kernel.init):");

            // Create MMU configuration matching kernel.init script
            var config = new MMUConfiguration
            {
                // FALSE, and this is a CORRECTION rather than a downgrade (2026-08-28).
                //
                // This said `true` and had no effect whatsoever: ApplyToCpu never applied the flag
                // to anything - its only reader in the entire solution was a Logger.Log line - so
                // this fixture has ALWAYS run with translation off, executing the loaded kernel
                // image flat. The moment the flag was honoured, this test began failing on the
                // very first instruction fetch: PC 0x00000004 is segment 0, and the config below
                // establishes an identity SEGMENT MAPPING but never populates a PST entry or a
                // PROGRAM capability, so the fetch takes a protect violation.
                //
                // So `true` was aspirational, not descriptive. Setting it false preserves exactly
                // the behaviour this test has always had, and stops it claiming an MMU set-up it
                // does not build. Running this kernel under REAL translation needs a populated PST
                // and a program capability for segment 0; that is separate work and is tracked as
                // its own task rather than smuggled in here.
                //
                // The identity mapping below is left in place deliberately - it documents the
                // intent, and it is what the eventual real-MMU version will build on.
                MMUEnabled = false,
                PSTBaseAddress = PST_BASE,
                DITBaseAddress = DIT_BASE,
                InitialDomain = 0,
                PhysicalMemorySize = RAM_SIZE,
                DefaultIndexMode = 0,  // PS_AZI (Address Zero Indexed)
                LogDomainChanges = true,
                LogPCBAccess = false,
                LogIndirectCalls = true
            };

            // Identity map low memory (segment 0): Virtual 0x00000000 → Physical 0x00000000
            // This maps the first 128MB segment to physical segment 0
            // Flags: rwx (writable, executable)
            config.SegmentMappings.Add(new MMUConfiguration.SegmentMapping
            {
                Domain = 0,
                Segment = 0,       // Virtual 0x00000000-0x07FFFFFF
                PSN = 0,           // Physical segment 0
                Writable = true,
                UserAccessible = false,
                Shared = false,
                IndexMode = 0      // PS_AZI
            });

            // Map U-area/kernel stack (segment 29): Virtual 0xE8000000 → Physical 0x00000000
            // 0xE8000000 >> 27 = 29 (segment number)
            config.SegmentMappings.Add(new MMUConfiguration.SegmentMapping
            {
                Domain = 0,
                Segment = 29,      // Virtual 0xE8000000-0xEFFFFFFF
                PSN = 0,           // Physical segment 0 (wraparound)
                Writable = true,
                UserAccessible = false,
                Shared = false,
                IndexMode = 0      // PS_AZI
            });

            // Apply configuration to CPU
            cpu.ApplyMMUConfiguration(config);

            // Set ST1 register for privileged mode (PIA bit = 0x00000002)
            regs.ST.PIA = true;  // Privileged mode

            TestContext.WriteLine($"  MMU enabled: {config.MMUEnabled}");
            TestContext.WriteLine($"  PST base: 0x{config.PSTBaseAddress:X8}");
            TestContext.WriteLine($"  DIT base: 0x{config.DITBaseAddress:X8}");
            TestContext.WriteLine($"  Initial domain: {config.InitialDomain}");
            TestContext.WriteLine($"  Physical memory: {config.PhysicalMemorySize / (1024 * 1024)}MB");
            TestContext.WriteLine($"  Segment mappings:");
            TestContext.WriteLine($"    Seg 0 (0x00000000) → PSN 0 (identity map, rwx)");
            TestContext.WriteLine($"    Seg 29 (0xE8000000) → PSN 0 (U-area/stack, rw)");
            TestContext.WriteLine($"  ST.PIA: {regs.ST.PIA} (privileged mode)");
        }

        /// <summary>
        /// Load kernel a.out file into memory
        /// </summary>
        private void LoadKernelAout()
        {
            TestContext.WriteLine("\nLoading kernel a.out file:");
            TestContext.WriteLine($"  File: {kernelAoutPath}");

            aoutLoader = new AOUT500();

            // Load a.out file into memory at LOAD_BASE
            bool success = aoutLoader.LoadAOUT(
                kernelAoutPath,
                systemBus,
                baseAddress: LOAD_BASE,
                dumpHex: false,
                showSymbols: true,
                showRelocs: false,
                showStrings: false
            );

            if (!success)
            {
                Assert.Fail($"Failed to load kernel a.out file from {kernelAoutPath}");
            }

            // Get loaded information
            textBaseAddress = aoutLoader.TextBaseAddress;
            dataBaseAddress = aoutLoader.DataBaseAddress;
            entryPoint = aoutLoader.EntryPoint;
            symbols = aoutLoader.LoadedSymbols;

            TestContext.WriteLine($"\n  Text base: 0x{textBaseAddress:X8}");
            TestContext.WriteLine($"  Data base: 0x{dataBaseAddress:X8}");
            TestContext.WriteLine($"  Entry point from a.out: 0x{entryPoint:X8}");
            TestContext.WriteLine($"  Entry point override: 0x{ENTRY_POINT:X8}");
            TestContext.WriteLine($"  Symbols loaded: {symbols.Length}");

            // Set PC to entry point (use override)
            regs.PC = ENTRY_POINT;
            TestContext.WriteLine($"  Initial PC = 0x{regs.PC:X8}");
        }

        /// <summary>
        /// Test: Disassemble kernel and compare with source code
        /// </summary>
        [Test]
        public void Test_Kernel_DisassembleAndCompare()
        {
            TestContext.WriteLine("\n" + "=".PadRight(80, '='));
            TestContext.WriteLine("Kernel Disassembly vs Source Code Comparison");
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine("");

            // Parse source code to extract function names and line numbers
            var sourceLines = new List<string>();
            if (!string.IsNullOrEmpty(sourceCode))
            {
                sourceLines.AddRange(sourceCode.Split(new[] { '\r', '\n' }, StringSplitOptions.None));
            }

            TestContext.WriteLine("Source Code:");
            TestContext.WriteLine("-".PadRight(80, '-'));
            if (sourceLines.Count > 0)
            {
                for (int i = 0; i < sourceLines.Count && i < 50; i++)  // Show first 50 lines
                {
                    TestContext.WriteLine($"{i + 1,4}: {sourceLines[i]}");
                }
                if (sourceLines.Count > 50)
                {
                    TestContext.WriteLine($"     ... ({sourceLines.Count - 50} more lines)");
                }
            }
            else
            {
                TestContext.WriteLine("  (Source code not available)");
            }

            TestContext.WriteLine("");
            TestContext.WriteLine("Disassembly:");
            TestContext.WriteLine("-".PadRight(80, '-'));

            // Disassemble the text segment starting from entry point
            uint address = ENTRY_POINT;
            uint endAddress = ENTRY_POINT + 256;  // Disassemble first 256 bytes from entry point
            int instrCount = 0;

            var disasmResult = new DisassemblyResult();

            while (address < endAddress && instrCount < 100)
            {
                bool success = disassembler.DisassembleToResult(address, disasmResult);
                if (!success)
                {
                    TestContext.WriteLine($"{address:X8}: ??? ; disassembly failed");
                    break;
                }

                // Check for symbol at this address - print on its own line first (nd500-dis style)
                string symbolName = GetSymbolAtAddress(address);
                if (!string.IsNullOrEmpty(symbolName))
                {
                    // Symbol on separate line: "00000004:                                   start:"
                    TestContext.WriteLine($"{address:X8}:                                   {symbolName}:");
                }

                // Format instruction bytes with proper spacing (up to ~27 chars for 9 bytes)
                string bytes = disasmResult.InstructionBytesBuilder.ToString();
                string instr = disasmResult.InstructionBuilder.ToString();

                // Build the instruction line
                string instrLine = $"{address:X8}: {bytes,-27} {instr}";

                // Check for any operand that references a TEXT symbol address
                // This works for call, go (branch), and any instruction with a code address operand
                uint targetAddress = ExtractFirstAddressOperand(instr);
                if (targetAddress != 0)
                {
                    string targetSymbol = GetTextSymbolAtAddress(targetAddress);
                    if (!string.IsNullOrEmpty(targetSymbol))
                    {
                        instrLine += $"  ; -> <{targetSymbol}>";
                    }
                }

                TestContext.WriteLine(instrLine);

                address += disasmResult.InstructionSize;
                instrCount++;
            }

            TestContext.WriteLine("");
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine($"Disassembled {instrCount} instructions");
            TestContext.WriteLine("=".PadRight(80, '='));

            Assert.Greater(instrCount, 0, "Should disassemble at least one instruction");
        }

        /// <summary>
        /// Test: Step through kernel execution and analyze behavior
        /// </summary>
        [Test]
        public void Test_Kernel_StepThroughExecution()
        {
            TestContext.WriteLine("\n" + "=".PadRight(80, '='));
            TestContext.WriteLine("Starting kernel execution analysis");
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine("");

            const int MAX_STEPS = 100;  // Maximum number of instructions to execute
            int stepCount = 0;
            uint previousPC = 0;

            TestContext.WriteLine($"{"Step",-6} {"Address",-30} {"Bytes",-20} {"Disassembly",-30}");
            TestContext.WriteLine("-".PadRight(90, '-'));

            var disasmResult = new DisassemblyResult();

            // Step through instructions
            while (stepCount < MAX_STEPS)
            {
                previousPC = regs.PC;

                // Disassemble current instruction
                bool disasmSuccess = disassembler.DisassembleToResult(regs.PC, disasmResult);
                if (!disasmSuccess)
                {
                    TestContext.WriteLine($"0x{regs.PC:X8}: (disassembly failed)");
                    break;
                }

                string instrBytes = disasmResult.InstructionBytesBuilder.ToString();
                string instrText = disasmResult.InstructionBuilder.ToString();

                // Get symbol name if available
                string symbolName = GetSymbolAtAddress(regs.PC);
                string location = string.IsNullOrEmpty(symbolName)
                    ? $"0x{regs.PC:X8}"
                    : $"{symbolName}+0x{regs.PC - GetSymbolAddress(symbolName):X}";

                // Execute one instruction
                try
                {
                    cpu.ExecuteOneClockCycle(false);

                    // Check if instruction completed (Cycles == 0)
                    if (regs.Cycles == 0)
                    {
                        stepCount++;

                        // Display execution info
                        TestContext.WriteLine($"{stepCount,-6} {location,-30} {instrBytes,-20} {instrText,-30}");

                        // Display changed registers
                        if (stepCount % 10 == 0 || !string.IsNullOrEmpty(symbolName))
                        {
                            TestContext.WriteLine($"       Registers: I1=0x{regs.I1:X8} I2=0x{regs.I2:X8} I3=0x{regs.I3:X8} PC=0x{regs.PC:X8}");
                        }

                        // Check for halt or infinite loop
                        if (regs.PC == previousPC)
                        {
                            TestContext.WriteLine("\nKernel appears to have halted (PC not advancing)");
                            break;
                        }

                        // Check for specific conditions
                        AnalyzeCurrentState(stepCount, symbolName);
                    }
                }
                catch (Exception ex)
                {
                    TestContext.WriteLine($"\nException at step {stepCount}, PC=0x{regs.PC:X8}:");
                    TestContext.WriteLine($"  {ex.Message}");
                    TestContext.WriteLine($"  Stack trace: {ex.StackTrace}");
                    break;
                }

                // Safety check: prevent infinite loop
                if (stepCount >= MAX_STEPS)
                {
                    TestContext.WriteLine($"\nReached maximum step count ({MAX_STEPS})");
                    break;
                }
            }

            TestContext.WriteLine("");
            TestContext.WriteLine("=".PadRight(80, '='));
            TestContext.WriteLine($"Execution analysis complete - {stepCount} instructions executed");
            TestContext.WriteLine("=".PadRight(80, '='));

            // Test passes if we executed at least some instructions without crashing
            Assert.Greater(stepCount, 0, "Should execute at least one instruction");
        }

        /// <summary>
        /// Analyze current CPU state and report interesting conditions
        /// </summary>
        private void AnalyzeCurrentState(int stepCount, string symbolName)
        {
            // Check if we entered a new function
            if (!string.IsNullOrEmpty(symbolName))
            {
                TestContext.WriteLine($"       -> Function: {symbolName}");
            }

            // Check status flags for interesting conditions
            if (regs.ST.Z || regs.ST.C || regs.ST.O)
            {
                var flags = new List<string>();
                if (regs.ST.Z) flags.Add("Z");
                if (regs.ST.C) flags.Add("C");
                if (regs.ST.O) flags.Add("O");
                if (regs.ST.S) flags.Add("S");
                TestContext.WriteLine($"       -> Flags: {string.Join(" ", flags)}");
            }
        }

        /// <summary>
        /// Get symbol name at given address
        /// </summary>
        private string GetSymbolAtAddress(uint address)
        {
            if (symbols == null) return null;

            for (int i = 0; i < symbols.Length; i++)
            {
                if (symbols[i].Address == address)
                {
                    return symbols[i].Name;
                }
            }

            return null;
        }

        /// <summary>
        /// Get address of symbol by name
        /// </summary>
        private uint GetSymbolAddress(string name)
        {
            if (symbols == null || string.IsNullOrEmpty(name)) return 0;

            for (int i = 0; i < symbols.Length; i++)
            {
                if (symbols[i].Name == name)
                {
                    return symbols[i].Address;
                }
            }

            return 0;
        }

        /// <summary>
        /// Extract first address operand from instruction text.
        /// For ND-500, addresses are prefixed with $ (e.g., "$26", "$0x1A")
        /// Used to find potential symbol references in any instruction.
        /// </summary>
        private uint ExtractFirstAddressOperand(string instrText)
        {
            if (string.IsNullOrEmpty(instrText)) return 0;

            // Find the first $ which starts an address operand
            int dollarIdx = instrText.IndexOf('$');
            if (dollarIdx < 0) return 0;

            // Extract the value after $
            int startIdx = dollarIdx + 1;
            int endIdx = startIdx;

            // Find the end of the number (comma, space, or end of string)
            while (endIdx < instrText.Length)
            {
                char c = instrText[endIdx];
                if (c == ',' || c == ' ' || c == ')') break;
                endIdx++;
            }

            if (endIdx <= startIdx) return 0;

            string valueStr = instrText.Substring(startIdx, endIdx - startIdx);

            // Parse the value (supports 0x prefix for hex)
            if (valueStr.StartsWith("0x") || valueStr.StartsWith("0X"))
            {
                if (uint.TryParse(valueStr.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out uint hexValue))
                {
                    return hexValue;
                }
            }
            else
            {
                if (uint.TryParse(valueStr, out uint decValue))
                {
                    return decValue;
                }
            }

            return 0;
        }

        /// <summary>
        /// Get TEXT symbol name at given address (for code references)
        /// Only returns symbols that are in the TEXT segment (code symbols)
        /// </summary>
        private string GetTextSymbolAtAddress(uint address)
        {
            if (symbols == null) return null;

            for (int i = 0; i < symbols.Length; i++)
            {
                if (symbols[i].Address == address)
                {
                    // Check if it's a TEXT symbol (code, not data)
                    if ((symbols[i].Type & SymbolType.Text) != 0)
                    {
                        return symbols[i].Name;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Test: Verify kernel files were loaded correctly
        /// Note: With identity mapping (kernel.init), loading at address 0 is valid
        /// </summary>
        [Test]
        public void Test_Kernel_FilesLoaded()
        {
            Assert.IsNotNull(aoutLoader, "A.out loader should be initialized");
            // With identity mapping, textBaseAddress = 0 is valid (virtual 0 = physical 0)
            Assert.That(aoutLoader.TextBaseAddress, Is.EqualTo(LOAD_BASE),
                $"Text should be loaded at LOAD_BASE (0x{LOAD_BASE:X8})");
            Assert.IsNotNull(symbols, "Symbols should be loaded");
            Assert.That(symbols.Length, Is.GreaterThan(0), "Should have loaded symbols");

            TestContext.WriteLine($"Text base: 0x{textBaseAddress:X8} (identity mapped to physical)");
            TestContext.WriteLine($"Data base: 0x{dataBaseAddress:X8}");
            TestContext.WriteLine($"Entry point: 0x{entryPoint:X8}");
            TestContext.WriteLine($"Symbols: {symbols.Length}");

            // Display first few symbols
            TestContext.WriteLine("\nFirst 10 symbols:");
            for (int i = 0; i < symbols.Length && i < 10; i++)
            {
                TestContext.WriteLine($"  {symbols[i].Name,-30} @ 0x{symbols[i].Address:X8}");
            }
        }

        /// <summary>
        /// Test: Verify MMU configuration
        /// </summary>
        [Test]
        public void Test_Kernel_MMUConfigured()
        {
            Assert.That(regs.PSTP, Is.EqualTo(PST_BASE), "PST base should be configured");
            Assert.That(regs.DITBASE, Is.EqualTo(DIT_BASE), "DIT base should be configured");
            Assert.That(regs.CAD, Is.EqualTo(0), "Current domain should be 0");
            Assert.That(regs.CED, Is.EqualTo(0), "Executing domain should be 0");
        }
    }
}
