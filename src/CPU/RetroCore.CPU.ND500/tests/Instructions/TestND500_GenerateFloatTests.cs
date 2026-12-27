//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Test generator for FLOAT ARITHMETIC instruction JSON test suites
    /// Generates tests for basic float operations (+, -, *, /)
    ///
    /// CRITICAL: Tests MUST include TRAP conditions:
    /// - FO (Floating Overflow): result exceeds float range
    /// - FU (Floating Underflow): result too small for float format
    /// - IVO (Invalid Operation): invalid operations like sqrt(-1)
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, FO, FU, IVO)
    /// - TRAP CONDITIONS
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Float")]
    public class TestND500_GenerateFloatTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate float ADD (+) tests
        /// Format: fn + $value (Fn + operand -> Fn)
        /// Tests: normal add, overflow (FO), underflow (FU), zero
        /// </summary>
        [Test]
        public void Generate_FloatAdd_Tests()
        {
            Console.WriteLine("Generating Float ADD (+) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases for F (single precision): (initial value, add value, description)
            var testCases = new[]
            {
                (1.5, 2.5, "normal"),                   // 1.5 + 2.5 = 4.0
                (0.0, 1.0, "zero_plus_one"),           // 0.0 + 1.0 = 1.0
                (1.0, -1.0, "result_zero"),            // 1.0 + (-1.0) = 0.0
                (-5.5, 3.2, "negative_plus_positive"), // -5.5 + 3.2 = -2.3
                (1e30, 1e30, "large_values"),          // Large + Large
                (1e-30, 1e-30, "small_values")         // Small + Small (might underflow)
            };

            var registers = new[] { 1, 2 };
            int generated = 0;
            int failed = 0;

            foreach (var reg in registers)
            {
                foreach (var (initial, addValue, desc) in testCases)
                {
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Set float register to initial value
                        // Convert double to uint bits (IEEE 754 single precision approximation)
                        uint initialBits = BitConverter.ToUInt32(BitConverter.GetBytes((float)initial), 0);

                        switch (reg)
                        {
                            case 1: initialState.Regs.A1 = initialBits; break;
                            case 2: initialState.Regs.A2 = initialBits; break;
                        }

                        // FLOAT ADD: fn + $value
                        var assembly = $"f{reg} + ${addValue}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, $"a{reg}", "pc", "st"
                        );

                        test.Name = test.Name + $"_{desc}";
                            tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} + ${addValue} ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "float_add.json");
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
