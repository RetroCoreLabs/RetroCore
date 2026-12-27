//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Test generator for DIVISION instruction JSON test suites
    /// Generates tests for DIVIDE (/) and UDIV
    ///
    /// CRITICAL: Tests MUST include TRAP conditions:
    /// - DZ (Divide by Zero): divisor == 0
    /// - O (Integer Overflow): MIN_VALUE / -1
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O, DZ)
    /// - TRAP CONDITIONS
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Arithmetic")]
    [Category("Division")]
    public class TestND500_GenerateDivisionTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate DIVIDE (/) tests
        /// Format: tn / operand  (Rn / operand -> Rn)
        /// Tests: normal division, TRAP: divide by zero, TRAP: overflow
        /// </summary>
        [Test]
        public void Generate_Divide_Tests()
        {
            Console.WriteLine("Generating DIVIDE (/) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (initial register value - dividend, divisor, description)
            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x10u, 0x02u, "normal"),    // 16 / 2 = 8
                    (0x00u, 0x01u, "zero_dividend"), // 0 / 1 = 0
                    (0x7Fu, 0x01u, "max_positive"),  // 127 / 1 = 127
                    (0x80u, 0xFFu, "min_negative_by_neg1"), // -128 / -1 = 128 (OVERFLOW!)
                    (0x10u, 0x00u, "TRAP_divide_by_zero"), // 16 / 0 = DZ TRAP
                    (0x7Fu, 0x7Fu, "equal_values"),  // 127 / 127 = 1
                    (0xFFu, 0x01u, "neg1_div_1"),    // -1 / 1 = -1
                    (0xF0u, 0x10u, "neg_div_pos")    // -16 / 16 = -1
                }),
                ("H", new[] {
                    (0x1000u, 0x0010u, "normal"),   // 4096 / 16 = 256
                    (0x0000u, 0x0001u, "zero_dividend"),
                    (0x7FFFu, 0x0001u, "max_positive"), // 32767 / 1 = 32767
                    (0x8000u, 0xFFFFu, "min_negative_by_neg1"), // -32768 / -1 = 32768 (OVERFLOW!)
                    (0x1000u, 0x0000u, "TRAP_divide_by_zero"),
                    (0x5555u, 0x5555u, "equal_values"),
                    (0xFFFFu, 0x0001u, "neg1_div_1"),
                    (0xFF00u, 0x0010u, "neg_div_pos")
                }),
                ("W", new[] {
                    (0x10000000u, 0x00001000u, "normal"), // Large / medium
                    (0x00000000u, 0x00000001u, "zero_dividend"),
                    (0x7FFFFFFFu, 0x00000001u, "max_positive"),
                    (0x80000000u, 0xFFFFFFFFu, "min_negative_by_neg1"), // -2147483648 / -1 = OVERFLOW!
                    (0x10000000u, 0x00000000u, "TRAP_divide_by_zero"),
                    (0x55555555u, 0x55555555u, "equal_values"),
                    (0xFFFFFFFFu, 0x00000001u, "neg1_div_1"),
                    (0xFFFF0000u, 0x00001000u, "neg_div_pos")
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (dividend, divisor, desc) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set register to dividend value
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = dividend; break;
                                case 2: initialState.Regs.I2 = dividend; break;
                            }

                            // DIVIDE: reg / $divisor -> reg
                            var assembly = $"{type}{reg} / ${divisor}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            // Mark trap tests
                            if (desc.StartsWith("TRAP_"))
                            {
                                test.Name = test.Name + $"_TRAP_{desc}";
                                        }

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} / ${divisor} ({desc}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_divide.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate UDIV (Unsigned Divide) tests
        /// Format: Wn UDIV <a>, <b>, <c>  (a / b -> c, remainder -> Rn)
        /// Tests: normal division, TRAP: divide by zero
        /// </summary>
        [Test]
        public void Generate_Udiv_Tests()
        {
            Console.WriteLine("Generating UDIV (Unsigned Divide) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (dividend, divisor, description)
            var testCases = new[]
            {
                (0x00000010u, 0x00000002u, "normal"),      // 16 / 2 = 8, rem 0
                (0x00000011u, 0x00000002u, "with_remainder"), // 17 / 2 = 8, rem 1
                (0x00000000u, 0x00000001u, "zero_dividend"),  // 0 / 1 = 0, rem 0
                (0xFFFFFFFFu, 0x00000001u, "max_unsigned"),   // 4294967295 / 1
                (0xFFFFFFFFu, 0x00000002u, "max_div_2"),      // Large / 2
                (0x10000000u, 0x00000000u, "TRAP_divide_by_zero"), // TRAP!
                (0x12345678u, 0x00001000u, "typical_case"),
                (0x80000000u, 0x00000002u, "sign_bit_set")    // Unsigned, so 2147483648 / 2
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var reg in registers)
            {
                foreach (var (dividend, divisor, desc) in testCases)
                {
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // UDIV: $dividend / $divisor -> reg, remainder -> Wn
                        var assembly = $"W{reg} udiv ${dividend}, ${divisor}, i{reg}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, $"i{reg}", "pc", "st"
                        );

                        // Mark trap tests
                        if (desc.StartsWith("TRAP_"))
                        {
                            test.Name = test.Name + $"_TRAP_{desc}";
                                }

                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: W{reg} udiv ${dividend}, ${divisor} ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_udiv.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(5), "Should generate at least 5 tests");
        }

        // ====================================================================
        // Helper Methods
        // ====================================================================

        private void EnsureOutputDir()
        {
            var outputDir = GetOutputDir();
            if (!Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }
        }

        private string GetOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, OUTPUT_DIR);
        }
    }
}
