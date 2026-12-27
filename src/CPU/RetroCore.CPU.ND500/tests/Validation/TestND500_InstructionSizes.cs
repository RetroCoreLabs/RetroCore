//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.ND500.Assembler;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Diagnostic tests to verify instruction sizes
    /// Used to fix PC advancement expectations in generators
    /// </summary>
    [TestFixture]
    public class TestND500_InstructionSizes
    {
        [Test]
        public void CheckInstructionSizes()
        {
            string[] testCases = new string[]
            {
                // Simple arithmetic
                "w1 + $50",      // Small constant
                "w1 + $100",     // Larger constant
                "w1 + $10000",   // Large constant
                "w1 - $30",
                "w1 - $100",
                "w1 - $150",
                "w1 * $10",
                "w1 * $100",
                "w1 / $5",

                // Unary ops
                "W1 NEG",
                "W1 ABS",
                "W1 INV",
                "W1 TEST",

                // Incr/Decr
                "W INCR I1",
                "W DECR I1",

                // Compare
                "W1 COMP $64",
                "W1 COMP $100",

                // Logical with constants
                "w1 and $255",
                "w1 and $65535",
                "w1 and $4294967295",
                "w1 or $0",
                "w1 or $4294967295",
                "w1 xor $0",
                "w1 xor $4294967295",

                // Assignment
                "w1 := $1234",
                "w1 := $0",

                // Shift operations
                "W SHL I1, $1",
                "W SHL I1, $4",
                "W SHR I1, $1",
                "W SHA I1, $1",
                "W1 SHL $1",
                "W1 SHR $2",
            };

            Console.WriteLine("Instruction Size Analysis");
            Console.WriteLine("=========================\n");

            for (int i = 0; i < testCases.Length; i++)
            {
                string asm = testCases[i];
                try
                {
                    var result = ND500Assembler.AssembleSingleStatement(asm);
                    if (result.Success)
                    {
                        string bytesHex = "";
                        for (int j = 0; j < result.Bytes.Length; j++)
                        {
                            bytesHex += $"{result.Bytes[j]:X2} ";
                        }
                        Console.WriteLine($"{asm,-30} => {result.Bytes.Length} bytes: {bytesHex}");
                    }
                    else
                    {
                        Console.WriteLine($"{asm,-30} => FAILED: {string.Join("; ", result.Errors)}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{asm,-30} => ERROR: {ex.Message}");
                }
            }
        }

        [Test]
        public void CheckBranchInstructions()
        {
            string[] testCases = new string[]
            {
                // Unconditional branch
                "go $4",
                "go $16",
                "go $100",
                "GO $4",
                "jumpg $4",

                // Conditional branches
                "if=go $4",
                "if><go $4",
                "if>go $4",
                "if<go $4",
                "if>=go $4",
                "if<=go $4",

                // Unsigned conditional branches
                "if>>go $4",
                "if>>=go $4",
                "if<<go $4",
                "if<<=go $4",

                // Key branches
                "ifkgo $4",
                "if-kgo $4",

                // Status branches
                "ifstgo $4",
            };

            Console.WriteLine("Branch Instruction Analysis");
            Console.WriteLine("===========================\n");

            // Add INV/INVC tests
            string[] invTests = { "W1 INV", "W1 INVC", "W2 INV", "W2 INVC" };
            Console.WriteLine("\nINV/INVC Instruction Sizes:");
            for (int k = 0; k < invTests.Length; k++)
            {
                string invAsm = invTests[k];
                try
                {
                    var invResult = ND500Assembler.AssembleSingleStatement(invAsm);
                    if (invResult.Success)
                    {
                        string invBytesHex = "";
                        for (int j = 0; j < invResult.Bytes.Length; j++)
                        {
                            invBytesHex += $"{invResult.Bytes[j]:X2} ";
                        }
                        Console.WriteLine($"{invAsm,-20} => {invResult.Bytes.Length} bytes: {invBytesHex}");
                    }
                    else
                    {
                        Console.WriteLine($"{invAsm,-20} => FAILED: {string.Join("; ", invResult.Errors)}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{invAsm,-20} => ERROR: {ex.Message}");
                }
            }

            for (int i = 0; i < testCases.Length; i++)
            {
                string asm = testCases[i];
                try
                {
                    var result = ND500Assembler.AssembleSingleStatement(asm);
                    if (result.Success)
                    {
                        string bytesHex = "";
                        for (int j = 0; j < result.Bytes.Length; j++)
                        {
                            bytesHex += $"{result.Bytes[j]:X2} ";
                        }
                        Console.WriteLine($"{asm,-20} => {result.Bytes.Length} bytes: {bytesHex}");
                    }
                    else
                    {
                        Console.WriteLine($"{asm,-20} => FAILED: {string.Join("; ", result.Errors)}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{asm,-20} => ERROR: {ex.Message}");
                }
            }
        }

        [Test]
        public void CheckConstantEncodings()
        {
            Console.WriteLine("\nConstant Encoding Analysis");
            Console.WriteLine("==========================\n");

            // Test different constant sizes to understand encoding
            uint[] constants = { 0, 1, 127, 128, 255, 256, 1000, 65535, 65536, 100000, 0xFFFFFFFF };

            for (int i = 0; i < constants.Length; i++)
            {
                uint val = constants[i];
                string asm = $"w1 + ${val}";
                try
                {
                    var result = ND500Assembler.AssembleSingleStatement(asm);
                    if (result.Success)
                    {
                        string bytesHex = "";
                        for (int j = 0; j < result.Bytes.Length; j++)
                        {
                            bytesHex += $"{result.Bytes[j]:X2} ";
                        }
                        Console.WriteLine($"w1 + ${val,-12} => {result.Bytes.Length} bytes: {bytesHex}");
                    }
                    else
                    {
                        Console.WriteLine($"w1 + ${val,-12} => FAILED");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"w1 + ${val,-12} => ERROR: {ex.Message}");
                }
            }
        }
    }
}
