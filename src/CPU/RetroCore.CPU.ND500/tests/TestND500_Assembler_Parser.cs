//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using RetroCore.CPU.ND500.Assembler;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 assembler parser
    /// Validates assembly text parsing and machine code generation
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("Parser")]
    public class TestND500_Assembler_Parser
    {
        // ═══════════════════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════════════════

        private void AssertAssembly(string assembly, params byte[] expectedBytes)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);

            if (!result.Success)
            {
                var errorMsg = result.Errors.Count > 0 ? result.Errors[0].Message : "Unknown error";
                Assert.Fail($"Failed to assemble '{assembly}': {errorMsg}");
            }

            CollectionAssert.AreEqual(expectedBytes, result.Bytes,
                $"Machine code mismatch for '{assembly}'.\n" +
                $"Expected: {string.Join(" ", expectedBytes.Select(b => $"{b:X2}"))}\n" +
                $"Got:      {string.Join(" ", result.Bytes.Select(b => $"{b:X2}"))}");
        }

        private void AssertAssemblyFails(string assembly, string expectedErrorSubstring = null)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);

            Assert.That(result.Success, Is.False,
                $"Assembly should have failed but succeeded: '{assembly}'");

            if (expectedErrorSubstring != null)
            {
                var errorMsg = result.Errors.Count > 0 ? result.Errors[0].Message : "";
                Assert.That(errorMsg, Does.Contain(expectedErrorSubstring),
                    $"Error message should contain '{expectedErrorSubstring}' but was: {errorMsg}");
            }
        }

        // ═══════════════════════════════════════════════════════════════════
        // UNARY OPERATION TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Unary_W1_NEG()
        {
            // w1 neg - Negate W1 register (no operands)
            // Opcode: 0x0090 = 1-byte opcode: 90
            AssertAssembly("w1 neg", 0x90);
        }

        [Test]
        public void Test_Unary_W2_NEG()
        {
            // w2 neg - Negate W2 register (no operands)
            // Opcode: 0x0091 = 1-byte opcode: 91
            AssertAssembly("w2 neg", 0x91);
        }

        [Test]
        public void Test_Unary_W1_ABS()
        {
            // w1 abs - Absolute value of W1 register (no operands)
            // Opcode: 0xFF08 = 2-byte opcode (big-endian): FF 08
            AssertAssembly("w1 abs", 0xFF, 0x08);
        }

        [Test]
        public void Test_Standard_W_INCR_Local()
        {
            // w incr b.68 - Increment word at local b.68 (HAS operand)
            // Opcode: 0x004F for W INCR
            // Operand: b.68 short local = 68/4 = 17 = 0x11, encoded as 0x40 + 0x11 = 0x51
            AssertAssembly("w incr b.68", 0x4F, 0x51);
        }

        // ═══════════════════════════════════════════════════════════════════
        // LADDR (LOAD ADDRESS) TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_LADDR_Local()
        {
            // w1 laddr b.36 - Load address of local variable
            // Opcode FD3C with operand 49 (big-endian): FD 3C 49
            AssertAssembly("w1 laddr b.36", 0xFD, 0x3C, 0x49);
        }

        [Test]
        public void Test_LADDR_Record()
        {
            // w2 laddr b.84 - Load address of local variable
            // Opcode FD3D with operand 55 (big-endian): FD 3D 55
            AssertAssembly("w2 laddr b.84", 0xFD, 0x3D, 0x55);
        }

        // ═══════════════════════════════════════════════════════════════════
        // EXPRESSION EVALUATION TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Expression_Local_Plus_Constant()
        {
            // w move $5,b.20+LFU1 where LFU1=28 → b.48
            // This requires symbol table, so we test the parsing
            var parsed = ND500Parser.Parse("w move $5,b.20+28");
            Assert.That(parsed.Mnemonic, Is.EqualTo("MOVE"));
            Assert.That(parsed.Operands.Count, Is.EqualTo(2));
        }

        // ═══════════════════════════════════════════════════════════════════
        // MULTI-TOKEN MNEMONIC TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_MultiToken_If_GreaterOrEqual_Go()
        {
            // if >= go label - should normalize to if>=go
            var parsed = ND500Parser.Parse("if >= go $0x1000");
            Assert.That(parsed.Mnemonic, Is.EqualTo("IF>=GO"));
        }

        [Test]
        public void Test_MultiToken_If_NotEqual_Go()
        {
            // if >< go label - should normalize to if><go
            var parsed = ND500Parser.Parse("if >< go $0x2000");
            Assert.That(parsed.Mnemonic, Is.EqualTo("IF><GO"));
        }

        [Test]
        public void Test_MultiToken_If_K_Go()
        {
            // if k go label - should normalize to ifkgo
            var parsed = ND500Parser.Parse("if k go $0x1000");
            Assert.That(parsed.Mnemonic, Is.EqualTo("IFKGO"));
        }

        // ═══════════════════════════════════════════════════════════════════
        // ADDRESSING MODE TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_AddressingMode_ConstantShort()
        {
            // Short constant range is -32 to +31 (6-bit signed), NOT 0-63
            // $5 fits in short constant
            // Opcode: 0x000C for W1 :=
            // Operand: short constant 5 = 0x05 (embedded in address code)
            AssertAssembly("w1 := $5", 0x0C, 0x05);
        }

        [Test]
        public void Test_AddressingMode_LocalShort()
        {
            // b.20 fits in short local (0-252, step 4)
            // Opcode: 0x000C for W1 := (from add.bin: 0x0C 0x45)
            // Operand: short local b.20 = 0x45
            AssertAssembly("w1 := b.20", 0x0C, 0x45);
        }

        [Test]
        public void Test_AddressingMode_Register()
        {
            // r1 is register addressing mode
            // Opcode: 0x000C for W1 :=
            // Operand: register R1 = 0xD0
            AssertAssembly("w1 := r1", 0x0C, 0xD0);
        }

        // ═══════════════════════════════════════════════════════════════════
        // REGISTER OPERATION TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterOp_W1_Plus()
        {
            // w1 + 10 - Add to W1 register
            // Opcode: 0x54 for W1 +
            // Operand: absolute address 10 = 0xC4 + big-endian 32-bit value
            // From nd500-as: 54 C4 00 00 00 0A (big-endian)
            AssertAssembly("w1 + 10", 0x54, 0xC4, 0x00, 0x00, 0x00, 0x0A);
        }

        [Test]
        public void Test_RegisterOp_W1_Minus()
        {
            // w1 - 5 - Subtract from W1 register
            // Opcode: 0x60 for W1 -
            // Operand: absolute address 5 = 0xC4 + big-endian 32-bit value
            // From nd500-as: 60 C4 00 00 00 05 (big-endian)
            AssertAssembly("w1 - 5", 0x60, 0xC4, 0x00, 0x00, 0x00, 0x05);
        }

        // ═══════════════════════════════════════════════════════════════════
        // SHIFT OPERATIONS TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Shift_W_SHL()
        {
            // w shl b.20, 2 - Shift left (logical)
            // From nd500-as: FC AA 45 C4 00 00 00 02 (big-endian opcode 0xFCAA)
            AssertAssembly("w shl b.20, 2", 0xFC, 0xAA, 0x45, 0xC4, 0x00, 0x00, 0x00, 0x02);
        }

        [Test]
        public void Test_Shift_W_SHR()
        {
            // w shr b.24, 3 - Rotational shift (circular)
            // From nd500-as: FC B0 46 C4 00 00 00 03 (big-endian opcode 0xFCB0)
            AssertAssembly("w shr b.24, 3", 0xFC, 0xB0, 0x46, 0xC4, 0x00, 0x00, 0x00, 0x03);
        }

        [Test]
        public void Test_Shift_W_SHA()
        {
            // w sha b.28, 1 - Arithmetic shift (sign-preserving)
            // From nd500-as: FC AD 47 C4 00 00 00 01 (big-endian opcode 0xFCAD)
            AssertAssembly("w sha b.28, 1", 0xFC, 0xAD, 0x47, 0xC4, 0x00, 0x00, 0x00, 0x01);
        }

        // ═══════════════════════════════════════════════════════════════════
        // LOGICAL OPERATIONS TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Logical_W1_AND()
        {
            // w1 and 255 - Logical AND
            // From nd500-as: E4 C4 00 00 00 FF (big-endian)
            AssertAssembly("w1 and 255", 0xE4, 0xC4, 0x00, 0x00, 0x00, 0xFF);
        }

        [Test]
        public void Test_Logical_W2_XOR()
        {
            // w2 xor 170 - Logical XOR
            // From nd500-as: A5 C4 00 00 00 AA (big-endian)
            AssertAssembly("w2 xor 170", 0xA5, 0xC4, 0x00, 0x00, 0x00, 0xAA);
        }

        [Test]
        public void Test_Logical_W1_AND_LocalShort()
        {
            // w1 and b.20 - Logical AND with local addressing
            // Test variant selection for AND with different addressing mode
            AssertAssembly("w1 and b.20", 0xE4, 0x45);
        }

        // ═══════════════════════════════════════════════════════════════════
        // BIT OPERATIONS TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Bit_W1_GETBI()
        {
            // w1 getbi b.20, 5 - Get bit indexed
            // Opcode FDD0 with operands (big-endian): FD D0 45 C4 00 00 00 05
            AssertAssembly("w1 getbi b.20, 5", 0xFD, 0xD0, 0x45, 0xC4, 0x00, 0x00, 0x00, 0x05);
        }

        [Test]
        public void Test_Bit_W2_PUTBI()
        {
            // w2 putbi b.24, 3 - Put bit indexed
            // Opcode FDDD with operands (big-endian): FD DD 46 C4 00 00 00 03
            AssertAssembly("w2 putbi b.24, 3", 0xFD, 0xDD, 0x46, 0xC4, 0x00, 0x00, 0x00, 0x03);
        }

        [Test]
        public void Test_Bit_W1_GETBF()
        {
            // w1 getbf b.40, 4, 8 - Get bit field
            // Opcode FDE8 with operands (big-endian): FD E8 4A C4 00 00 00 04 C4 00 00 00 08
            AssertAssembly("w1 getbf b.40, 4, 8", 0xFD, 0xE8, 0x4A, 0xC4, 0x00, 0x00, 0x00, 0x04, 0xC4, 0x00, 0x00, 0x00, 0x08);
        }

        [Test]
        public void Test_Bit_W2_PUTBF()
        {
            // w2 putbf b.50, 2, 12 - Put bit field
            // Opcode FDF5 with operands (big-endian): FD F5 C1 32 C4 00 00 00 02 C4 00 00 00 0C
            AssertAssembly("w2 putbf b.50, 2, 12", 0xFD, 0xF5, 0xC1, 0x32, 0xC4, 0x00, 0x00, 0x00, 0x02, 0xC4, 0x00, 0x00, 0x00, 0x0C);
        }

        // ═══════════════════════════════════════════════════════════════════
        // ARITHMETIC OPERATIONS TESTS (MULTIPLY/DIVIDE)
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Arithmetic_W1_Multiply()
        {
            // w1 * b.20 - Multiply
            // From nd500-as: 6C 45
            AssertAssembly("w1 * b.20", 0x6C, 0x45);
        }

        [Test]
        public void Test_Arithmetic_W2_Divide()
        {
            // w2 / b.30 - Divide
            // From nd500-as: 79 C1 1E
            AssertAssembly("w2 / b.30", 0x79, 0xC1, 0x1E);
        }

        // ═══════════════════════════════════════════════════════════════════
        // UNARY OPERATIONS TESTS (NO OPERANDS)
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Unary_W1_INV()
        {
            // w1 inv - Invert (one's complement)
            // From nd500-as: 98
            AssertAssembly("w1 inv", 0x98);
        }

        [Test]
        public void Test_Unary_W1_INVC()
        {
            // w1 invc - Invert complement (two's complement)
            // Opcode 0xFF10 (big-endian): FF 10
            AssertAssembly("w1 invc", 0xFF, 0x10);
        }

        [Test]
        public void Test_Unary_W1_CLR()
        {
            // w1 clr - Clear register
            // From nd500-as: 84
            AssertAssembly("w1 clr", 0x84);
        }

        // ═══════════════════════════════════════════════════════════════════
        // CONTROL FLOW INSTRUCTIONS TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_ControlFlow_RET()
        {
            // ret - Return from subroutine (no operands)
            // From nd500-as: 80
            AssertAssembly("ret", 0x80);
        }

        [Test]
        public void Test_ControlFlow_W_STZ()
        {
            // w stz b.16 - Store zero to word memory location
            // From nd500-as: 4A 44
            AssertAssembly("w stz b.16", 0x4A, 0x44);
        }

        // ═══════════════════════════════════════════════════════════════════
        // STRING INSTRUCTION TESTS
        // ═══════════════════════════════════════════════════════════════════
        // Note: In ND-500 assembler syntax:
        //   - $value = CONSTANT (immediate value)
        //   - 0xNNNN = ABSOLUTE (address)
        //   - b.NN = LOCAL (stack offset)
        // For STRING instructions, operands are typically descriptor ADDRESSES.

        [Test]
        public void Test_String_BY1_SFILL_Absolute()
        {
            // BY1 SFILL 0x2000 - Fill string at descriptor address 0x2000 with BY1 value
            // SFILL has R_N flag: register 1 = variant 1
            // OpcodeTable: variant 1 = 0xFD80
            // Operand: 0x2000 = ABSOLUTE 0xC4 00 00 20 00
            AssertAssembly("BY1 SFILL 0x2000", 0xFD, 0x80, 0xC4, 0x00, 0x00, 0x20, 0x00);
        }

        [Test]
        public void Test_String_W1_SFILL_Local()
        {
            // W1 SFILL b.100 - Fill string at local address with W1 value
            // SFILL with R_N: W type + register 1 = variant 3
            // OpcodeTable: variant 3 = 0xFD88
            // Operand: b.100 with W type = 100/4 = 25, LOCAL_SHORT = 0x40+25 = 0x59
            AssertAssembly("W1 SFILL b.100", 0xFD, 0x88, 0x59);
        }

        [Test]
        public void Test_String_BY_SMOVE_TwoOperands()
        {
            // BY SMOVE 0x2000, 0x2008 - Move string from descriptor at 0x2000 to 0x2008
            // SMOVE: BY type = variant 1
            // OpcodeTable: variant 1 = 0xFD67
            // Operands: 0x2000 and 0x2008 = ABSOLUTE addresses
            AssertAssembly("BY SMOVE 0x2000, 0x2008",
                0xFD, 0x67,
                0xC4, 0x00, 0x00, 0x20, 0x00,
                0xC4, 0x00, 0x00, 0x20, 0x08);
        }

        [Test]
        public void Test_String_W_SMOVE_LocalAddresses()
        {
            // W SMOVE b.20, b.40 - Move string between local addresses
            // SMOVE: W type = variant 3
            // OpcodeTable: variant 3 = 0xFD69
            // Operands: b.20 = 20/4 = 5 = 0x45, b.40 = 40/4 = 10 = 0x4A (LOCAL_SHORT)
            AssertAssembly("W SMOVE b.20, b.40", 0xFD, 0x69, 0x45, 0x4A);
        }

        [Test]
        public void Test_String_BY_SCOMP_TwoOperands()
        {
            // BY SCOMP 0x3000, 0x4000 - Compare two strings
            // SCOMP: BY type only, variant 0
            // OpcodeTable: variant 0 = 0xFDAC
            // Operands: 0x3000 and 0x4000 = ABSOLUTE addresses
            AssertAssembly("BY SCOMP 0x3000, 0x4000",
                0xFD, 0xAC,
                0xC4, 0x00, 0x00, 0x30, 0x00,
                0xC4, 0x00, 0x00, 0x40, 0x00);
        }

        // ═══════════════════════════════════════════════════════════════════
        // ERROR CONDITION TESTS
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Test_Error_EmptyString()
        {
            AssertAssemblyFails("", "empty");
        }

        [Test]
        public void Test_Error_InvalidMnemonic()
        {
            AssertAssemblyFails("INVALIDOPCODE $42", "Instruction not found");
        }
    }
}
