//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500.Assembler.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Validation tests for known emulator bugs.
    /// These tests define EXPECTED CORRECT BEHAVIOR.
    /// They will FAIL with buggy emulator and PASS after fixes are applied.
    ///
    /// Known Issues Tested:
    /// 1. SUB negative result truncation - returns 0x000000CE instead of 0xFFFFFFCE
    /// 2. ABS instruction broken - PC jumps 5 bytes, result always 0
    /// 3. SHL instruction - value doesn't change (register not modified)
    /// 4. SHR/SHA instructions - error status 0x04000100, non-functional
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("BugValidation")]
    public class TestND500_InstructionBugValidation : ND500InstructionTestBase
    {
        #region SUB Negative Result Tests

        [Test]
        [Description("SUB negative result should return full 32-bit two's complement")]
        public void SUB_NegativeResult_ShouldReturnFullTwosComplement()
        {
            // 100 - 150 = -50 = 0xFFFFFFCE (full 32-bit two's complement)
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            // Assemble: w1 - $150
            var result = ND500Assembler.AssembleSingleStatement("w1 - $150");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFCE),
                $"SUB should produce full 32-bit two's complement. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.S, Is.True, "SIGN flag should be set for negative result");
        }

        [Test]
        [Description("SUB to zero should work correctly")]
        public void SUB_ToZero_ShouldWork()
        {
            // 100 - 100 = 0
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("w1 - $100");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0),
                $"SUB(100, 100) should be 0. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.Z, Is.True, "ZERO flag should be set");
        }

        #endregion

        #region ABS Instruction Tests

        [Test]
        [Description("ABS should advance PC by 2 bytes")]
        public void ABS_ShouldAdvancePC_By2Bytes()
        {
            // W1 ABS is a 2-byte instruction
            // BUG: Emulator advances PC by 5 bytes
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            // Assemble: W1 ABS
            var result = ND500Assembler.AssembleSingleStatement("W1 ABS");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            Assert.That(result.Bytes.Length, Is.EqualTo(2), "ABS should be 2 bytes");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 2),
                $"PC should advance by 2 bytes. Got PC=0x{regs.PC:X8}");
        }

        [Test]
        [Description("ABS of negative should return positive")]
        public void ABS_NegativeValue_ShouldReturnPositive()
        {
            // |(-100)| = 100
            // BUG: Emulator returns 0
            regs.I1 = 0xFFFFFF9C; // -100
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W1 ABS");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(100u),
                $"ABS(-100) should be 100. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("ABS of positive should remain unchanged")]
        public void ABS_PositiveValue_ShouldRemainUnchanged()
        {
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W1 ABS");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(100u),
                $"ABS(100) should be 100. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("ABS of zero should remain zero")]
        public void ABS_Zero_ShouldRemainZero()
        {
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W1 ABS");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0u),
                $"ABS(0) should be 0. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.Z, Is.True, "ZERO flag should be set");
        }

        #endregion

        #region SHL Instruction Tests

        [Test]
        [Description("SHL should modify destination register")]
        public void SHL_ShouldModifyDestinationRegister()
        {
            // 1 << 4 = 16
            regs.I1 = 1;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHL i1, $4");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(16u),
                $"SHL(1, 4) should be 16. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("SHL by 1 should double the value")]
        public void SHL_ByOne_ShouldDoubleValue()
        {
            regs.I1 = 0x40000000;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHL i1, $1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x80000000),
                $"SHL(0x40000000, 1) should be 0x80000000. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.S, Is.True, "SIGN flag should be set");
        }

        [Test]
        [Description("SHL by 0 should not change value")]
        public void SHL_ByZero_ShouldNotChange()
        {
            regs.I1 = 0x12345678;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHL i1, $0");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x12345678),
                $"SHL(x, 0) should not change value. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("SHL of zero should remain zero")]
        public void SHL_Zero_ShouldRemainZero()
        {
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHL i1, $8");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0u),
                $"SHL(0, 8) should be 0. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.Z, Is.True, "ZERO flag should be set");
        }

        #endregion

        #region SHR Instruction Tests

        [Test]
        [Description("SHR should not raise error status")]
        public void SHR_ShouldNotRaiseErrorStatus()
        {
            // BUG: Emulator returns error status 0x04000100
            regs.I1 = 16;
            regs.PC = TEST_CODE_ADDRESS;
            regs.ST.Clear();

            var result = ND500Assembler.AssembleSingleStatement("W SHR i1, $2");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            // SHR is rotation, so bits should wrap around
            Assert.That(regs.ST.IX, Is.False, "IX (Illegal Index) trap should NOT be raised");
            Assert.That(regs.I1, Is.Not.EqualTo(16u), "Value should change after shift");
        }

        [Test]
        [Description("SHR with a POSITIVE count rotates LEFT (manual + microcode SHR_PSC)")]
        public void SHR_ShouldRotateBits()
        {
            // SHR is a rotational (circular) shift - bits wrap around, nothing is lost.
            //
            // DIRECTION CORRECTED 2026-07-30. This test used to expect a rotate RIGHT for a
            // positive count (4 -> 1). Both the ND-500 Reference Manual ch. 10.26 ("positive
            // shiftcount implies left shift, negative right") and the microcode (SHR_PSC,
            // Q,Q*ROT @003334) say a POSITIVE count rotates LEFT. Shr.cs was already fixed to
            // follow them; only this expectation and the doc comment above the implementation
            // still carried the old reversed behaviour, and the implementation's claim of
            // "empirically verified" was circular - the empirical evidence WAS this test.
            //
            // 0x00000004 (bit 2 set) rotated LEFT by 2 -> bit 4 set = 0x00000010.
            regs.I1 = 0x00000004;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHR i1, $2");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x00000010u),
                $"SHR(4, +2) rotates LEFT -> 0x00000010. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("SHR simple rotation")]
        public void SHR_SimpleRotation()
        {
            // A POSITIVE count rotates LEFT (manual ch. 10.26 + microcode SHR_PSC) - see the
            // direction note in SHR_ShouldRotateBits. 0x80000001 rotated LEFT by 1: bit 31
            // wraps to bit 0, bit 0 moves to bit 1 -> 0x00000003.
            regs.I1 = 0x80000001;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHR i1, $1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x00000003),
                $"SHR(0x80000001, +1) rotates LEFT -> 0x00000003. Got 0x{regs.I1:X8}");
        }

        #endregion

        #region SHA Instruction Tests

        [Test]
        [Description("SHA should not raise error status")]
        public void SHA_ShouldNotRaiseErrorStatus()
        {
            // BUG: Emulator returns error status 0x04000100
            regs.I1 = 16;
            regs.PC = TEST_CODE_ADDRESS;
            regs.ST.Clear();

            var result = ND500Assembler.AssembleSingleStatement("W SHA i1, $1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.ST.IX, Is.False, "IX (Illegal Index) trap should NOT be raised");
        }

        [Test]
        [Description("SHA left should work like SHL for positive values")]
        public void SHA_LeftShift_PositiveValue()
        {
            // SHA left: same as SHL for positive count
            regs.I1 = 4;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHA i1, $2");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(16u),
                $"SHA(4, 2) should be 16. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("SHA should preserve sign on right shift")]
        public void SHA_RightShift_ShouldPreserveSign()
        {
            // Arithmetic right shift preserves sign bit
            // 0xFFFFFF00 (-256) >> 1 = 0xFFFFFF80 (-128)
            // Sign bit stays set, value halves
            regs.I1 = 0xFFFFFF00; // -256
            regs.PC = TEST_CODE_ADDRESS;

            // Negative count means right shift
            var result = ND500Assembler.AssembleSingleStatement("W SHA i1, $-1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFF80),
                $"SHA(0xFFFFFF00, -1) should be 0xFFFFFF80. Got 0x{regs.I1:X8}");
            Assert.That(regs.ST.S, Is.True, "SIGN flag should remain set");
        }

        [Test]
        [Description("SHA by 0 should not change value")]
        public void SHA_ByZero_ShouldNotChange()
        {
            regs.I1 = 0x12345678;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("W SHA i1, $0");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x12345678),
                $"SHA(x, 0) should not change value. Got 0x{regs.I1:X8}");
        }

        #endregion

        #region INVC Instruction Tests (EMU-007)

        [Test]
        [Description("INVC should invert value and add carry (EMU-007)")]
        public void INVC_ShouldInvertValueAndAddCarry()
        {
            // INVC = ~value + carry (one's complement + carry = two's complement if carry=1)
            // Without carry: ~100 = 0xFFFFFF9B
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;
            regs.ST.C = false; // No carry

            var result = ND500Assembler.AssembleSingleStatement("W1 INVC");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFF9B),
                $"INVC(100) without carry should be 0xFFFFFF9B (~100). Got 0x{regs.I1:X8}");
            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 2),
                $"PC should advance by 2 bytes. Got PC=0x{regs.PC:X8}");
        }

        [Test]
        [Description("INVC with carry should produce two's complement (EMU-007)")]
        public void INVC_WithCarry_ShouldProduceTwosComplement()
        {
            // INVC = ~value + carry = two's complement when carry=1
            // ~100 + 1 = 0xFFFFFF9C = -100
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;
            regs.ST.C = true; // With carry

            var result = ND500Assembler.AssembleSingleStatement("W1 INVC");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFF9C),
                $"INVC(100) with carry should be 0xFFFFFF9C (-100). Got 0x{regs.I1:X8}");
        }

        #endregion

        #region Multi-byte Constant Tests for Logical Ops (EMU-008)

        [Test]
        [Description("AND with constant 255 should work correctly (EMU-008)")]
        public void AND_WithConstant255_ShouldWork()
        {
            regs.I1 = 0x12345678;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("w1 and $255");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x78u),
                $"AND(0x12345678, 255) should be 0x78. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("OR with constant 255 should work correctly (EMU-008)")]
        public void OR_WithConstant255_ShouldWork()
        {
            regs.I1 = 0x12345600;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("w1 or $255");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x123456FFu),
                $"OR(0x12345600, 255) should be 0x123456FF. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("XOR with constant 255 should work correctly (EMU-008)")]
        public void XOR_WithConstant255_ShouldWork()
        {
            regs.I1 = 0x123456AA;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("w1 xor $255");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x12345655u),
                $"XOR(0x123456AA, 255) should be 0x12345655. Got 0x{regs.I1:X8}");
        }

        #endregion

        #region Large Constant Encoding Tests (ASM-001, ASM-002)

        [Test]
        [Description("Assembler should encode constant 0xFFFFFFFF correctly (ASM-001)")]
        public void ASSIGN_LargeConstant_ShouldEncodeFullValue()
        {
            // w1 := $4294967295 (0xFFFFFFFF = -1 signed)
            // The assembler can optimize this to 1-byte encoding (0xFF) since
            // the CPU sign-extends it back to 0xFFFFFFFF. This is valid optimization.
            var result = ND500Assembler.AssembleSingleStatement("w1 := $4294967295");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Verify execution produces correct result (the real test of correctness)
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFF),
                $"ASSIGN should set I1 to 0xFFFFFFFF. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("Assembler should encode constant 0x10000 correctly (ASM-001)")]
        public void ASSIGN_MediumConstant_ShouldEncodeFullValue()
        {
            // w1 := $65536 (0x10000) should encode correctly
            var result = ND500Assembler.AssembleSingleStatement("w1 := $65536");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x10000u),
                $"ASSIGN should set I1 to 0x10000. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("AND with large constant should work (ASM-002)")]
        public void AND_WithLargeConstant_ShouldWork()
        {
            // w1 and $65535 (0xFFFF)
            regs.I1 = 0x12345678;
            regs.PC = TEST_CODE_ADDRESS;

            var result = ND500Assembler.AssembleSingleStatement("w1 and $65535");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0x5678u),
                $"AND(0x12345678, 0xFFFF) should be 0x5678. Got 0x{regs.I1:X8}");
        }

        #endregion

        #region Syntax Analysis Tests (SYN-001, SYN-002)

        [Test]
        [Description("TEST instruction correct syntax: W TEST <operand> (SYN-001)")]
        public void TEST_CorrectSyntax_ShouldAssemble()
        {
            // Correct syntax: W TEST I1 (not W1 TEST)
            var result = ND500Assembler.AssembleSingleStatement("W TEST I1");
            Assert.That(result.Success, Is.True,
                $"'W TEST I1' should assemble. Error: {(result.Errors.Count > 0 ? result.Errors[0].Message : "unknown")}");

            // Now test execution
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);
            ExecuteInstruction();

            Assert.That(regs.ST.Z, Is.True, "ZERO flag should be set when testing zero value");
        }

        [Test]
        [Description("TEST instruction wrong syntax analysis (SYN-001)")]
        public void TEST_WrongSyntax_Analysis()
        {
            // This was the attempted syntax that failed
            var result = ND500Assembler.AssembleSingleStatement("W1 TEST");
            // Document what error we get
            if (!result.Success && result.Errors.Count > 0)
            {
                TestContext.WriteLine($"'W1 TEST' error: {result.Errors[0].Message}");
            }
            // The correct syntax requires an operand
            Assert.That(result.Success, Is.False, "'W1 TEST' without operand should fail");
        }

        [Test]
        [Description("IFSTGO instruction correct syntax: IFSTGO <bit>, <displacement> (SYN-002)")]
        public void IFSTGO_CorrectSyntax_ShouldAssemble()
        {
            // Correct syntax: IFSTGO requires TWO operands
            // First operand: bit number (0-29)
            // Second operand: displacement
            var result = ND500Assembler.AssembleSingleStatement("IFSTGO $5, $10");

            if (!result.Success && result.Errors.Count > 0)
            {
                TestContext.WriteLine($"IFSTGO syntax test - Error: {result.Errors[0].Message}");
            }

            // Document the result for analysis
            TestContext.WriteLine($"IFSTGO $5, $10 => Success: {result.Success}, Bytes: {(result.Success ? result.Bytes.Length.ToString() : "N/A")}");
        }

        [Test]
        [Description("IFSTGO instruction wrong syntax analysis (SYN-002)")]
        public void IFSTGO_WrongSyntax_Analysis()
        {
            // This was the attempted syntax that failed
            var result = ND500Assembler.AssembleSingleStatement("ifstgo $4");

            // Document what error we get
            if (!result.Success && result.Errors.Count > 0)
            {
                TestContext.WriteLine($"'ifstgo $4' error: {result.Errors[0].Message}");
            }

            // Should fail because it expects 2 operands
            Assert.That(result.Success, Is.False, "'ifstgo $4' with only 1 operand should fail");
        }

        #endregion
    }
}
