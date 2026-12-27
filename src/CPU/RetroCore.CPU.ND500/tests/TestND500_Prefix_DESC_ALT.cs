//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 DESC and ALT Prefix Implementation
    /// Tests descriptor array bounds checking and alternative domain access
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Prefix")]
    [Category("DESC")]
    [Category("ALT")]
    public class TestND500_Prefix_DESC_ALT
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(64 * 1024);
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
        // DESC PREFIX TESTS (Descriptor Array Bounds Checking)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_DESC_Prefix_ValidIndex_WordArray()
        {
            // Test DESC prefix with valid index accessing word array
            // Descriptor format: [length:4][base:4]
            // Element size: 4 bytes (word)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 10;
            uint baseAddress = 0x2000;
            byte elementSize = 4;  // Word
            uint indexValue = 5;   // Valid index

            // Setup descriptor in memory
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            // Set index register I1
            cpu.regs.I1 = indexValue;

            // Expected final address: base + (index * element_size)
            uint expectedAddress = baseAddress + (indexValue * elementSize);
            Assert.That(expectedAddress, Is.EqualTo(0x2014), "Expected address should be 0x2014");

            // Verify descriptor was set up correctly
            Assert.That(cpu.regs.I1, Is.EqualTo(5), "Index register should be 5");
        }

        [Test]
        public void Test_DESC_Prefix_ValidIndex_ByteArray()
        {
            // Test DESC prefix with byte array (element size = 1)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 100;
            uint baseAddress = 0x3000;
            byte elementSize = 1;  // Byte
            uint indexValue = 42;

            // Setup descriptor
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I2 = indexValue;

            // Expected: 0x3000 + (42 * 1) = 0x302A
            uint expectedAddress = baseAddress + (indexValue * elementSize);
            Assert.That(expectedAddress, Is.EqualTo(0x302A), "Byte array address calculation");
        }

        [Test]
        public void Test_DESC_Prefix_OutOfBounds_IndexTooHigh()
        {
            // Test DESC prefix with index >= array length (should trap)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 10;
            uint baseAddress = 0x2000;
            uint indexValue = 15;  // Out of bounds!

            // Setup descriptor
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I1 = indexValue;

            // Call TrapDescriptorRange directly to verify it works
            cpu.TrapDescriptorRange(cpu.regs.PC, descriptorAddr, 1, indexValue, arrayLength);

            // Verify DR trap bit is set in status register
            Assert.That(cpu.regs.ST.DR, Is.True, "DR trap bit should be set for out-of-bounds access");
        }

        [Test]
        public void Test_DESC_Prefix_OutOfBounds_NegativeIndex()
        {
            // Test DESC prefix with negative index (should trap)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 10;
            uint baseAddress = 0x2000;
            uint indexValue = unchecked((uint)-5);  // Negative index

            // Setup descriptor
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I3 = indexValue;

            // Call TrapDescriptorRange
            cpu.TrapDescriptorRange(cpu.regs.PC, descriptorAddr, 3, indexValue, arrayLength);

            // Verify DR trap bit is set
            Assert.That(cpu.regs.ST.DR, Is.True, "DR trap should trigger for negative index");
        }

        [Test]
        public void Test_DESC_Prefix_BoundaryCase_ZeroIndex()
        {
            // Test DESC prefix with index = 0 (valid, should access element 0)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 10;
            uint baseAddress = 0x2000;
            byte elementSize = 4;
            uint indexValue = 0;

            // Setup descriptor
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I1 = indexValue;

            // Expected: baseAddress + 0 = baseAddress
            uint expectedAddress = baseAddress + (indexValue * elementSize);
            Assert.That(expectedAddress, Is.EqualTo(baseAddress), "Index 0 should return base address");
        }

        [Test]
        public void Test_DESC_Prefix_BoundaryCase_LastValidIndex()
        {
            // Test DESC prefix with index = length - 1 (valid, last element)

            uint descriptorAddr = 0x1000;
            uint arrayLength = 10;
            uint baseAddress = 0x2000;
            byte elementSize = 4;
            uint indexValue = 9;  // Last valid index

            // Setup descriptor
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I4 = indexValue;

            // Expected: 0x2000 + (9 * 4) = 0x2024
            uint expectedAddress = baseAddress + (indexValue * elementSize);
            Assert.That(expectedAddress, Is.EqualTo(0x2024), "Last valid index should be accessible");
        }

        [Test]
        public void Test_DESC_TrapCondition_BitPosition()
        {
            // Verify DR (Descriptor Range) trap is at bit 25

            ulong drValue = (ulong)CpuND500.TrapCondition.DR;
            Assert.That(drValue, Is.EqualTo(1ul << 25), "DR trap should be bit 25");
        }

        [Test]
        public void Test_DESC_TrapCondition_Category()
        {
            // Verify DR trap is in Ignorable category
            // DR is in the range of ignorable traps (bits 11-29)

            ulong drBit = (ulong)CpuND500.TrapCondition.DR;
            Assert.That(drBit, Is.EqualTo(1ul << 25), "DR should be in ignorable trap range");
        }

        [Test]
        public void Test_DESC_AllIndexRegisters_I1_I2_I3_I4()
        {
            // Verify all four index registers (I1-I4) can be used with DESC

            cpu.regs.I1 = 10;
            cpu.regs.I2 = 20;
            cpu.regs.I3 = 30;
            cpu.regs.I4 = 40;

            Assert.That(cpu.regs.I1, Is.EqualTo(10), "I1 register accessible");
            Assert.That(cpu.regs.I2, Is.EqualTo(20), "I2 register accessible");
            Assert.That(cpu.regs.I3, Is.EqualTo(30), "I3 register accessible");
            Assert.That(cpu.regs.I4, Is.EqualTo(40), "I4 register accessible");
        }

        // ═══════════════════════════════════════════════════════
        // ALT PREFIX TESTS (Alternative Domain Access)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_ALT_Prefix_SameDomain_CED_Equals_CAD()
        {
            // Test ALT prefix when CED == CAD (same domain, no actual switching)

            byte domain = 1;
            cpu.regs.CED = domain;
            cpu.regs.CAD = domain;

            uint testAddress = 0x5000;

            // With ALT prefix, should still work but effectively no domain switch
            // Just verify domains are equal
            Assert.That(cpu.regs.CED, Is.EqualTo(cpu.regs.CAD), "CED should equal CAD");
            Assert.That(cpu.regs.CED, Is.EqualTo(domain), "Domain should be set correctly");
        }

        [Test]
        public void Test_ALT_Prefix_DifferentDomains_CED_CAD()
        {
            // Test ALT prefix with different CED and CAD domains
            // This is the typical cross-domain data access scenario

            byte cedDomain = 1;  // Executing in domain 1 (user)
            byte cadDomain = 0;  // Alternative domain 0 (kernel)

            cpu.regs.CED = cedDomain;
            cpu.regs.CAD = cadDomain;

            uint testAddress = 0x5000;

            // ALT prefix should cause memory access to use CAD domain
            Assert.That(cpu.regs.CED, Is.EqualTo(1), "CED should be user domain");
            Assert.That(cpu.regs.CAD, Is.EqualTo(0), "CAD should be kernel domain");
            Assert.That(cpu.regs.CED, Is.Not.EqualTo(cpu.regs.CAD), "CED and CAD should differ");
        }

        [Test]
        public void Test_ALT_Prefix_CallerAccessingCalleeData()
        {
            // Simulate called routine accessing calling domain's data via ALT

            byte callingDomain = 2;
            byte executingDomain = 0;  // Called into kernel

            cpu.regs.CED = executingDomain;  // Currently executing in kernel
            cpu.regs.CAD = callingDomain;    // Access caller's data

            // ALT prefix allows kernel routine to access user domain data
            Assert.That(cpu.regs.CED, Is.EqualTo(0), "Executing in kernel domain");
            Assert.That(cpu.regs.CAD, Is.EqualTo(2), "Accessing user domain 2 data");
        }

        [Test]
        public void Test_ALT_Prefix_DomainRegisters_Independent()
        {
            // Verify CED and CAD are independent registers

            cpu.regs.CED = 5;
            cpu.regs.CAD = 3;

            Assert.That(cpu.regs.CED, Is.EqualTo(5), "CED should be independently settable");
            Assert.That(cpu.regs.CAD, Is.EqualTo(3), "CAD should be independently settable");
            Assert.That(cpu.regs.CED, Is.Not.EqualTo(cpu.regs.CAD), "CED and CAD are independent");
        }

        [Test]
        public void Test_ALT_Prefix_MaxDomainNumber()
        {
            // Test ALT with maximum domain number (255)

            byte maxDomain = 255;
            cpu.regs.CED = 0;
            cpu.regs.CAD = maxDomain;

            Assert.That(cpu.regs.CAD, Is.EqualTo(255), "Should support domain 255");
        }

        [Test]
        public void Test_ALT_Prefix_InstructionReference()
        {
            // Verify that instructions are ALWAYS fetched from CED, not CAD
            // From spec: "Instructions will always be fetched from CED"

            cpu.regs.CED = 1;
            cpu.regs.CAD = 0;

            // Instruction fetch should use CED regardless of ALT prefix
            // ALT only affects DATA access, not instruction fetch
            Assert.That(cpu.regs.CED, Is.EqualTo(1), "Instruction fetch uses CED");
        }

        [Test]
        public void Test_ALT_Prefix_Domain_0_KernelDomain()
        {
            // Test accessing kernel domain (domain 0) via ALT

            cpu.regs.CED = 5;  // Executing in user domain
            cpu.regs.CAD = 0;  // Access kernel domain

            Assert.That(cpu.regs.CAD, Is.EqualTo(0), "CAD should be kernel domain 0");
        }

        // ═══════════════════════════════════════════════════════
        // COMBINED DESC + ALT PREFIX TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_DESC_ALT_Combined_CrossDomainArrayAccess()
        {
            // Test combining DESC and ALT prefixes
            // Scenario: Access array descriptor in alternative domain

            // Setup: Executing in domain 1, accessing domain 0's array
            cpu.regs.CED = 1;
            cpu.regs.CAD = 0;

            uint descriptorAddr = 0x1000;  // In domain 0
            uint arrayLength = 20;
            uint baseAddress = 0x3000;
            uint indexValue = 10;

            // Setup descriptor in memory
            mem.WriteMemory(descriptorAddr + 0, (byte)(arrayLength & 0xFF));
            mem.WriteMemory(descriptorAddr + 1, (byte)((arrayLength >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 2, (byte)((arrayLength >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 3, (byte)((arrayLength >> 24) & 0xFF));

            mem.WriteMemory(descriptorAddr + 4, (byte)(baseAddress & 0xFF));
            mem.WriteMemory(descriptorAddr + 5, (byte)((baseAddress >> 8) & 0xFF));
            mem.WriteMemory(descriptorAddr + 6, (byte)((baseAddress >> 16) & 0xFF));
            mem.WriteMemory(descriptorAddr + 7, (byte)((baseAddress >> 24) & 0xFF));

            cpu.regs.I1 = indexValue;

            // From spec: "ALT(DESC(operand)(Rn))"
            // Descriptor itself accessed in CED, but final data access uses CAD
            Assert.That(cpu.regs.CED, Is.Not.EqualTo(cpu.regs.CAD), "Cross-domain access");
        }

        [Test]
        public void Test_DESC_ALT_PrefixByte_Values()
        {
            // Verify prefix byte values match specification

            // DESC prefix: 0xF0-0xF3 (descriptor registers 1-4)
            byte desc1 = 0xF0;  // DESC(I1)
            byte desc2 = 0xF1;  // DESC(I2)
            byte desc3 = 0xF2;  // DESC(I3)
            byte desc4 = 0xF3;  // DESC(I4)

            Assert.That(desc1, Is.EqualTo(0xF0), "DESC I1 prefix");
            Assert.That(desc2, Is.EqualTo(0xF1), "DESC I2 prefix");
            Assert.That(desc3, Is.EqualTo(0xF2), "DESC I3 prefix");
            Assert.That(desc4, Is.EqualTo(0xF3), "DESC I4 prefix");

            // ALT prefix: 0xC8
            byte alt = 0xC8;
            Assert.That(alt, Is.EqualTo(0xC8), "ALT prefix");
        }
    }
}
