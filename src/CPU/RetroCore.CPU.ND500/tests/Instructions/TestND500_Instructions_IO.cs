//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Tests for ND-500 I/O processor memory transfer instruction (RIOM)
    /// Tests inter-processor communication between ND-500 and ND-100
    /// Reference: ND-500 Reference Manual §16.23
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("IO")]
    [Category("InterProcessor")]
    public class TestND500_Instructions_IO : ND500InstructionTestBase
    {
        // ND-100 test memory region (mapped via _private offset)
        private const ushort ND100_TEST_BASE = 0x1000;
        private const uint ND100_PRIVATE_OFFSET = 0x40000;  // Default _private offset

        [SetUp]
        public new void Setup()
        {
            base.Setup();

            // Set supervisor mode (PIA bit) - required for RIOM
            regs.ST.PIA = true;

            // Initialize ND100 bridge with default _private offset
            cpu.SetND100PrivateOffset(ND100_PRIVATE_OFFSET);

            // Initialize test data in ND-100 memory space
            InitializeND100TestData();
        }

        /// <summary>
        /// Initialize test data in ND-100 memory space for read tests
        /// </summary>
        private void InitializeND100TestData()
        {
            // Write test pattern to ND-100 memory
            // ND-100 uses word addressing, each word is 2 bytes
            for (ushort i = 0; i < 256; i++)
            {
                ushort testData = (ushort)(0xA000 + i);  // Test pattern: 0xA000, 0xA001, 0xA002, ...
                cpu.WriteND100Word((ushort)(ND100_TEST_BASE + i), testData);
            }
        }

        // ═══════════════════════════════════════════════════════════════════
        // RIOM (Read I/O processor Memory) TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        [Description("RIOM: Basic transfer of single halfword from ND-100 to ND-500")]
        public void Test_RIOM_SingleHalfword()
        {
            // Arrange: RIOM transfers 1 halfword from ND-100[0x1000] to ND-500[0x2000]
            uint nd500DestAddr = TEST_DATA_ADDRESS;
            uint count = 1;

            // Build RIOM instruction using assembler
            // Format: H RIOM <nd100_addr>, <nd500_dest>, <count>
            byte[] instruction = BuildRIOMInstruction(ND100_TEST_BASE, nd500DestAddr, (ushort)count);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act: Execute RIOM
            ExecuteInstruction();

            // Assert: Verify data was transferred
            ushort transferred = ReadHalfword(nd500DestAddr);
            Assert.That(transferred, Is.EqualTo(0xA000), "First halfword should be transferred");

            // Assert: RIOM leaves the status bits UNAFFECTED (ND-05.009.4 section 16.23). Z was
            // clear at test entry and must stay clear - this is NOT a count-dependent Z (an earlier
            // implementation wrongly set Z when count == 0).
            Assert.That(regs.ST.Z, Is.False, "RIOM must not modify the Z flag (status bits unaffected)");

            // Assert: PC advanced correctly
            AssertPCAdvanced(TEST_CODE_ADDRESS, (uint)instruction.Length);
        }

        [Test]
        [Description("RIOM: Transfer multiple halfwords (bulk transfer)")]
        public void Test_RIOM_MultipleHalfwords()
        {
            // Arrange: Transfer 16 halfwords
            uint nd500DestAddr = TEST_DATA_ADDRESS;
            uint count = 16;

            byte[] instruction = BuildRIOMInstruction(ND100_TEST_BASE, nd500DestAddr, (ushort)count);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act
            ExecuteInstruction();

            // Assert: Verify all 16 halfwords were transferred correctly
            for (uint i = 0; i < count; i++)
            {
                ushort expected = (ushort)(0xA000 + i);
                ushort actual = ReadHalfword(nd500DestAddr + (i * 2));
                Assert.That(actual, Is.EqualTo(expected), $"Halfword {i} should match");
            }

            // Status bits unaffected (ND-05.009.4 section 16.23); Z was clear at entry, stays clear.
            Assert.That(regs.ST.Z, Is.False, "RIOM must not modify the Z flag (status bits unaffected)");
        }

        [Test]
        [Description("RIOM: Large transfer (1024 halfwords = 2KB)")]
        public void Test_RIOM_LargeTransfer()
        {
            // Arrange: Initialize larger test data set
            for (ushort i = 0; i < 1024; i++)
            {
                cpu.WriteND100Word((ushort)(ND100_TEST_BASE + i), (ushort)(0xB000 + i));
            }

            uint nd500DestAddr = TEST_DATA_ADDRESS;
            uint count = 1024;

            byte[] instruction = BuildRIOMInstruction(ND100_TEST_BASE, nd500DestAddr, (ushort)count);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act
            ExecuteInstruction();

            // Assert: Verify first, middle, and last elements
            Assert.That(ReadHalfword(nd500DestAddr), Is.EqualTo(0xB000), "First element");
            Assert.That(ReadHalfword(nd500DestAddr + (512 * 2)), Is.EqualTo(0xB200), "Middle element");
            Assert.That(ReadHalfword(nd500DestAddr + (1023 * 2)), Is.EqualTo(0xB3FF), "Last element");
        }

        [Test]
        [Description("RIOM: zero count transfers nothing and leaves the status bits alone")]
        public void Test_RIOM_ZeroCount()
        {
            // Arrange: Transfer 0 halfwords
            uint nd500DestAddr = TEST_DATA_ADDRESS;
            uint count = 0;

            // Write guard pattern to verify no transfer occurs
            WriteHalfword(nd500DestAddr, 0xDEAD);

            // Pre-set the status bits to a known state. ND-05.009.4 section 16.23 says RIOM's
            // "Data status bits: Unaffected", so whatever the caller had must survive the transfer.
            // This test previously asserted Z became TRUE on a zero count - that matched the old
            // implementation, not the manual, and would clobber a caller's condition code.
            regs.ST.Z = false;

            byte[] instruction = BuildRIOMInstruction(ND100_TEST_BASE, nd500DestAddr, (ushort)count);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act
            ExecuteInstruction();

            // Assert: Verify no data was transferred (guard pattern unchanged)
            Assert.That(ReadHalfword(nd500DestAddr), Is.EqualTo(0xDEAD), "No transfer should occur");

            // Assert: status bits untouched
            Assert.That(regs.ST.Z, Is.False, "RIOM must not modify the Z flag (status bits unaffected)");
        }

        [Test]
        [Description("RIOM: live shape - source pointer held in memory, both operands ABSOLUTE")]
        public void Test_RIOM_AbsoluteOperands_PointerInMemory()
        {
            // This reproduces the shape SINTRAN actually drives, which the constant-operand tests
            // above do NOT cover and which hid two real bugs:
            //   * the source operand is ABSOLUTE - a POINTER CELL in ND-500 memory holding the
            //     ND-100 word address - not an immediate. Reading it as a halfword truncated the
            //     live value 0x00210718 to 0x0021.
            //   * the buffer operand is ABSOLUTE, so its VALUE and its ADDRESS differ. The transfer
            //     must land at the operand's address; reading the cell's contents (0) sent the whole
            //     DMA to ND-500 address 0.
            // Note the notation trap: in nd500-as `$x` is CONSTANT and a bare `x` is ABSOLUTE, but
            // the ND-500 disassembler prints `$` in front of ABSOLUTE addresses too. Transcribing a
            // live disassembly line verbatim into a test silently yields CONSTANT.
            uint pointerCell = TEST_DATA_ADDRESS + 0x100;   // holds the ND-100 source word address
            uint buffer = TEST_DATA_ADDRESS + 0x200;   // where the message must land
            uint nd100Addr = 0x12345;                       // above 16 bits, like the live 0x210718
            const uint count = 4;

            for (uint i = 0; i < count; i++)
                cpu.WriteND100Word(nd100Addr + i, (ushort)(0xB100 + i));

            // The pointer cell is a WORD holding the ND-100 word address.
            WriteWord(pointerCell, nd100Addr);

            // Both address operands bare = ABSOLUTE; only the count stays an immediate.
            string assembly = $"H RIOM {pointerCell}, {buffer}, ${count}";
            var asm = ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(asm.Success, Is.True, $"assemble '{assembly}': {string.Join("; ", asm.Errors)}");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);

            // Act
            ExecuteInstruction();

            // Assert: the data landed AT the buffer operand's address, read from the full 20-bit
            // ND-100 address the pointer cell supplied.
            for (uint i = 0; i < count; i++)
            {
                Assert.That(ReadHalfword(buffer + (i * 2)), Is.EqualTo(0xB100 + i),
                    $"element {i} must arrive at the buffer ADDRESS from ND-100 word 0x{nd100Addr + i:X}");
            }
        }

        [Test]
        [Description("RIOM: Privilege violation (user mode should trap)")]
        public void Test_RIOM_PrivilegeViolation()
        {
            // Arrange: Clear supervisor mode
            regs.ST.PIA = false;  // User mode

            byte[] instruction = BuildRIOMInstruction(ND100_TEST_BASE, TEST_DATA_ADDRESS, 1);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act & Assert: Should trap with illegal instruction
            // CPUException is thrown for non-ignorable traps (IIC - Illegal Instruction Code)
            Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "RIOM in user mode should cause trap (IIC - Illegal Instruction Code)");
        }

        [Test]
        [Description("RIOM: source may be a PHYSICAL ND-100 word address above 16 bits")]
        public void Test_RIOM_HighPhysicalSourceAddress()
        {
            // The ND-100 has a 24-bit address bus and RIOM's source operand is a WORD-wide PHYSICAL
            // word address (see Riom.cs: "Operand 1 (ND-100 Address, Read) ... Data type: Word").
            // Live proof: SINTRAN hands the ND-500 swapper the source pointer 0x210718
            // (= byte 0x420E30, the 5MPM message buffer), which no 16-bit path can express.
            //
            // This replaces an earlier "address wraparound" test that asserted the transfer wrapped
            // at 0xFFFF. That encoded the old 16-bit-only implementation, not the hardware: wrapping
            // a DMA source at 64 KW would silently corrupt every real transfer above that boundary.
            uint nd100Addr = 0x12000;   // above 0xFFFF, so it exercises the widened path
            uint count = 8;

            for (uint i = 0; i < count; i++)
                cpu.WriteND100Word(nd100Addr + i, (ushort)(0xC000 + i));

            byte[] instruction = BuildRIOMInstruction(nd100Addr, TEST_DATA_ADDRESS, (ushort)count);
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            // Act
            ExecuteInstruction();

            // Assert: every halfword arrives from the high source address, none truncated to 16 bits
            for (uint i = 0; i < count; i++)
            {
                Assert.That(ReadHalfword(TEST_DATA_ADDRESS + (i * 2)), Is.EqualTo(0xC000 + i),
                    $"element {i} from ND-100 word address 0x{nd100Addr + i:X}");
            }
        }

        [Test]
        [Description("RIOM: a REGISTER buffer operand is illegal (IOS trap)")]
        public void Test_RIOM_RegisterBuffer_RaisesIos()
        {
            // The buffer operand is fetched by a LADDR (load-address) request (microcode CS 012261),
            // and ND-05.009.4 section 15.4 says "Registers and constants have no address in memory
            // and are illegal as operands". A register has no effective address, so it must trap with
            // IOS (Illegal Operand Specifier, trap 34), not silently write to garbage. IOS is
            // non-ignorable, so it surfaces as a CPUException.
            regs.ST.PIA = true;   // supervisor - so we reach the operand check, not the IIC check
            // Source constant, buffer = register r1, count constant. `$x` = CONSTANT, `rN` = REGISTER.
            string assembly = "H RIOM $4096, r1, $4";
            var asm = ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(asm.Success, Is.True, $"assemble '{assembly}': {string.Join("; ", asm.Errors)}");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);

            Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "RIOM with a register buffer operand must raise IOS");
        }

        [Test]
        [Description("RIOM: a CONSTANT buffer operand is illegal (IOS trap)")]
        public void Test_RIOM_ConstantBuffer_RaisesIos()
        {
            // Same rule as the register case: a constant has no address in memory. This is exactly
            // the shape the OLD unit tests used (`H RIOM $a, $b, $c`) - which only passed because the
            // buggy implementation read the operand's VALUE as the destination. With the fix the
            // buffer is an effective address, and a CONSTANT buffer is an illegal specifier -> IOS.
            regs.ST.PIA = true;
            string assembly = "H RIOM $4096, $8192, $4";   // buffer $8192 = CONSTANT
            var asm = ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(asm.Success, Is.True, $"assemble '{assembly}': {string.Join("; ", asm.Errors)}");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);

            Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "RIOM with a constant buffer operand must raise IOS");
        }

        // ═══════════════════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Build RIOM instruction using ND500Assembler
        /// Format: H RIOM <nd100_addr>, <nd500_dest>, <count>
        /// Opcode: 0xFE76
        /// </summary>
        private byte[] BuildRIOMInstruction(uint nd100Addr, uint nd500Dest, ushort count)
        {
            // Assembly syntax: H RIOM $<nd100_addr>, <nd500_dest>, $<count>
            // In nd500-as syntax `$` = CONSTANT and a bare number = ABSOLUTE.
            //
            // The BUFFER operand deliberately has NO `$`. Operand 2 (Buffer, Write) does not accept
            // CONSTANT mode - Riom.cs's operand spec lists only LOCAL, RECORD, REGISTER, PRE_INDEXED,
            // ABSOLUTE - because the transfer destination is the operand's EFFECTIVE ADDRESS, not its
            // value. These tests previously encoded it as `$<dest>`, which only worked because the
            // implementation read the operand's value; that hid a real bug, found when live SINTRAN
            // drove the ND-500 swapper through RIOM with an ABSOLUTE buffer operand and the transfer
            // went to address 0. Source and count remain CONSTANT - both legal for their operands.
            string assembly = $"H RIOM ${nd100Addr}, {nd500Dest}, ${count}";

            var result = ND500Assembler.AssembleSingleStatement(assembly);

            if (!result.Success)
            {
                throw new System.InvalidOperationException(
                    $"Failed to assemble '{assembly}': {string.Join("; ", result.Errors)}");
            }

            return result.Bytes;
        }
    }
}
