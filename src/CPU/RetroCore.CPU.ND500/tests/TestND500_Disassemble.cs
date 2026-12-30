//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 disassembly functionality
    /// Loads DOM/SEG files and disassembles the code to verify instruction decoding
    ///
    /// Test file: ND/500/FraTor/nc/nc-a06.dom (333KB, NC compiler/assembler)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Disassembly")]
    public class TestND500_Disassemble
    {
        // Test file path
        private static readonly string TEST_DOM_FILE = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "nc-a06.dom");

        private RetroCore.SystemBus.SystemBus mem;
        private RetroCore.SystemBus.SystemBus systemBus;
        private CpuND500 cpu;
        private Registers regs;

        [SetUp]
        public void Setup()
        {
            // Create 16MB physical memory for ND-500
            mem = TestMemory.Create(16 * 1024 * 1024);
            systemBus = mem;

            // Create registers
            regs = new Registers();

            // Create CPU instance
            cpu = new CpuND500(regs, systemBus);

            TestContext.WriteLine("Setup complete: 16MB memory, CPU initialized");
        }

        [Test]
        [Category("Manual")]
        public void Test_Disassemble_NC_A06_First_500_Instructions()
        {
            // Verify test file exists
            Assert.That(File.Exists(TEST_DOM_FILE), Is.True,
                $"Test file not found: {TEST_DOM_FILE}");

            TestContext.WriteLine("");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");
            TestContext.WriteLine("  ND-500 DISASSEMBLY: nc-a06.dom");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");
            TestContext.WriteLine("");

            // Load DOM file into domain 1
            cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: false);

            TestContext.WriteLine("✓ DOM file loaded into domain 1");
            TestContext.WriteLine("");

            // Parse DOM file to get entry point and header info
            var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);


            TestContext.WriteLine("═══════════════════════════════════════════════════════");
            TestContext.WriteLine("  DOM FILE HEADER");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");

            if (domFile.FileHeader is not null)
            {
                TestContext.WriteLine($"LinkLock:         0x{domFile.FileHeader.LinkLock:X4}");
                TestContext.WriteLine($"Version:          {domFile.FileHeader.GetVersionString()}");
                TestContext.WriteLine($"Machine:          {domFile.FileHeader.GetMachineName()}");
                TestContext.WriteLine($"OS:               {domFile.FileHeader.GetOSTypeName()}");

                /*
                TestContext.WriteLine($"Language:         {domFile.FileHeader.GetLanguageName()}");
                TestContext.WriteLine($"Start Address:    0x{domFile.FileHeader.StartAddress:X8}");
                TestContext.WriteLine($"Restart Address:  0x{domFile.FileHeader.RestartAddress:X8}");
                TestContext.WriteLine($"THA:              0x{domFile.FileHeader.THA:X8}");
                TestContext.WriteLine($"Segment Count:    {domFile.FileHeader.SegmentCount}");
                TestContext.WriteLine("");
                */
            }

            TestContext.WriteLine("═══════════════════════════════════════════════════════");
            TestContext.WriteLine("  SEGMENTS");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");


            for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
            {
                var seg = domFile.DOMhdr.SegmentDescriptors[i];
                if (seg.IsPresent)
                {
                    TestContext.WriteLine($"Segment {i}: {seg.Type}");
                    //TestContext.WriteLine($"  Program: Offset={seg.ProgramOffset} pages, Size={seg.ProgramSize} pages");
                    //TestContext.WriteLine($"  Data:    Offset={seg.DataOffset} pages, Size={seg.DataSize} pages");
                    TestContext.WriteLine($"  Attributes: {seg.ProgramAttributes}");
                    TestContext.WriteLine("");
                }
            }

            uint entryPoint = domFile.DOMhdr.common.STADDR;

            TestContext.WriteLine($"Entry Point: 0x{entryPoint:X8}");
            TestContext.WriteLine($"  Segment: {(entryPoint >> 27) & 0x1F}");
            TestContext.WriteLine($"  Offset:  0x{entryPoint & 0x07FFFFFF:X7}");
            TestContext.WriteLine("");

            // Temporarily disable MMU for disassembly
            cpu.DisableMMU();

            TestContext.WriteLine("✓ MMU disabled for disassembly");
            TestContext.WriteLine("");

            // LoadDOMFile allocates physical pages starting from PFN 0
            // Each page is 2KB (0x800 bytes)
            // Physical address = PFN * 0x800
            uint physicalStartAddress = 0;

            TestContext.WriteLine($"Physical start address: 0x{physicalStartAddress:X8}");
            TestContext.WriteLine("");

            // Estimate bytes for 500 instructions
            // ND-500 instructions vary from 2-10 bytes, average ~4 bytes
            // 500 instructions * 4 bytes average = 2000 bytes
            uint estimatedBytes = 2000;
            uint endAddress = physicalStartAddress + estimatedBytes;

            TestContext.WriteLine($"Disassembling from physical 0x{physicalStartAddress:X8} to 0x{endAddress:X8}");
            TestContext.WriteLine($"Estimated range: ~500 instructions (~{estimatedBytes} bytes)");
            TestContext.WriteLine("");
            TestContext.WriteLine("───────────────────────────────────────────────────────");

            // Disassemble from physical memory
            Dictionary<uint, string> disassembly = cpu.Disassemble(physicalStartAddress, endAddress);

            // Display results
            int instructionCount = 0;
            uint currentAddress = entryPoint;

            foreach (var kvp in disassembly)
            {
                uint addr = kvp.Key;
                string instruction = kvp.Value;

                // Stop after ~500 instructions
                if (instructionCount >= 500)
                    break;

                TestContext.WriteLine($"{addr:X8}: {instruction}");
                instructionCount++;
                currentAddress = addr;
            }

            TestContext.WriteLine("───────────────────────────────────────────────────────");
            TestContext.WriteLine($"Total instructions disassembled: {instructionCount}");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");

            // Verify we got some disassembly
            Assert.That(disassembly.Count, Is.GreaterThan(0),
                "Disassembly should produce results");
        }
    }
}
