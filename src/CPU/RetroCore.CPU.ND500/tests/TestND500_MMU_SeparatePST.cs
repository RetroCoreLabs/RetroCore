//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests to verify that ProgramAndData segments create SEPARATE PST entries
    /// for program and data capabilities.
    ///
    /// This fixes the bug where both program and data capabilities pointed to the
    /// same PSN, causing data reads to return code bytes instead of data bytes.
    ///
    /// Expected behavior:
    /// - Program fetches from segment 1 (0x08xxxxxx) read from PROG pages
    /// - Data reads from segment 1 (0x08xxxxxx) read from DATA pages
    /// - The "m" and "mp" debugger commands should show different data
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    [Category("SeparatePST")]
    public class TestND500_MMU_SeparatePST
    {
        // Test file path - adjust to your environment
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
        }

        [TearDown]
        public void Teardown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        /// <summary>
        /// Verify that a ProgramAndData segment has different PSN for PC and DC.
        ///
        /// Before fix: Both PC and DC point to same PSN
        /// After fix: PC points to program PSN, DC points to data PSN
        /// </summary>
        [Test]
        public void Test_ProgramAndData_Segment_Has_Separate_PSNs()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Parse DOM to check segment types
            var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);

            TestContext.WriteLine("Analyzing DOM file segments:");

            bool foundProgramAndData = false;
            int programAndDataSegment = -1;

            for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
            {
                var seg = domFile.DOMhdr.SegmentDescriptors[i];
                if (!seg.IsPresent) continue;

                TestContext.WriteLine($"  Seg {i}: Type={seg.Type}, HasProgram={seg.HasProgram}, HasData={seg.HasData}");
                TestContext.WriteLine($"          ProgramSZ={seg.ProgramSZ} bytes, DataSZ={seg.DataSZ} bytes");

                if (seg.Type == SegmentType.ProgramAndData)
                {
                    foundProgramAndData = true;
                    programAndDataSegment = i;
                    TestContext.WriteLine($"  >>> Found ProgramAndData segment at {i}");
                }
            }

            Assert.That(foundProgramAndData, Is.True,
                "DOM file should have at least one ProgramAndData segment for this test");

            // Load DOM into domain 1
            cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: false);

            // Get PCB for domain 1
            var pcb = cpu.GetPCB(1);
            Assert.That(pcb, Is.Not.Null, "PCB for domain 1 should exist");

            // Check capabilities for the ProgramAndData segment
            ushort pc = pcb.ProgramCapabilities[programAndDataSegment];
            ushort dc = pcb.DataCapabilities[programAndDataSegment];

            // Extract PSN from capability (bits 0-12 or similar - check format)
            // Format: PSN is in lower bits, flags in upper bits
            int pcPSN = pc & 0x1FFF;  // PSN mask
            int dcPSN = dc & 0x1FFF;  // PSN mask

            TestContext.WriteLine($"\nSegment {programAndDataSegment} Capabilities:");
            TestContext.WriteLine($"  Program Capability (PC[{programAndDataSegment}]): 0x{pc:X4} -> PSN {pcPSN}");
            TestContext.WriteLine($"  Data Capability (DC[{programAndDataSegment}]):    0x{dc:X4} -> PSN {dcPSN}");

            // THE KEY ASSERTION: PSNs should be DIFFERENT for ProgramAndData segments
            Assert.That(dcPSN, Is.Not.EqualTo(pcPSN),
                $"ProgramAndData segment should have DIFFERENT PSNs for program ({pcPSN}) and data ({dcPSN})");

            TestContext.WriteLine($"\nSUCCESS: Program PSN ({pcPSN}) != Data PSN ({dcPSN})");
        }

        /// <summary>
        /// Verify that PST has separate entries for program and data.
        /// </summary>
        [Test]
        public void Test_PST_Has_Separate_Entries_For_ProgramAndData()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Count PST entries before load
            int pstCountBefore = CountConfiguredPSTEntries();
            TestContext.WriteLine($"PST entries before load: {pstCountBefore}");

            // Parse DOM to count expected segments
            var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);
            int programAndDataCount = 0;
            int totalSegments = 0;

            for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
            {
                var seg = domFile.DOMhdr.SegmentDescriptors[i];
                if (!seg.IsPresent) continue;
                totalSegments++;
                if (seg.Type == SegmentType.ProgramAndData)
                    programAndDataCount++;
            }

            TestContext.WriteLine($"DOM file has {totalSegments} segments, {programAndDataCount} are ProgramAndData");

            // Load DOM
            cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: false);

            // Count PST entries after load
            int pstCountAfter = CountConfiguredPSTEntries();
            TestContext.WriteLine($"PST entries after load: {pstCountAfter}");

            int entriesCreated = pstCountAfter - pstCountBefore;
            TestContext.WriteLine($"PST entries created: {entriesCreated}");

            // For each ProgramAndData segment, we should create 2 PST entries (one for prog, one for data)
            // For other segments, we create 1 PST entry
            int expectedMinEntries = totalSegments + programAndDataCount;

            TestContext.WriteLine($"Expected minimum entries: {expectedMinEntries} ({totalSegments} segments + {programAndDataCount} extra for ProgramAndData)");

            Assert.That(entriesCreated, Is.GreaterThanOrEqualTo(expectedMinEntries),
                $"Should create at least {expectedMinEntries} PST entries for {totalSegments} segments with {programAndDataCount} ProgramAndData");
        }

        /// <summary>
        /// Verify that reading data from a ProgramAndData segment returns data bytes, not code bytes.
        /// Uses TranslateVirtualAddress to get physical addresses, then reads from physical memory.
        /// </summary>
        [Test]
        public void Test_DataRead_Returns_Data_Not_Code()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Parse DOM to find ProgramAndData segment
            var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);

            int testSegment = -1;
            byte[] programData = null;
            byte[] dataData = null;

            for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
            {
                var seg = domFile.DOMhdr.SegmentDescriptors[i];
                if (seg.Type == SegmentType.ProgramAndData && seg.ProgramData != null && seg.DataData != null)
                {
                    testSegment = i;
                    programData = seg.ProgramData;
                    dataData = seg.DataData;
                    break;
                }
            }

            if (testSegment < 0)
            {
                Assert.Inconclusive("No ProgramAndData segment with both program and data found");
                return;
            }

            TestContext.WriteLine($"Testing segment {testSegment}:");
            TestContext.WriteLine($"  Program data: {programData.Length} bytes, first 4: {programData[0]:X2} {programData[1]:X2} {programData[2]:X2} {programData[3]:X2}");
            TestContext.WriteLine($"  Data data: {dataData.Length} bytes, first 4: {dataData[0]:X2} {dataData[1]:X2} {dataData[2]:X2} {dataData[3]:X2}");

            // Check if first bytes are different (they usually are)
            bool firstBytesDifferent = (programData[0] != dataData[0]) ||
                                       (programData[1] != dataData[1]) ||
                                       (programData[2] != dataData[2]) ||
                                       (programData[3] != dataData[3]);

            if (!firstBytesDifferent)
            {
                TestContext.WriteLine("  WARNING: First 4 bytes of program and data are identical - test may not be conclusive");
            }

            // Load DOM
            cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: true);

            // Virtual address for segment (segment number in bits 31-27)
            uint virtualAddr = (uint)(testSegment << 27);

            // Translate using data MMU (isInstruction=false)
            uint dataPhysAddr = cpu.TranslateVirtualAddress(virtualAddr, isWrite: false, isInstruction: false);

            // Translate using program MMU (isInstruction=true)
            uint progPhysAddr = cpu.TranslateVirtualAddress(virtualAddr, isWrite: false, isInstruction: true);

            TestContext.WriteLine($"  Virtual address: 0x{virtualAddr:X8}");
            TestContext.WriteLine($"  Data physical:   0x{dataPhysAddr:X8}");
            TestContext.WriteLine($"  Program physical: 0x{progPhysAddr:X8}");

            // The physical addresses should be DIFFERENT for ProgramAndData segments
            Assert.That(dataPhysAddr, Is.Not.EqualTo(progPhysAddr),
                $"Data and program physical addresses should be different for ProgramAndData segment");

            // Read from physical memory
            byte dataRead0 = systemBus.ReadMemory(dataPhysAddr);
            byte dataRead1 = systemBus.ReadMemory(dataPhysAddr + 1);
            byte dataRead2 = systemBus.ReadMemory(dataPhysAddr + 2);
            byte dataRead3 = systemBus.ReadMemory(dataPhysAddr + 3);

            byte progRead0 = systemBus.ReadMemory(progPhysAddr);
            byte progRead1 = systemBus.ReadMemory(progPhysAddr + 1);
            byte progRead2 = systemBus.ReadMemory(progPhysAddr + 2);
            byte progRead3 = systemBus.ReadMemory(progPhysAddr + 3);

            TestContext.WriteLine($"  Read via data MMU: {dataRead0:X2} {dataRead1:X2} {dataRead2:X2} {dataRead3:X2}");
            TestContext.WriteLine($"  Read via prog MMU: {progRead0:X2} {progRead1:X2} {progRead2:X2} {progRead3:X2}");

            // For ProgramAndData segments:
            // - Data MMU read should return dataData bytes
            // - Program MMU read should return programData bytes

            // Verify data read matches data section
            Assert.That(dataRead0, Is.EqualTo(dataData[0]), $"Data byte 0 mismatch: expected {dataData[0]:X2}, got {dataRead0:X2}");
            Assert.That(dataRead1, Is.EqualTo(dataData[1]), $"Data byte 1 mismatch: expected {dataData[1]:X2}, got {dataRead1:X2}");
            Assert.That(dataRead2, Is.EqualTo(dataData[2]), $"Data byte 2 mismatch: expected {dataData[2]:X2}, got {dataRead2:X2}");
            Assert.That(dataRead3, Is.EqualTo(dataData[3]), $"Data byte 3 mismatch: expected {dataData[3]:X2}, got {dataRead3:X2}");

            // Verify program read matches program section
            Assert.That(progRead0, Is.EqualTo(programData[0]), $"Program byte 0 mismatch: expected {programData[0]:X2}, got {progRead0:X2}");
            Assert.That(progRead1, Is.EqualTo(programData[1]), $"Program byte 1 mismatch: expected {programData[1]:X2}, got {progRead1:X2}");
            Assert.That(progRead2, Is.EqualTo(programData[2]), $"Program byte 2 mismatch: expected {programData[2]:X2}, got {progRead2:X2}");
            Assert.That(progRead3, Is.EqualTo(programData[3]), $"Program byte 3 mismatch: expected {programData[3]:X2}, got {progRead3:X2}");

            TestContext.WriteLine("\nSUCCESS: Data MMU returns data bytes, Program MMU returns program bytes");
        }

        /// <summary>
        /// Count how many PST entries are configured (non-zero).
        /// </summary>
        private int CountConfiguredPSTEntries()
        {
            int count = 0;
            // PST can have up to 8192 entries (13 bits)
            for (int i = 0; i < 8192; i++)
            {
                var pst = cpu.GetPSTEntry(i);
                if (pst.IndexMode != 0)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Test that directly verifies separate PST entries work correctly
        /// for segments with both program and data.
        ///
        /// This test simulates the condition: segDesc.Type == ProgramAndData
        /// by manually setting up PST entries and PCB capabilities.
        /// </summary>
        [Test]
        public void Test_Manual_ProgramAndData_Segment_Setup()
        {
            TestContext.WriteLine("Testing manual ProgramAndData segment configuration");

            // Initialize MMU using ApplyMMUConfiguration (public API)
            var config = MMUConfiguration.CreateMinimalConfig();
            cpu.ApplyMMUConfiguration(config);

            // Constants
            const int NBPG = 2048;  // Bytes per page

            // Create segment data
            uint programSize = 4096;  // 2 pages of program
            uint dataSize = 2048;     // 1 page of data
            uint programPages = (programSize + NBPG - 1) / NBPG;  // 2
            uint dataPages = (dataSize + NBPG - 1) / NBPG;        // 1
            uint totalPages = programPages + dataPages;           // 3

            TestContext.WriteLine($"  Program: {programSize} bytes = {programPages} pages");
            TestContext.WriteLine($"  Data:    {dataSize} bytes = {dataPages} pages");
            TestContext.WriteLine($"  Total:   {totalPages} pages");

            // Use physical pages starting at PFN 100 (arbitrary, must not conflict with MMU structures)
            uint basePFN = 100;

            // Write test patterns to physical memory
            byte[] programData = new byte[programSize];
            byte[] dataDataBytes = new byte[dataSize];

            for (int i = 0; i < programData.Length; i++)
                programData[i] = (byte)(0xAA);  // Program pattern

            for (int i = 0; i < dataDataBytes.Length; i++)
                dataDataBytes[i] = (byte)(0xBB);  // Data pattern

            // Copy to physical memory
            uint progPhysAddr = basePFN * NBPG;
            uint dataPhysAddr = (basePFN + programPages) * NBPG;

            for (uint i = 0; i < programData.Length; i++)
                systemBus.WriteMemory(progPhysAddr + i, programData[i]);

            for (uint i = 0; i < dataDataBytes.Length; i++)
                systemBus.WriteMemory(dataPhysAddr + i, dataDataBytes[i]);

            // ============================================================
            // THE FIX: Create SEPARATE PST entries for program and data
            // ============================================================

            // Allocate PST entry for PROGRAM (PSN 200)
            uint progPsn = 200;
            cpu.SetupPSTEntry(progPsn, 0, basePFN);  // Mode 0 = PS_AZI (direct)

            // Allocate SEPARATE PST entry for DATA (PSN 201)
            uint dataPsn = 201;
            uint dataBasePFN = basePFN + programPages;
            cpu.SetupPSTEntry(dataPsn, 0, dataBasePFN);  // Mode 0 = PS_AZI (direct)

            TestContext.WriteLine($"  Program PST[{progPsn}] -> PFN {basePFN}");
            TestContext.WriteLine($"  Data PST[{dataPsn}] -> PFN {dataBasePFN}");

            // Set up capabilities using public API
            // Program capability for segment 1 -> PSN 200
            cpu.SetupDomainCapability(domain: 0, segment: 1, psn: progPsn,
                                      writable: false, isProgram: true,
                                      userAccessible: false, shared: false);

            // Data capability for segment 1 -> PSN 201 (THE FIX: different from program!)
            cpu.SetupDomainCapability(domain: 0, segment: 1, psn: dataPsn,
                                      writable: true, isProgram: false,
                                      userAccessible: false, shared: false);

            // Get PCB and verify capabilities
            var pcb = cpu.GetPCB(0);
            Assert.That(pcb, Is.Not.Null, "PCB should exist for domain 0");

            // Set privileged mode for MMU testing (bypass user mode check)
            pcb.PrivilegedInstructionsAllowed = true;

            ushort pc1 = pcb.ProgramCapabilities[1];
            ushort dc1 = pcb.DataCapabilities[1];

            int pcPSN = pc1 & 0x1FFF;
            int dcPSN = dc1 & 0x1FFF;

            TestContext.WriteLine($"  PC[1] = 0x{pc1:X4} (PSN={pcPSN})");
            TestContext.WriteLine($"  DC[1] = 0x{dc1:X4} (PSN={dcPSN})");

            // Verify PSNs are DIFFERENT
            Assert.That(pcPSN, Is.Not.EqualTo(dcPSN),
                "Program and Data capabilities should have DIFFERENT PSNs");

            // Enable BOTH program and data MMU
            cpu.EnableProgramMMU();
            cpu.EnableDataMMU();
            cpu.Registers.CAD = 0;
            cpu.Registers.CED = 0;

            // Test translation
            uint virtualAddr = 1 << 27;  // Segment 1, offset 0

            // Translate for data access (isInstruction=false)
            uint dataPhys = cpu.TranslateVirtualAddress(virtualAddr, isWrite: false, isInstruction: false);

            // Translate for program access (isInstruction=true)
            uint progPhys = cpu.TranslateVirtualAddress(virtualAddr, isWrite: false, isInstruction: true);

            TestContext.WriteLine($"\n  Virtual 0x{virtualAddr:X8}:");
            TestContext.WriteLine($"    Data translation:    0x{dataPhys:X8}");
            TestContext.WriteLine($"    Program translation: 0x{progPhys:X8}");

            // THE KEY TEST: Physical addresses should be DIFFERENT
            Assert.That(dataPhys, Is.Not.EqualTo(progPhys),
                "Data and program should translate to different physical addresses");

            // Read from physical and verify correct data
            byte dataVal = systemBus.ReadMemory(dataPhys);
            byte progVal = systemBus.ReadMemory(progPhys);

            TestContext.WriteLine($"    Data value:    0x{dataVal:X2} (expected 0xBB)");
            TestContext.WriteLine($"    Program value: 0x{progVal:X2} (expected 0xAA)");

            Assert.That(dataVal, Is.EqualTo(0xBB), "Data read should return data bytes (0xBB)");
            Assert.That(progVal, Is.EqualTo(0xAA), "Program read should return program bytes (0xAA)");

            TestContext.WriteLine("\nSUCCESS: Separate PST entries work correctly!");
        }
    }
}
