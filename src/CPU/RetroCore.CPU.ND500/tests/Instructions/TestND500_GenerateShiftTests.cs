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
    /// Test generator for SHIFT instruction JSON test suites
    /// Generates tests for SHL (shift left), SHR (rotate), SHA (arithmetic shift)
    ///
    /// SHIFT instructions: operand1 shift_op operand2
    /// - SHL: Logical shift left (positive) or right (negative)
    /// - SHR: Rotate left (positive) or right (negative)
    /// - SHA: Arithmetic shift (preserves sign bit)
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Shift")]
    public class TestND500_GenerateShiftTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate SHL (Shift Left) tests
        /// Tests: tn shl $shift_count
        /// Validates: shifted value, PC increment, status flags
        /// </summary>
        [Test]
        public void Generate_Shl_Tests()
        {
            Console.WriteLine("Generating SHL (Shift Left) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (initial value, shift count, description)
            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x55u, 0),   // No shift
                    (0x55u, 1),   // Shift left 1
                    (0x55u, 4),   // Shift left 4
                    (0x55u, -1),  // Shift right 1 (negative shift)
                    (0xFFu, 1),   // All bits set, shift 1
                    (0x01u, 7)    // Single bit, shift to edge
                }),
                ("H", new[] {
                    (0x5555u, 0),   // No shift
                    (0x5555u, 1),   // Shift left 1
                    (0x5555u, 8),   // Shift left 8
                    (0x5555u, -1),  // Shift right 1
                    (0xFFFFu, 1),   // All bits set
                    (0x0001u, 15)   // Single bit to edge
                }),
                ("W", new[] {
                    (0x55555555u, 0),   // No shift
                    (0x55555555u, 1),   // Shift left 1
                    (0x55555555u, 16),  // Shift left 16
                    (0x55555555u, -1),  // Shift right 1
                    (0xFFFFFFFFu, 1),   // All bits set
                    (0x00000001u, 31)   // Single bit to edge
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (value, shift) in testCases)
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

                            // SHL: register shl register, shift_count
                            var assembly = $"{type}{reg} shl i{reg}, ${shift}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} shl ${shift} (val=0x{value:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "shift_shl.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate SHR (Rotate) tests
        /// Tests: tn shr $shift_count
        /// Validates: rotated value, PC increment, status flags
        /// </summary>
        [Test]
        public void Generate_Shr_Tests()
        {
            Console.WriteLine("Generating SHR (Rotate) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x55u, 0),   // No rotation
                    (0x55u, 1),   // Rotate left 1
                    (0x55u, 4),   // Rotate left 4
                    (0x55u, -1),  // Rotate right 1
                    (0x81u, 1),   // High bit rotates
                    (0x81u, -1)   // Low bit rotates
                }),
                ("H", new[] {
                    (0x5555u, 0),
                    (0x5555u, 1),
                    (0x5555u, 8),
                    (0x5555u, -1),
                    (0x8001u, 1),
                    (0x8001u, -1)
                }),
                ("W", new[] {
                    (0x55555555u, 0),
                    (0x55555555u, 1),
                    (0x55555555u, 16),
                    (0x55555555u, -1),
                    (0x80000001u, 1),
                    (0x80000001u, -1)
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (value, shift) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = value; break;
                                case 2: initialState.Regs.I2 = value; break;
                            }

                            var assembly = $"{type}{reg} shr i{reg}, ${shift}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} shr ${shift} (val=0x{value:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "shift_shr.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate SHA (Arithmetic Shift) tests
        /// Tests: tn sha $shift_count
        /// Validates: shifted value (sign preserved), PC increment, status flags
        /// </summary>
        [Test]
        public void Generate_Sha_Tests()
        {
            Console.WriteLine("Generating SHA (Arithmetic Shift) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x55u, 0),   // Positive, no shift
                    (0x55u, 1),   // Positive, shift left 1
                    (0x55u, -1),  // Positive, shift right 1
                    (0x80u, 1),   // Negative (sign bit), shift left
                    (0x80u, -1),  // Negative, shift right (sign extends)
                    (0xFFu, -1)   // All bits set, shift right
                }),
                ("H", new[] {
                    (0x5555u, 0),
                    (0x5555u, 1),
                    (0x5555u, -1),
                    (0x8000u, 1),
                    (0x8000u, -1),
                    (0xFFFFu, -1)
                }),
                ("W", new[] {
                    (0x55555555u, 0),
                    (0x55555555u, 1),
                    (0x55555555u, -1),
                    (0x80000000u, 1),
                    (0x80000000u, -1),
                    (0xFFFFFFFFu, -1)
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (value, shift) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = value; break;
                                case 2: initialState.Regs.I2 = value; break;
                            }

                            var assembly = $"{type}{reg} sha i{reg}, ${shift}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} sha ${shift} (val=0x{value:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "shift_sha.json");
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
