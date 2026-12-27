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
    /// Test generator for unary arithmetic instructions
    /// Generates tests for NEG (negate) and ABS (absolute value)
    ///
    /// NEG: -Rn -> Rn (two's complement for integers)
    /// ABS: |Rn| -> Rn (absolute value)
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Arithmetic")]
    public class TestND500_GenerateArithmeticUnaryTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate NEG (Negate) tests
        /// Tests: tn neg
        /// Validates: negated value, PC increment, status flags (Z, S, C, O)
        /// </summary>
        [Test]
        public void Generate_Neg_Tests()
        {
            Console.WriteLine("Generating NEG (Negate) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: values to negate
            var dataTypes = new[]
            {
                ("BY", new uint[] {
                    0x00,  // Zero (C=1, no overflow)
                    0x01,  // Positive -> negative
                    0x7F,  // Max positive
                    0x80,  // Min negative (overflow!)
                    0xFF,  // -1 -> 1
                    0x55   // Pattern
                }),
                ("H", new uint[] {
                    0x0000,
                    0x0001,
                    0x7FFF,
                    0x8000,  // Overflow
                    0xFFFF,
                    0x5555
                }),
                ("W", new uint[] {
                    0x00000000,
                    0x00000001,
                    0x7FFFFFFF,
                    0x80000000,  // Overflow
                    0xFFFFFFFF,
                    0x55555555
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testValues) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var value in testValues)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set register value
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = value; break;
                                case 2: initialState.Regs.I2 = value; break;
                            }

                            // NEG: negate register
                            var assembly = $"{type}{reg} neg";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} neg (val=0x{value:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_neg.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate ABS (Absolute Value) tests
        /// Tests: tn abs
        /// Validates: absolute value, PC increment, status flags
        /// </summary>
        [Test]
        public void Generate_Abs_Tests()
        {
            Console.WriteLine("Generating ABS (Absolute Value) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new uint[] {
                    0x00,  // Zero
                    0x01,  // Already positive
                    0x7F,  // Max positive
                    0x80,  // Min negative (overflow!)
                    0xFF,  // -1 -> 1
                    0x81   // -127 -> 127
                }),
                ("H", new uint[] {
                    0x0000,
                    0x0001,
                    0x7FFF,
                    0x8000,  // Overflow
                    0xFFFF,
                    0x8001
                }),
                ("W", new uint[] {
                    0x00000000,
                    0x00000001,
                    0x7FFFFFFF,
                    0x80000000,  // Overflow
                    0xFFFFFFFF,
                    0x80000001
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testValues) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var value in testValues)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = value; break;
                                case 2: initialState.Regs.I2 = value; break;
                            }

                            var assembly = $"{type}{reg} abs";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} abs (val=0x{value:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_abs.json");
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
