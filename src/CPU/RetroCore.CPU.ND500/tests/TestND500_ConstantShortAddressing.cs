//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for CONSTANT_SHORT addressing mode
    ///
    /// Background:
    /// A critical bug was found in the C version (nd500x) where CONSTANT_SHORT operands
    /// were being read as 0 instead of their actual values. The bug was in the operand
    /// reading functions that tried to read from an empty data[] array instead of
    /// extracting the value from the address code (address_code & 0x3F).
    ///
    /// This test suite validates that the C# implementation correctly handles CONSTANT_SHORT:
    /// - Values are extracted from address code during fetch/decode
    /// - Values are correctly read during execution
    /// - Instructions like INIT with $20 read 20, not 0
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("AddressingModes")]
    [Category("ConstantShort")]
    public class TestND500_ConstantShortAddressing : ND500InstructionTestBase
    {
        /// <summary>
        /// Helper: Assemble instruction and load into memory
        /// </summary>
        private byte[] AssembleAndLoad(string assembly, uint address)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);

            Assert.That(result.Success, Is.True,
                $"Assembly failed for '{assembly}': {string.Join("; ", result.Errors)}");

            // Write instruction to memory
            for (int i = 0; i < result.Bytes.Length; i++)
            {
                mem.WriteMemory(address + (uint)i, result.Bytes[i]);
            }

            return result.Bytes;
        }

        /// <summary>
        /// Test 1: INIT instruction with realistic stack addresses
        ///
        /// INIT in real code uses upper memory addresses for stack setup.
        /// This test uses addresses within test memory bounds (~2MB range)
        /// with reasonable stack offset and size.
        /// </summary>
        [Test]
        public void Test_INIT_WithConstantShort_ReadsCorrectValue()
        {
            // Assemble: INIT with upper memory address (within test RAM)
            // Base: 0x200000 (2MB) - using hex syntax like kernel
            // Offset: 0x1000 (4KB)
            // Size: 0x10000 (64KB)
            string assembly = "init $0x200000,$0x1000,$0x10000";

            var bytes = AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

            // Debug: Print assembled bytes
            Console.WriteLine($"Assembled bytes: {BitConverter.ToString(bytes)}");

            // Set up initial state
            regs.PC = TEST_CODE_ADDRESS;

            // Execute instruction
            ExecuteInstruction(TEST_CODE_ADDRESS);

            // The INIT instruction sets up:
            // - B register = operand 1 (bottom of stack)
            // - TOS register = operand 1 + operand 3 (top of stack limit)
            // - SP (at B+8 in memory) = operand 1 + operand 2 (stack pointer)

            // With operands: 2097152, 4096, 65536
            // Expected:
            // - B = 0x200000
            // - TOS = 0x200000 + 0x10000 = 0x210000
            // - SP (at B+8) = 0x200000 + 0x1000 = 0x201000

            Assert.That(regs.B, Is.EqualTo(0x200000u),
                "B register should be set to first operand (0x200000 = upper memory base)");

            Assert.That(regs.TOS, Is.EqualTo(0x210000u),
                "TOS register should be B + third operand (0x200000 + 0x10000 = 0x210000)");

            // Read SP from memory at B+8
            uint sp = ReadWord(regs.B + 8);

            Assert.That(sp, Is.EqualTo(0x201000u),
                "SP (at B+8) should be B + second operand (0x200000 + 0x1000 = 0x201000)");
        }

        /// <summary>
        /// Test 2: Simple assignment with CONSTANT_SHORT
        ///
        /// Tests: W1 := $15
        /// Expected: I1 register = 15
        /// Bug behavior: I1 = 0
        /// </summary>
        [Test]
        public void Test_Move_ConstantShort_ToRegister()
        {
            // Test multiple values to ensure bit extraction is correct
            uint[] testValues = { 0, 1, 15, 31, 32, 63 }; // 0-63 range for CONSTANT_SHORT

            foreach (uint value in testValues)
            {
                // Reset CPU
                Setup();

                // Assemble: W1 := $value
                string assembly = $"w1 := ${value}";
                var bytes = AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

                // Execute
                regs.PC = TEST_CODE_ADDRESS;
                regs.I1 = 0xDEADBEEF; // Set to garbage value

                ExecuteInstruction(TEST_CODE_ADDRESS);

                // Verify
                Assert.That(regs.I1, Is.EqualTo(value),
                    $"W1 := ${value} should set I1 to {value}, not 0. " +
                    $"CONSTANT_SHORT bug if value is 0!");
            }
        }

        /// <summary>
        /// Test 3: Arithmetic with CONSTANT_SHORT
        ///
        /// Tests: W1 + $10
        /// Expected: Result includes the constant value 10
        /// Bug behavior: Would add 0 instead of 10
        /// </summary>
        [Test]
        public void Test_Arithmetic_WithConstantShort()
        {
            // Assemble: W1 + $10
            string assembly = "w1 + $10";
            var bytes = AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

            // Set up: I1 = 5
            regs.I1 = 5;
            regs.PC = TEST_CODE_ADDRESS;

            // Execute
            ExecuteInstruction(TEST_CODE_ADDRESS);

            // Expected: I1 = 5 + 10 = 15
            Assert.That(regs.I1, Is.EqualTo(15u),
                "W1 + $10 with I1=5 should result in 15. " +
                "If result is 5, CONSTANT_SHORT was read as 0!");
        }

        /// <summary>
        /// Test 4: Comparison with CONSTANT_SHORT
        ///
        /// Tests: W1 - $20 (sets flags based on result)
        /// Expected: Flags reflect (I1 - 20)
        /// Bug behavior: Flags would reflect (I1 - 0)
        /// </summary>
        [Test]
        public void Test_Compare_WithConstantShort_SetsFlags()
        {
            // Test case 1: I1 = 20, subtract 20, should set Z flag
            {
                Setup();
                string assembly = "w1 - $20";
                AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

                regs.I1 = 20;
                regs.PC = TEST_CODE_ADDRESS;
                regs.ST.Z = false; // Clear Z flag

                ExecuteInstruction(TEST_CODE_ADDRESS);

                Assert.That(regs.ST.Z, Is.True,
                    "20 - 20 should set Z flag. " +
                    "If Z is false, CONSTANT_SHORT was read as 0 (20 - 0 = 20, not zero)");
            }

            // Test case 2: I1 = 10, subtract 20, should set S flag (negative)
            {
                Setup();
                string assembly = "w1 - $20";
                AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

                regs.I1 = 10;
                regs.PC = TEST_CODE_ADDRESS;
                regs.ST.S = false; // Clear S flag

                ExecuteInstruction(TEST_CODE_ADDRESS);

                Assert.That(regs.ST.S, Is.True,
                    "10 - 20 = -10 should set S flag (negative). " +
                    "If S is false, CONSTANT_SHORT was read as 0 (10 - 0 = 10, positive)");
            }
        }

        /// <summary>
        /// Test 5: Verify CONSTANT_SHORT range (0-63)
        ///
        /// CONSTANT_SHORT uses 6 bits (address_code & 0x3F), so valid range is 0-63.
        /// Test boundary values.
        /// </summary>
        [Test]
        public void Test_ConstantShort_BoundaryValues()
        {
            uint[] boundaryValues = { 0, 1, 31, 32, 62, 63 };

            foreach (uint value in boundaryValues)
            {
                Setup();

                // Use subtraction to verify exact value
                // W1 - $value should set Z flag when I1 = value
                string assembly = $"w1 - ${value}";
                AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

                regs.I1 = value;
                regs.PC = TEST_CODE_ADDRESS;
                regs.ST.Z = false;

                ExecuteInstruction(TEST_CODE_ADDRESS);

                Assert.That(regs.ST.Z, Is.True,
                    $"I1={value} minus ${value} should set Z flag (result=0). " +
                    $"If Z is false, CONSTANT_SHORT value {value} was not read correctly!");
            }
        }

        /// <summary>
        /// Test 6: INIT instruction with multiple realistic operands
        ///
        /// Tests INIT with upper memory base address (within test RAM) and
        /// reasonable stack configuration values.
        /// </summary>
        [Test]
        public void Test_MultipleConstantShort_InSameInstruction()
        {
            // INIT with realistic values (within test memory)
            // Base: 0x300000 (3MB) - using hex syntax like kernel
            // Offset: 0x2000 (8KB)
            // Size: 0x20000 (128KB)

            string assembly = "init $0x300000,$0x2000,$0x20000";
            AssembleAndLoad(assembly, TEST_CODE_ADDRESS);

            regs.PC = TEST_CODE_ADDRESS;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(regs.B, Is.EqualTo(0x300000u),
                "First operand should set B to upper memory base (0x300000)");

            uint sp = ReadWord(regs.B + 8);
            Assert.That(sp, Is.EqualTo(0x302000u),
                "Second operand should set SP to base + offset (0x300000 + 0x2000 = 0x302000)");

            Assert.That(regs.TOS, Is.EqualTo(0x320000u),
                "Third operand should set TOS to base + size (0x300000 + 0x20000 = 0x320000)");
        }
    }
}
