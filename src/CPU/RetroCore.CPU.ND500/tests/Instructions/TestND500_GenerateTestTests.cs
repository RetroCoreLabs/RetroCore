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
    /// Test generator for TEST instruction JSON test suites
    /// Generates tests for TEST (test value against zero)
    ///
    /// TEST performs: value - 0 (tests if value is zero, updates status flags only)
    /// Status flags: Z (zero), S (sign), C (carry, always 1 for integer types)
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Compare")]
    public class TestND500_GenerateTestTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate TEST immediate tests
        /// Tests: t test $value (BI, BY, H, W)
        /// Validates: status flags (Z, S, C), PC increment
        /// </summary>
        [Test]
        public void Generate_Test_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating TEST Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: immediate values to test against zero
            var dataTypes = new[]
            {
                ("BY", new uint[] {
                    0x00,  // Zero (Z=1, S=0, C=1)
                    0x01,  // Positive (Z=0, S=0, C=1)
                    0x7F,  // Max signed positive (Z=0, S=0, C=1)
                    0x80,  // Sign bit set (Z=0, S=1, C=1)
                    0xFF,  // All bits set (Z=0, S=1, C=1)
                    0x55   // Pattern (Z=0, S=0, C=1)
                }),
                ("H", new uint[] {
                    0x0000,  // Zero
                    0x0001,  // Positive
                    0x7FFF,  // Max signed positive
                    0x8000,  // Sign bit set
                    0xFFFF,  // All bits set
                    0x5555   // Pattern
                }),
                ("W", new uint[] {
                    0x00000000,  // Zero
                    0x00000001,  // Positive
                    0x7FFFFFFF,  // Max signed positive
                    0x80000000,  // Sign bit set
                    0xFFFFFFFF,  // All bits set
                    0x55555555   // Pattern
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

                            // TEST is 1-operand: tests the immediate value against zero
                            var assembly = $"{type}{reg} test ${value}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"  // Capture register, PC, and status
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} test ${value} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "compare_test_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate TEST memory operand tests
        /// Tests: t test memory_address (test memory value against zero)
        /// Validates: status flags, PC increment
        /// </summary>
        [Test]
        public void Generate_Test_Memory_Tests()
        {
            Console.WriteLine("Generating TEST Memory Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x2000u, 0x00u),  // Zero
                    (0x2100u, 0x01u),  // Positive
                    (0x2200u, 0x80u)   // Sign bit
                }),
                ("H", new[] {
                    (0x3000u, 0x0000u),  // Zero
                    (0x3100u, 0x0001u),  // Positive
                    (0x3200u, 0x8000u)   // Sign bit
                }),
                ("W", new[] {
                    (0x4000u, 0x00000000u),  // Zero
                    (0x4100u, 0x00000001u),  // Positive
                    (0x4200u, 0x80000000u)   // Sign bit
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (memAddr, memValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set memory value
                            var ramList = new List<int[]>();
                            if (type == "BY")
                            {
                                ramList.Add(new[] { (int)memAddr, (int)(memValue & 0xFF) });
                            }
                            else if (type == "H")
                            {
                                ramList.Add(new[] { (int)memAddr, (int)(memValue & 0xFF) });
                                ramList.Add(new[] { (int)memAddr + 1, (int)((memValue >> 8) & 0xFF) });
                            }
                            else // W
                            {
                                for (int i = 0; i < 4; i++)
                                {
                                    ramList.Add(new[] { (int)memAddr + i, (int)((memValue >> (i * 8)) & 0xFF) });
                                }
                            }
                            initialState.Ram = ramList.ToArray();

                            var assembly = $"{type}{reg} test {memAddr}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, "pc", "st"
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} test {memAddr} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "compare_test_memory.json");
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
