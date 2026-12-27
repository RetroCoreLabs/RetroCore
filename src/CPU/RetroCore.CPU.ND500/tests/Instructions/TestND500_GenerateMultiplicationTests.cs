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
    /// Test generator for MULTIPLICATION instruction JSON test suites
    /// Generates tests for MULTIPLY (*)
    ///
    /// CRITICAL: Tests MUST include TRAP conditions:
    /// - O (Integer Overflow): product exceeds data type range
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O)
    /// - TRAP CONDITIONS
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Arithmetic")]
    [Category("Multiplication")]
    public class TestND500_GenerateMultiplicationTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate MULTIPLY (*) tests
        /// Format: tn * operand  (Rn * operand -> Rn)
        /// Tests: normal multiplication, TRAP: overflow
        /// </summary>
        [Test]
        public void Generate_Multiply_Tests()
        {
            Console.WriteLine("Generating MULTIPLY (*) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (initial register value - multiplicand, multiplier, description)
            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x02u, 0x03u, "normal"),        // 2 * 3 = 6
                    (0x00u, 0x05u, "zero_multiplicand"), // 0 * 5 = 0
                    (0x05u, 0x00u, "zero_multiplier"),   // 5 * 0 = 0
                    (0x01u, 0x7Fu, "one_times_max"),     // 1 * 127 = 127
                    (0x10u, 0x10u, "overflow_positive"), // 16 * 16 = 256 (OVERFLOW!)
                    (0xFFu, 0x02u, "negative_times_two"), // -1 * 2 = -2
                    (0x7Fu, 0x02u, "max_times_two"),     // 127 * 2 = 254 (OVERFLOW!)
                    (0xF0u, 0xF0u, "neg_times_neg")      // -16 * -16 = 256 (OVERFLOW!)
                }),
                ("H", new[] {
                    (0x0002u, 0x0003u, "normal"),        // 2 * 3 = 6
                    (0x0000u, 0x0005u, "zero_multiplicand"),
                    (0x0005u, 0x0000u, "zero_multiplier"),
                    (0x0001u, 0x7FFFu, "one_times_max"), // 1 * 32767 = 32767
                    (0x0100u, 0x0100u, "overflow_positive"), // 256 * 256 = 65536 (OVERFLOW!)
                    (0xFFFFu, 0x0002u, "negative_times_two"), // -1 * 2 = -2
                    (0x7FFFu, 0x0002u, "max_times_two"),     // 32767 * 2 = OVERFLOW!
                    (0xFF00u, 0xFF00u, "neg_times_neg")      // Overflow
                }),
                ("W", new[] {
                    (0x00000002u, 0x00000003u, "normal"),  // 2 * 3 = 6
                    (0x00000000u, 0x00000005u, "zero_multiplicand"),
                    (0x00000005u, 0x00000000u, "zero_multiplier"),
                    (0x00000001u, 0x7FFFFFFFu, "one_times_max"), // 1 * MAX
                    (0x00010000u, 0x00010000u, "overflow_positive"), // 65536 * 65536 = OVERFLOW!
                    (0xFFFFFFFFu, 0x00000002u, "negative_times_two"), // -1 * 2 = -2
                    (0x7FFFFFFFu, 0x00000002u, "max_times_two"),     // MAX * 2 = OVERFLOW!
                    (0xFFFF0000u, 0xFFFF0000u, "neg_times_neg")      // Overflow
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (multiplicand, multiplier, desc) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set register to multiplicand value
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = multiplicand; break;
                                case 2: initialState.Regs.I2 = multiplicand; break;
                            }

                            // MULTIPLY: reg * $multiplier -> reg
                            var assembly = $"{type}{reg} * ${multiplier}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            // Mark trap/overflow tests
                            if (desc.Contains("overflow") || desc == "max_times_two" || desc == "neg_times_neg")
                            {
                                test.Name = test.Name + $"_TRAP_overflow";
                                        }

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} * ${multiplier} ({desc}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_multiply.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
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
