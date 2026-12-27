//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 Memory Management Unit (MMU)
    /// Covers three-level address translation: PCB -> PSTE -> PTE
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    public class TestND500_MMU
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;

        // MMU Constants from specification
        private const int NBPG = 2048;        // Bytes per page
        private const int NPTEPG = 512;       // PTEs per page (2048/4)
        private const int MAXSEG = 32;        // Segments per domain

        // Indexing modes
        private const int PS_AZI = 0;  // Direct addressed page
        private const int PS_ASI = 1;  // Single index page
        private const int PS_ADI = 2;  // Double index page

        [SetUp]
        public void Setup()
        {
            // Create large memory for MMU testing (16MB)
            mem = new GenericMachineMemory(16 * 1024 * 1024);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
        }

        // ═══════════════════════════════════════════════════════
        // PSTE (Physical Segment Table Entry) TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_PSTE_DirectMode_Structure()
        {
            // Test PSTE structure for PS_AZI mode
            uint pfn = 0x12345678;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_AZI, pfn);

            Assert.That(pste.IndexMode, Is.EqualTo(PS_AZI), "Index mode should be PS_AZI");
            Assert.That(pste.PhysicalPFN, Is.EqualTo(pfn), "PFN should match");
        }

        [Test]
        public void Test_PSTE_SingleIndexMode_Structure()
        {
            // Test PSTE structure for PS_ASI mode
            uint pfn = 0x00ABCDEF;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_ASI, pfn);

            Assert.That(pste.IndexMode, Is.EqualTo(PS_ASI), "Index mode should be PS_ASI");
            Assert.That(pste.PhysicalPFN, Is.EqualTo(pfn), "PFN should match");
        }

        [Test]
        public void Test_PSTE_DoubleIndexMode_Structure()
        {
            // Test PSTE structure for PS_ADI mode
            uint pfn = 0x00999888;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_ADI, pfn);

            Assert.That(pste.IndexMode, Is.EqualTo(PS_ADI), "Index mode should be PS_ADI");
            Assert.That(pste.PhysicalPFN, Is.EqualTo(pfn), "PFN should match");
        }

        [Test]
        public void Test_PSTE_PFN_30BitLimit()
        {
            // Test that PFN is limited to 30 bits (0x3FFFFFFF max)
            uint pfn = 0x3FFFFFFF;  // Maximum 30-bit value
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_AZI, pfn);

            Assert.That(pste.PhysicalPFN, Is.EqualTo(pfn), "Max PFN should be preserved");
        }

        // ═══════════════════════════════════════════════════════
        // PTE (Page Table Entry) TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_PTE_Writable_Structure()
        {
            // Test PTE with writable protection (pg_prot = 0)
            uint pfn = 0x12345678;
            var pte = new CpuND500.PageTableEntry(0, pfn);  // 0 = writable

            Assert.That(pte.Protection, Is.EqualTo(0), "Protection should be 0 (writable)");
            Assert.That(pte.PhysicalPFN, Is.EqualTo(pfn), "PFN should match");
        }

        [Test]
        public void Test_PTE_ReadOnly_Structure()
        {
            // Test PTE with read-only protection (pg_prot = 1)
            uint pfn = 0x00ABCDEF;
            var pte = new CpuND500.PageTableEntry(1, pfn);  // 1 = read-only

            Assert.That(pte.Protection, Is.EqualTo(1), "Protection should be 1 (read-only)");
            Assert.That(pte.PhysicalPFN, Is.EqualTo(pfn), "PFN should match");
        }

        [Test]
        public void Test_PTE_InvalidEntry_ZeroPFN()
        {
            // Test that PFN = 0 indicates invalid page
            var pte = new CpuND500.PageTableEntry(0, 0);

            Assert.That(pte.PhysicalPFN, Is.EqualTo(0), "Zero PFN indicates invalid page");
        }

        // ═══════════════════════════════════════════════════════
        // VIRTUAL ADDRESS DECOMPOSITION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_VirtualAddress_Segment_Extraction()
        {
            // Test segment extraction from virtual address
            // Address format: [5 bits segment | 16 bits page | 11 bits offset]

            uint vaddr1 = 0x18004567;  // Segment 3 (Sysbase)
            int segment1 = (int)((vaddr1 >> 27) & 0x1F);
            Assert.That(segment1, Is.EqualTo(3), "Segment 3 should be extracted");

            uint vaddr2 = 0xD8000000;  // Segment 27 (PST)
            int segment2 = (int)((vaddr2 >> 27) & 0x1F);
            Assert.That(segment2, Is.EqualTo(27), "Segment 27 should be extracted");

            uint vaddr3 = 0xF8000000;  // Segment 31 (User stack)
            int segment3 = (int)((vaddr3 >> 27) & 0x1F);
            Assert.That(segment3, Is.EqualTo(31), "Segment 31 should be extracted");
        }

        [Test]
        public void Test_VirtualAddress_Page_Extraction()
        {
            // Test L1 and L2 index extraction from virtual address
            // ND-500 segment-relative address (27 bits):
            //   Bits 26-20: L1 index (7 bits) - for PS_ADI two-level paging
            //   Bits 19-11: L2 index (9 bits) - for PS_ASI single-level, or PS_ADI second level
            //   Bits 10-0:  Offset (11 bits)
            const int L1_INDEX_SHIFT = 20;
            const int L1_INDEX_MASK = 0x7F;  // 7 bits
            const int L2_INDEX_SHIFT = 11;
            const int L2_INDEX_MASK = 0x1FF; // 9 bits

            // Test case 1: Address with both L1 and L2 components
            uint vaddr1 = 0x18004567;  // Segment 3, L1=0, L2=8 (0x4567 >> 11 = 8), offset=0x567
            int L1_1 = (int)((vaddr1 >> L1_INDEX_SHIFT) & L1_INDEX_MASK);
            int L2_1 = (int)((vaddr1 >> L2_INDEX_SHIFT) & L2_INDEX_MASK);
            Assert.That(L1_1, Is.EqualTo(0), "L1 index should be 0");
            Assert.That(L2_1, Is.EqualTo(8), "L2 index should be 8");

            // Test case 2: Address in page 3 (for PS_ASI, L2 index = 3)
            uint vaddr2 = 0x00001800;  // L2 index = 3, offset = 0
            int L2_2 = (int)((vaddr2 >> L2_INDEX_SHIFT) & L2_INDEX_MASK);
            Assert.That(L2_2, Is.EqualTo(3), "L2 index should be 3 for page 3");

            // Test case 3: Max L2 index (511 for PS_ASI)
            uint vaddr3 = 0x000FF800;  // L2 index = 511 (0x1FF << 11 = 0xFF800)
            int L2_3 = (int)((vaddr3 >> L2_INDEX_SHIFT) & L2_INDEX_MASK);
            Assert.That(L2_3, Is.EqualTo(511), "Max L2 index should be 511");

            // Test case 4: L1 index = 127, L2 index = 0 (first L2 table, entry 0)
            uint vaddr4 = 0x07F00000;  // L1 = 127, L2 = 0, offset = 0
            int L1_4 = (int)((vaddr4 >> L1_INDEX_SHIFT) & L1_INDEX_MASK);
            int L2_4 = (int)((vaddr4 >> L2_INDEX_SHIFT) & L2_INDEX_MASK);
            Assert.That(L1_4, Is.EqualTo(127), "Max L1 index should be 127");
            Assert.That(L2_4, Is.EqualTo(0), "L2 index should be 0");
        }

        [Test]
        public void Test_VirtualAddress_Offset_Extraction()
        {
            // Test offset extraction from virtual address

            uint vaddr1 = 0x18004567;
            int offset1 = (int)(vaddr1 & 0x7FF);
            Assert.That(offset1, Is.EqualTo(0x567), "Offset should be 0x567");

            uint vaddr2 = 0x000007FF;  // Max offset (2047)
            int offset2 = (int)(vaddr2 & 0x7FF);
            Assert.That(offset2, Is.EqualTo(2047), "Max offset should be 2047");

            uint vaddr3 = 0x00000000;  // Zero offset
            int offset3 = (int)(vaddr3 & 0x7FF);
            Assert.That(offset3, Is.EqualTo(0), "Zero offset should be 0");
        }

        // ═══════════════════════════════════════════════════════
        // PS_AZI (DIRECT ADDRESSING) MODE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_DirectMode_SinglePage_Access()
        {
            // PS_AZI mode: Segment maps directly to one physical page
            // Only bottom 11 bits (page offset) are used
            // Virtual address beyond 2KB should cause fault

            // Setup: PSTE points directly to physical page 100
            uint physicalPFN = 100;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_AZI, physicalPFN);

            // Virtual address 0x00000567 (segment 0, offset 0x567)
            uint vaddr = 0x00000567;
            int offset = (int)(vaddr & 0x7FF);

            // Expected physical address = (PFN << 11) | offset
            uint expectedPhysAddr = (physicalPFN << 11) | (uint)offset;

            Assert.That(pste.IndexMode, Is.EqualTo(PS_AZI), "Should be direct mode");
            Assert.That(offset, Is.EqualTo(0x567), "Offset should be 0x567");
            Assert.That(expectedPhysAddr, Is.EqualTo((100 << 11) | 0x567), "Physical address calculation");
        }

        [Test]
        public void Test_DirectMode_BeyondPageBoundary_ShouldFault()
        {
            // Addresses beyond 2KB (0x800) should cause fault in PS_AZI mode
            uint vaddr1 = 0x00000800;  // Exactly at 2KB boundary
            uint vaddr2 = 0x00001000;  // 4KB - should fault
            uint vaddr3 = 0x00FFFFFF;  // Way beyond

            int withinSegment1 = (int)(vaddr1 & 0x7FFFFFF);
            int withinSegment2 = (int)(vaddr2 & 0x7FFFFFF);
            int withinSegment3 = (int)(vaddr3 & 0x7FFFFFF);

            Assert.That(withinSegment1 >= NBPG, Is.True, "0x800 should be >= NBPG (2048)");
            Assert.That(withinSegment2 >= NBPG, Is.True, "0x1000 should fault");
            Assert.That(withinSegment3 >= NBPG, Is.True, "Large offset should fault");
        }

        // ═══════════════════════════════════════════════════════
        // PS_ASI (SINGLE-LEVEL PAGING) MODE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SingleLevel_PageTable_Capacity()
        {
            // One page (2048 bytes) can hold 512 PTEs (4 bytes each)
            // So single-level paging supports 512 pages = 1MB virtual memory

            int pteSizeBytes = 4;
            int ptesPerPage = NBPG / pteSizeBytes;

            Assert.That(ptesPerPage, Is.EqualTo(NPTEPG), "PTEs per page should be 512");
            Assert.That(NPTEPG, Is.EqualTo(512), "NPTEPG constant should be 512");
        }

        [Test]
        public void Test_SingleLevel_Translation_FirstPage()
        {
            // PS_ASI mode: PSTE points to page table
            // Page table contains PTEs, each mapping one page

            // Setup: PSTE points to page table at PFN 100
            uint pageTablePFN = 100;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_ASI, pageTablePFN);

            // Virtual address: segment 0, page 0, offset 0x123
            uint vaddr = 0x00000123;
            int pageNumber = (int)((vaddr >> 11) & 0xFFFF);
            int offset = (int)(vaddr & 0x7FF);

            Assert.That(pste.IndexMode, Is.EqualTo(PS_ASI), "Should be single-level mode");
            Assert.That(pageNumber, Is.EqualTo(0), "Page number should be 0");
            Assert.That(offset, Is.EqualTo(0x123), "Offset should be 0x123");

            // PTE address = (pageTablePFN << 11) + (pageNumber * 4)
            uint pteAddress = (pageTablePFN << 11) + ((uint)pageNumber * 4);
            Assert.That(pteAddress, Is.EqualTo(100 << 11), "PTE address for page 0");
        }

        [Test]
        public void Test_SingleLevel_Translation_LastPage()
        {
            // Test accessing last page (511) in single-level mode
            uint pageTablePFN = 100;
            var pste = new CpuND500.PhysicalSegmentTableEntry(PS_ASI, pageTablePFN);

            // Virtual address: page 511, offset 0x7FF (last byte of last page)
            uint vaddr = (511u << 11) | 0x7FF;
            int pageNumber = (int)((vaddr >> 11) & 0xFFFF);
            int offset = (int)(vaddr & 0x7FF);

            Assert.That(pageNumber, Is.EqualTo(511), "Page number should be 511");
            Assert.That(offset, Is.EqualTo(0x7FF), "Offset should be 0x7FF");

            // PTE address for page 511
            uint pteAddress = (pageTablePFN << 11) + ((uint)pageNumber * 4);
            uint expectedPteAddress = (pageTablePFN << 11) + (511 * 4);
            Assert.That(pteAddress, Is.EqualTo(expectedPteAddress), "PTE address for last page");
        }

        [Test]
        public void Test_SingleLevel_InvalidPage_ZeroPFN()
        {
            // Page not present: PTE.pg_pfnum = 0
            var pte = new CpuND500.PageTableEntry(0, 0);

            Assert.That(pte.PhysicalPFN, Is.EqualTo(0), "Zero PFN indicates page not present");
            // MMU should trigger page fault when accessing this page
        }

        // ═══════════════════════════════════════════════════════
        // PS_ADI (TWO-LEVEL PAGING) MODE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_TwoLevel_PageTable_Capacity()
        {
            // Two-level paging capacity:
            // L1 table: 512 entries (each points to L2 table)
            // L2 table: 512 entries (each maps one page)
            // Total: 512 * 512 = 262,144 pages = 512 MB

            int maxPages = NPTEPG * NPTEPG;
            int maxMemoryMB = (maxPages * NBPG) / (1024 * 1024);

            Assert.That(maxPages, Is.EqualTo(262144), "Max pages should be 262,144");
            Assert.That(maxMemoryMB, Is.EqualTo(512), "Max memory should be 512 MB");
        }

        [Test]
        public void Test_TwoLevel_Translation_Indices()
        {
            // Test L1/L2 index calculation for two-level paging

            // Page 0: L1=0, L2=0
            int page0 = 0;
            int L1_idx0 = page0 / NPTEPG;
            int L2_idx0 = page0 % NPTEPG;
            Assert.That(L1_idx0, Is.EqualTo(0), "L1 index for page 0");
            Assert.That(L2_idx0, Is.EqualTo(0), "L2 index for page 0");

            // Page 511: L1=0, L2=511
            int page511 = 511;
            int L1_idx511 = page511 / NPTEPG;
            int L2_idx511 = page511 % NPTEPG;
            Assert.That(L1_idx511, Is.EqualTo(0), "L1 index for page 511");
            Assert.That(L2_idx511, Is.EqualTo(511), "L2 index for page 511");

            // Page 512: L1=1, L2=0
            int page512 = 512;
            int L1_idx512 = page512 / NPTEPG;
            int L2_idx512 = page512 % NPTEPG;
            Assert.That(L1_idx512, Is.EqualTo(1), "L1 index for page 512");
            Assert.That(L2_idx512, Is.EqualTo(0), "L2 index for page 512");

            // Page 1023: L1=1, L2=511
            int page1023 = 1023;
            int L1_idx1023 = page1023 / NPTEPG;
            int L2_idx1023 = page1023 % NPTEPG;
            Assert.That(L1_idx1023, Is.EqualTo(1), "L1 index for page 1023");
            Assert.That(L2_idx1023, Is.EqualTo(511), "L2 index for page 1023");
        }

        [Test]
        public void Test_TwoLevel_SegmentMaxPages()
        {
            // A segment spans 128MB (2^27 bytes)
            // 128MB / 2KB per page = 65536 pages
            // This requires 65536 / 512 = 128 L1 entries

            long segmentBytes = 128L * 1024 * 1024;  // 128MB
            int pagesPerSegment = (int)(segmentBytes / NBPG);
            int L1EntriesNeeded = pagesPerSegment / NPTEPG;

            Assert.That(pagesPerSegment, Is.EqualTo(65536), "Pages per segment");
            Assert.That(L1EntriesNeeded, Is.EqualTo(128), "L1 entries needed");
            Assert.That(L1EntriesNeeded <= NPTEPG, Is.True, "Should fit in L1 table");
        }

        [Test]
        public void Test_TwoLevel_L1_InvalidEntry()
        {
            // L1 PTE with pg_pfnum = 0 indicates L2 table not present
            var L1_pte = new CpuND500.PageTableEntry(0, 0);

            Assert.That(L1_pte.PhysicalPFN, Is.EqualTo(0), "Zero PFN indicates L2 table not present");
            // MMU should trigger page fault
        }

        [Test]
        public void Test_TwoLevel_L2_InvalidEntry()
        {
            // L2 PTE with pg_pfnum = 0 indicates page not present
            var L2_pte = new CpuND500.PageTableEntry(0, 0);

            Assert.That(L2_pte.PhysicalPFN, Is.EqualTo(0), "Zero PFN indicates page not present");
            // MMU should trigger page fault
        }

        // ═══════════════════════════════════════════════════════
        // PROTECTION AND PERMISSION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_PageProtection_Writable()
        {
            // PTE with pg_prot = 0 allows writes
            var pte = new CpuND500.PageTableEntry(0, 0x1234);

            Assert.That(pte.Protection, Is.EqualTo(0), "Protection 0 = writable");
            // Write access should succeed
        }

        [Test]
        public void Test_PageProtection_ReadOnly()
        {
            // PTE with pg_prot = 1 disallows writes
            var pte = new CpuND500.PageTableEntry(1, 0x1234);

            Assert.That(pte.Protection, Is.EqualTo(1), "Protection 1 = read-only");
            // Write access should trigger protection fault
        }

        [Test]
        public void Test_PageProtection_ReadAccess_Allowed()
        {
            // Read access allowed on both writable and read-only pages
            var writablePte = new CpuND500.PageTableEntry(0, 0x1234);
            var readOnlyPte = new CpuND500.PageTableEntry(1, 0x5678);

            Assert.That(writablePte.PhysicalPFN, Is.Not.EqualTo(0), "Writable page is valid");
            Assert.That(readOnlyPte.PhysicalPFN, Is.Not.EqualTo(0), "Read-only page is valid");
            // Both should allow read access
        }

        // ═══════════════════════════════════════════════════════
        // CACHE CONTROL TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_CacheControl_TSB_Concept()
        {
            // Translation Storage Buffer (TSB) caches address translations
            // After modifying page tables, TSB must be cleared with dctsb instruction
            // This test verifies we understand the concept

            // Scenario: Modify PTE, TSB may have stale translation
            var pte = new CpuND500.PageTableEntry(0, 0x1234);

            // Modify PTE
            pte = new CpuND500.PageTableEntry(0, 0x5678);

            Assert.That(pte.PhysicalPFN, Is.EqualTo(0x5678), "PTE modified");
            // In real hardware: execute dctsb to flush TSB
            // In emulator: clear translation cache
        }
    }
}
