//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Assembler;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Tests for ND-500 short constant sign extension.
    /// Per ND-500 Reference Manual Section 3656:
    /// "These are solved by sign extension or data conversion if possible, done automatically by hardware."
    ///
    /// Short constants use 6-bit signed encoding:
    /// - 0x00-0x1F = values 0 to +31
    /// - 0x20-0x3F = values -32 to -1
    /// CPU must sign-extend these to full 32-bit values.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("SignExtension")]
    public class TestND500_SignExtension : ND500InstructionTestBase
    {
        #region Short Constant Sign Extension Tests (CPU)

        [Test]
        [Description("Short constant 0x3F should sign-extend to -1 (0xFFFFFFFF)")]
        public void ShortConstant_0x3F_ShouldSignExtendToMinusOne()
        {
            // Manually write instruction bytes: w1 + $-1 using short constant
            // w1 + operand = 0x54 (ADD W) followed by address code
            // 0x3F = short constant representing -1 (6-bit signed)
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;

            // Instruction: w1 + (short constant -1)
            // Bytes: 0x54 (ADD W1) + 0x3F (short constant -1)
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, 0x3F });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFF),
                $"0 + (-1) should be 0xFFFFFFFF. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("Short constant 0x20 should sign-extend to -32 (0xFFFFFFE0)")]
        public void ShortConstant_0x20_ShouldSignExtendToMinus32()
        {
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            // Instruction: w1 + (short constant -32)
            // Bytes: 0x54 (ADD W1) + 0x20 (short constant -32)
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, 0x20 });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(68u), // 100 + (-32) = 68
                $"100 + (-32) should be 68. Got {regs.I1}");
        }

        [Test]
        [Description("Short constant 0x1F should remain +31")]
        public void ShortConstant_0x1F_ShouldRemainPositive31()
        {
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;

            // Instruction: w1 + (short constant +31)
            // Bytes: 0x54 (ADD W1) + 0x1F (short constant +31)
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, 0x1F });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(31u),
                $"0 + 31 should be 31. Got {regs.I1}");
        }

        [Test]
        [Description("Short constant 0x00 should remain 0")]
        public void ShortConstant_0x00_ShouldRemainZero()
        {
            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;

            // Instruction: w1 + (short constant 0)
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, 0x00 });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(100u),
                $"100 + 0 should be 100. Got {regs.I1}");
        }

        #endregion

        #region Boundary Value Tests (CPU)

        [TestCase(0x00, 0u, Description = "Zero: address code 0x00")]
        [TestCase(0x1F, 31u, Description = "Max positive short: +31")]
        [TestCase(0x20, 0xFFFFFFE0, Description = "Min negative short: -32")]
        [TestCase(0x3F, 0xFFFFFFFF, Description = "Negative one: -1")]
        public void ShortConstant_BoundaryValues_AddToZero(byte addressCode, uint expectedResult)
        {
            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;

            // w1 + short_constant (add to zero reveals the constant value)
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, addressCode });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(expectedResult),
                $"Short constant 0x{addressCode:X2} should produce 0x{expectedResult:X8}");
        }

        [Test]
        [Description("Short constant 0x21 should sign-extend to -31 (0xFFFFFFE1)")]
        public void ShortConstant_0x21_ShouldSignExtendToMinus31()
        {
            regs.I1 = 50;
            regs.PC = TEST_CODE_ADDRESS;

            // 0x21 in 6-bit signed = -31
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x54, 0x21 });

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(19u), // 50 + (-31) = 19
                $"50 + (-31) should be 19. Got {regs.I1}");
        }

        #endregion

        #region Compact Encoding Tests (Assembler)

        [Test]
        [Description("Assembler should encode $-1 using short constant (0x3F)")]
        public void Assembler_MinusOne_ShouldUseShortConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Expected: opcode (0x54) + short constant (-1 = 0x3F)
            Assert.That(result.Bytes.Length, Is.EqualTo(2),
                $"w1 + $-1 should use 2 bytes (short constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0x3F),
                $"Short constant for -1 should be 0x3F. Got 0x{result.Bytes[1]:X2}");
        }

        [Test]
        [Description("Assembler should encode $31 using short constant (0x1F)")]
        public void Assembler_31_ShouldUseShortConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $31");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            Assert.That(result.Bytes.Length, Is.EqualTo(2),
                $"w1 + $31 should use 2 bytes (short constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0x1F),
                $"Short constant for +31 should be 0x1F. Got 0x{result.Bytes[1]:X2}");
        }

        [Test]
        [Description("Assembler should encode $-32 using short constant (0x20)")]
        public void Assembler_Minus32_ShouldUseShortConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-32");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            Assert.That(result.Bytes.Length, Is.EqualTo(2),
                $"w1 + $-32 should use 2 bytes (short constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0x20),
                $"Short constant for -32 should be 0x20. Got 0x{result.Bytes[1]:X2}");
        }

        [Test]
        [Description("Assembler should encode $32 using byte constant (exceeds +31)")]
        public void Assembler_32_ShouldUseByteConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $32");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Expected: opcode (0x54) + 0xCD + 0x20
            Assert.That(result.Bytes.Length, Is.EqualTo(3),
                $"w1 + $32 should use 3 bytes (byte constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCD),
                $"Should use byte constant prefix 0xCD. Got 0x{result.Bytes[1]:X2}");
            Assert.That(result.Bytes[2], Is.EqualTo(0x20),
                $"Byte value for 32 should be 0x20. Got 0x{result.Bytes[2]:X2}");
        }

        [Test]
        [Description("Assembler should encode $-33 using byte constant (exceeds -32)")]
        public void Assembler_Minus33_ShouldUseByteConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-33");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Expected: opcode + 0xCD + 0xDF (-33 as signed byte)
            Assert.That(result.Bytes.Length, Is.EqualTo(3),
                $"w1 + $-33 should use 3 bytes (byte constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCD),
                $"Should use byte constant prefix 0xCD. Got 0x{result.Bytes[1]:X2}");
            Assert.That(result.Bytes[2], Is.EqualTo(0xDF), // -33 & 0xFF = 0xDF
                $"Byte value for -33 should be 0xDF. Got 0x{result.Bytes[2]:X2}");
        }

        [Test]
        [Description("Assembler should encode $127 using byte constant")]
        public void Assembler_127_ShouldUseByteConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $127");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            Assert.That(result.Bytes.Length, Is.EqualTo(3),
                $"w1 + $127 should use 3 bytes (byte constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCD),
                $"Should use byte constant prefix 0xCD. Got 0x{result.Bytes[1]:X2}");
            Assert.That(result.Bytes[2], Is.EqualTo(0x7F),
                $"Byte value for 127 should be 0x7F. Got 0x{result.Bytes[2]:X2}");
        }

        [Test]
        [Description("Assembler should encode $128 using halfword constant")]
        public void Assembler_128_ShouldUseHalfwordConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $128");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // Expected: opcode + 0xCE + 0x00 + 0x80
            Assert.That(result.Bytes.Length, Is.EqualTo(4),
                $"w1 + $128 should use 4 bytes (halfword constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCE),
                $"Should use halfword constant prefix 0xCE. Got 0x{result.Bytes[1]:X2}");
        }

        [Test]
        [Description("Assembler should encode $-128 using byte constant")]
        public void Assembler_Minus128_ShouldUseByteConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-128");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // -128 fits in signed byte, so should use byte constant
            Assert.That(result.Bytes.Length, Is.EqualTo(3),
                $"w1 + $-128 should use 3 bytes (byte constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCD),
                $"Should use byte constant prefix 0xCD. Got 0x{result.Bytes[1]:X2}");
            Assert.That(result.Bytes[2], Is.EqualTo(0x80),
                $"Byte value for -128 should be 0x80. Got 0x{result.Bytes[2]:X2}");
        }

        [Test]
        [Description("Assembler should encode $-129 using halfword constant")]
        public void Assembler_Minus129_ShouldUseHalfwordConstant()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-129");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // -129 doesn't fit in signed byte, needs halfword
            Assert.That(result.Bytes.Length, Is.EqualTo(4),
                $"w1 + $-129 should use 4 bytes (halfword constant). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0xCE),
                $"Should use halfword constant prefix 0xCE. Got 0x{result.Bytes[1]:X2}");
        }

        #endregion

        #region Cross-Validation Tests (Assembler + CPU Integration)

        [Test]
        [Description("Assembling and executing w1 + $-1 should yield 0xFFFFFFFF")]
        public void Integration_AddMinusOne_ShouldProduceCorrectResult()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-1");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            regs.I1 = 0;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFF),
                $"0 + (-1) should be 0xFFFFFFFF. Got 0x{regs.I1:X8}. Bytes: {FormatBytes(result.Bytes)}");
        }

        [Test]
        [Description("Assembling and executing w1 + $-32 should work correctly")]
        public void Integration_AddMinus32_ShouldProduceCorrectResult()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $-32");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            regs.I1 = 100;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(68u),
                $"100 + (-32) should be 68. Got {regs.I1}. Bytes: {FormatBytes(result.Bytes)}");
        }

        [Test]
        [Description("$4294967295 (0xFFFFFFFF) should be encoded compactly as -1")]
        public void Integration_LargeUnsigned_ShouldEncodeAsNegativeOne()
        {
            var result = ND500Assembler.AssembleSingleStatement("w1 + $4294967295");
            Assert.That(result.Success, Is.True, result.Errors.Count > 0 ? result.Errors[0].Message : "");

            // 0xFFFFFFFF as signed = -1, which fits in short constant
            Assert.That(result.Bytes.Length, Is.EqualTo(2),
                $"w1 + $4294967295 should use compact encoding (2 bytes). Got {result.Bytes.Length} bytes: {FormatBytes(result.Bytes)}");
            Assert.That(result.Bytes[1], Is.EqualTo(0x3F),
                $"Should encode as short constant -1 (0x3F). Got 0x{result.Bytes[1]:X2}");

            // Execute and verify correct value
            regs.I1 = 1;
            regs.PC = TEST_CODE_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, result.Bytes);

            ExecuteInstruction();

            Assert.That(regs.I1, Is.EqualTo(0u), // 1 + 0xFFFFFFFF wraps to 0
                $"1 + 0xFFFFFFFF should wrap to 0. Got 0x{regs.I1:X8}");
        }

        #endregion

        #region Helper Methods

        private static string FormatBytes(byte[] bytes)
        {
            string[] hexBytes = new string[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                hexBytes[i] = bytes[i].ToString("X2");
            }
            return string.Join(" ", hexBytes);
        }

        #endregion
    }
}
