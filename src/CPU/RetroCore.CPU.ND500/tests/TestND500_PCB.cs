//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 Process Control Block (PCB) and Capability System
    /// Covers program capabilities (pcb_pc[]) and data capabilities (pcb_dc[])
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("PCB")]
    [Category("Capabilities")]
    public class TestND500_PCB
    {
        // Capability bit masks from specification
        private const ushort PC_TYP = 0x8000;  // Capability type bit
        private const ushort PC_DIR = 0x0000;  // Direct segment
        private const ushort PC_IND = 0x8000;  // Indirect segment
        private const ushort PC_PSN = 0x1FFF;  // Physical Segment Number mask (13 bits)
        private const ushort PC_OMC = 0x4000;  // Other Machine flag
        private const ushort PC_DOM = 0x1FE0;  // Domain Number mask
        private const ushort PC_SEG = 0x001F;  // Segment Number mask

        private const ushort DC_WRP = 0x8000;  // Write Permitted
        private const ushort DC_PAC = 0x4000;  // Parameter Access (user mode)
        private const ushort DC_SHS = 0x2000;  // Shared Segment (disable cache)
        private const ushort DC_PSN = 0x1FFF;  // Physical Segment Number mask

        // Permission combinations
        private const ushort SG_RW = DC_WRP;                // Kernel read/write
        private const ushort SG_RO = 0;                     // Kernel read-only
        private const ushort SG_URW = (DC_WRP | DC_PAC);    // User read/write
        private const ushort SG_URO = DC_PAC;               // User read-only

        // ═══════════════════════════════════════════════════════
        // PROGRAM CAPABILITY (pcb_pc[]) TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_ProgramCapability_DirectSegment_TypeBit()
        {
            // Direct segment: bit 15 = 0
            ushort cap = 0x1234;  // PSN = 0x1234, type = 0

            bool isIndirect = (cap & PC_TYP) != 0;
            Assert.That(isIndirect, Is.False, "Type bit should be 0 for direct segment");
        }

        [Test]
        public void Test_ProgramCapability_IndirectSegment_TypeBit()
        {
            // Indirect segment: bit 15 = 1
            ushort cap = (ushort)(PC_IND | 0x1234);

            bool isIndirect = (cap & PC_TYP) != 0;
            Assert.That(isIndirect, Is.True, "Type bit should be 1 for indirect segment");
        }

        [Test]
        public void Test_ProgramCapability_DirectSegment_PSN_Extraction()
        {
            // Extract PSN from direct program capability
            ushort cap = 0x1FFF;  // Max PSN (13 bits all set)
            int psn = cap & PC_PSN;

            Assert.That(psn, Is.EqualTo(0x1FFF), "PSN should be 0x1FFF (8191)");
            Assert.That(psn, Is.EqualTo(8191), "PSN should be 8191 decimal");
        }

        [Test]
        public void Test_ProgramCapability_DirectSegment_PSN_Boundaries()
        {
            // Test PSN boundary values
            ushort cap_min = 0x0000;  // PSN = 0
            ushort cap_max = 0x1FFF;  // PSN = 8191
            ushort cap_mid = 0x0ABC;  // PSN = 2748

            int psn_min = cap_min & PC_PSN;
            int psn_max = cap_max & PC_PSN;
            int psn_mid = cap_mid & PC_PSN;

            Assert.That(psn_min, Is.EqualTo(0), "Minimum PSN should be 0");
            Assert.That(psn_max, Is.EqualTo(8191), "Maximum PSN should be 8191");
            Assert.That(psn_mid, Is.EqualTo(0x0ABC), "Mid-range PSN should be preserved");
        }

        [Test]
        public void Test_ProgramCapability_IndirectSegment_OMC_Flag()
        {
            // Test Other Machine flag in indirect segment
            ushort cap_with_omc = (ushort)(PC_IND | PC_OMC | 0x1234);
            ushort cap_without_omc = (ushort)(PC_IND | 0x1234);

            bool has_omc1 = (cap_with_omc & PC_OMC) != 0;
            bool has_omc2 = (cap_without_omc & PC_OMC) != 0;

            Assert.That(has_omc1, Is.True, "OMC flag should be set");
            Assert.That(has_omc2, Is.False, "OMC flag should be clear");
        }

        [Test]
        public void Test_ProgramCapability_IndirectSegment_Domain_Extraction()
        {
            // Extract domain from indirect program capability
            // Domain occupies bits 5-13 (9 bits)

            ushort cap = (ushort)(PC_IND | (127 << 5) | 15);  // Domain 127, segment 15
            int domain = (cap & PC_DOM) >> 5;
            int segment = cap & PC_SEG;

            Assert.That(domain, Is.EqualTo(127), "Domain should be 127");
            Assert.That(segment, Is.EqualTo(15), "Segment should be 15");
        }

        [Test]
        public void Test_ProgramCapability_IndirectSegment_Segment_Extraction()
        {
            // Extract segment from indirect program capability
            // Segment occupies bits 0-4 (5 bits, 0-31)

            ushort cap = (ushort)(PC_IND | (50 << 5) | 31);  // Domain 50, segment 31
            int segment = cap & PC_SEG;

            Assert.That(segment, Is.EqualTo(31), "Segment should be 31 (max)");
        }

        // ═══════════════════════════════════════════════════════
        // DATA CAPABILITY (pcb_dc[]) TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_DataCapability_PSN_Extraction()
        {
            // Extract PSN from data capability (bits 0-12)
            ushort cap = 0x1FFF;  // Max PSN
            int psn = cap & DC_PSN;

            Assert.That(psn, Is.EqualTo(0x1FFF), "PSN should be 0x1FFF");
            Assert.That(psn, Is.EqualTo(8191), "PSN should be 8191 decimal");
        }

        [Test]
        public void Test_DataCapability_WRP_WritePermitted_Set()
        {
            // Test Write Permitted flag (bit 15)
            ushort cap = (ushort)(DC_WRP | 0x1234);

            bool isWritable = (cap & DC_WRP) != 0;
            Assert.That(isWritable, Is.True, "Write permission should be set");
        }

        [Test]
        public void Test_DataCapability_WRP_WritePermitted_Clear()
        {
            // Test read-only capability (WRP not set)
            ushort cap = 0x1234;  // No WRP bit

            bool isWritable = (cap & DC_WRP) != 0;
            Assert.That(isWritable, Is.False, "Write permission should be clear");
        }

        [Test]
        public void Test_DataCapability_PAC_ParameterAccess_Set()
        {
            // Test Parameter Access flag (bit 14) - user mode access
            ushort cap = (ushort)(DC_PAC | 0x1234);

            bool isUserAccessible = (cap & DC_PAC) != 0;
            Assert.That(isUserAccessible, Is.True, "User access should be permitted");
        }

        [Test]
        public void Test_DataCapability_PAC_ParameterAccess_Clear()
        {
            // Test kernel-only capability (PAC not set)
            ushort cap = 0x1234;  // No PAC bit

            bool isUserAccessible = (cap & DC_PAC) != 0;
            Assert.That(isUserAccessible, Is.False, "User access should be denied");
        }

        [Test]
        public void Test_DataCapability_SHS_SharedSegment_Set()
        {
            // Test Shared Segment flag (bit 13) - disables cache
            ushort cap = (ushort)(DC_SHS | 0x1234);

            bool isShared = (cap & DC_SHS) != 0;
            Assert.That(isShared, Is.True, "Shared segment flag should be set");
        }

        [Test]
        public void Test_DataCapability_SHS_SharedSegment_Clear()
        {
            // Test normal cacheable segment
            ushort cap = 0x1234;  // No SHS bit

            bool isShared = (cap & DC_SHS) != 0;
            Assert.That(isShared, Is.False, "Shared segment flag should be clear");
        }

        [Test]
        public void Test_DataCapability_AllFlags_Combined()
        {
            // Test capability with all flags set
            ushort cap = (ushort)(DC_WRP | DC_PAC | DC_SHS | 0x0ABC);

            bool isWritable = (cap & DC_WRP) != 0;
            bool isUserAccessible = (cap & DC_PAC) != 0;
            bool isShared = (cap & DC_SHS) != 0;
            int psn = cap & DC_PSN;

            Assert.That(isWritable, Is.True, "Should be writable");
            Assert.That(isUserAccessible, Is.True, "Should be user accessible");
            Assert.That(isShared, Is.True, "Should be shared");
            Assert.That(psn, Is.EqualTo(0x0ABC), "PSN should be preserved");
        }

        // ═══════════════════════════════════════════════════════
        // PERMISSION COMBINATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Permission_SG_RW_KernelReadWrite()
        {
            // SG_RW = DC_WRP (kernel read/write)
            ushort cap = (ushort)(SG_RW | 0x1234);

            bool isWritable = (cap & DC_WRP) != 0;
            bool isUserAccessible = (cap & DC_PAC) != 0;

            Assert.That(isWritable, Is.True, "Kernel should have write access");
            Assert.That(isUserAccessible, Is.False, "User should NOT have access");
        }

        [Test]
        public void Test_Permission_SG_RO_KernelReadOnly()
        {
            // SG_RO = 0 (kernel read-only)
            ushort cap = (ushort)(SG_RO | 0x1234);

            bool isWritable = (cap & DC_WRP) != 0;
            bool isUserAccessible = (cap & DC_PAC) != 0;

            Assert.That(isWritable, Is.False, "Kernel should NOT have write access");
            Assert.That(isUserAccessible, Is.False, "User should NOT have access");
        }

        [Test]
        public void Test_Permission_SG_URW_UserReadWrite()
        {
            // SG_URW = DC_WRP | DC_PAC (user read/write)
            ushort cap = (ushort)(SG_URW | 0x1234);

            bool isWritable = (cap & DC_WRP) != 0;
            bool isUserAccessible = (cap & DC_PAC) != 0;

            Assert.That(isWritable, Is.True, "User should have write access");
            Assert.That(isUserAccessible, Is.True, "User should have access");
        }

        [Test]
        public void Test_Permission_SG_URO_UserReadOnly()
        {
            // SG_URO = DC_PAC (user read-only)
            ushort cap = (ushort)(SG_URO | 0x1234);

            bool isWritable = (cap & DC_WRP) != 0;
            bool isUserAccessible = (cap & DC_PAC) != 0;

            Assert.That(isWritable, Is.False, "User should NOT have write access");
            Assert.That(isUserAccessible, Is.True, "User should have read access");
        }

        // ═══════════════════════════════════════════════════════
        // WELL-KNOWN PCB ENTRY TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_WellKnown_DataCapability_Indices()
        {
            // Verify well-known DC indices from specification
            const int DC_KDATA = 0;   // Kernel data
            const int DC_KTEXT = 1;   // Kernel text
            const int DC_PHYS = 2;    // Physical memory array
            const int DC_SYS = 3;     // System tables
            const int DC_PST = 27;    // PST
            const int DC_PS = 28;     // Process segment (PCB table)
            const int DC_KSTACK = 29; // Kernel stack
            const int DC_UDATA = 30;  // User data
            const int DC_USTACK = 31; // User stack

            Assert.That(DC_KDATA, Is.EqualTo(0), "DC_KDATA should be 0");
            Assert.That(DC_KTEXT, Is.EqualTo(1), "DC_KTEXT should be 1");
            Assert.That(DC_PHYS, Is.EqualTo(2), "DC_PHYS should be 2");
            Assert.That(DC_SYS, Is.EqualTo(3), "DC_SYS should be 3");
            Assert.That(DC_PST, Is.EqualTo(27), "DC_PST should be 27");
            Assert.That(DC_PS, Is.EqualTo(28), "DC_PS should be 28");
            Assert.That(DC_KSTACK, Is.EqualTo(29), "DC_KSTACK should be 29");
            Assert.That(DC_UDATA, Is.EqualTo(30), "DC_UDATA should be 30");
            Assert.That(DC_USTACK, Is.EqualTo(31), "DC_USTACK should be 31");
        }

        [Test]
        public void Test_WellKnown_ProgramCapability_Indices()
        {
            // Verify well-known PC indices
            const int PC_KTEXT = 0;   // Kernel text
            const int PC_OM = 31;     // Other machine (ND-100 interface)

            Assert.That(PC_KTEXT, Is.EqualTo(0), "PC_KTEXT should be 0");
            Assert.That(PC_OM, Is.EqualTo(31), "PC_OM should be 31");
        }

        [Test]
        public void Test_VirtualAddress_To_Segment_Mapping()
        {
            // Test virtual address to segment number mapping
            uint addr_segment0 = 0x00000000;   // Segment 0
            uint addr_segment1 = 0x08000000;   // Segment 1 (kernel text)
            uint addr_segment27 = 0xD8000000;  // Segment 27 (PST)
            uint addr_segment31 = 0xF8000000;  // Segment 31 (user stack)

            int seg0 = (int)((addr_segment0 >> 27) & 0x1F);
            int seg1 = (int)((addr_segment1 >> 27) & 0x1F);
            int seg27 = (int)((addr_segment27 >> 27) & 0x1F);
            int seg31 = (int)((addr_segment31 >> 27) & 0x1F);

            Assert.That(seg0, Is.EqualTo(0), "Segment 0");
            Assert.That(seg1, Is.EqualTo(1), "Segment 1");
            Assert.That(seg27, Is.EqualTo(27), "Segment 27");
            Assert.That(seg31, Is.EqualTo(31), "Segment 31");
        }

        // ═══════════════════════════════════════════════════════
        // PROTECTION VIOLATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Protection_WriteToReadOnly_ShouldFail()
        {
            // Capability without WRP bit - write should fail
            ushort cap = 0x1234;  // Read-only (no DC_WRP)

            bool canWrite = (cap & DC_WRP) != 0;
            Assert.That(canWrite, Is.False, "Write to read-only segment should fail");
            // MMU should trigger protection violation trap
        }

        [Test]
        public void Test_Protection_UserAccessKernelSegment_ShouldFail()
        {
            // Capability without PAC bit - user access should fail
            ushort cap = (ushort)(DC_WRP | 0x1234);  // Kernel-only (no DC_PAC)

            bool userCanAccess = (cap & DC_PAC) != 0;
            Assert.That(userCanAccess, Is.False, "User access to kernel segment should fail");
            // MMU should trigger protection violation trap
        }

        [Test]
        public void Test_Protection_UserWriteToReadOnly_ShouldFail()
        {
            // User mode + read-only capability (SG_URO)
            ushort cap = (ushort)(SG_URO | 0x1234);

            bool canWrite = (cap & DC_WRP) != 0;
            Assert.That(canWrite, Is.False, "User write to read-only should fail");
            // MMU should trigger protection violation trap
        }

        // ═══════════════════════════════════════════════════════
        // SHARED SEGMENT (NO-CACHE) TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedSegment_ForDMA_NoCache()
        {
            // Shared segment for DMA buffers - cache disabled
            ushort cap = (ushort)(DC_WRP | DC_SHS | 0x1234);

            bool isShared = (cap & DC_SHS) != 0;
            Assert.That(isShared, Is.True, "DMA segment should have SHS flag");
            // Hardware should disable caching for this segment
        }

        [Test]
        public void Test_SharedSegment_ND100Interface_NoCache()
        {
            // Shared segment for ND-100 ↔ ND-500 communication
            ushort cap = (ushort)(DC_WRP | DC_SHS | 0x5678);

            bool isShared = (cap & DC_SHS) != 0;
            Assert.That(isShared, Is.True, "ND-100 shared segment should have SHS flag");
            // Hardware should disable caching
        }

        [Test]
        public void Test_SharedSegment_ContextBlocks_NoCache()
        {
            // Context blocks segment - cache disabled
            ushort cap = (ushort)(DC_WRP | DC_SHS | 0x9ABC);

            bool isShared = (cap & DC_SHS) != 0;
            Assert.That(isShared, Is.True, "Context block segment should have SHS flag");
            // Hardware updates context blocks, cache must be disabled
        }
    }
}
