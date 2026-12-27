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
    /// Test generator for Logical instruction JSON test suites
    /// Generates tests for AND, OR, XOR, INV operations
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Logical")]
    public class TestND500_GenerateLogicalTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate AND immediate constant tests
        /// Tests: BY1 and $0xFF, H1 and $0x5555, W1 and $0xFFFF0000, etc.
        /// Validates: register value, PC increment, status flags
        /// </summary>
        [Test]
        public void Generate_And_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating AND Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            // Data types with test values (initial value, mask value, expected result)
            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0xFFu, 0x0Fu),      // All bits set, mask low nibble
                    (0xAAu, 0x55u),      // Alternating bits
                    (0xFFu, 0x00u),      // Clear all bits
                    (0x12u, 0xFFu)       // Identity operation
                }),
                ("H", new[] {
                    (0xFFFFu, 0x00FFu),  // Mask low byte
                    (0x5555u, 0xAAAAu),  // No common bits
                    (0x1234u, 0xF0F0u),  // Specific pattern
                    (0xFFFFu, 0xFFFFu)   // Identity
                }),
                ("W", new[] {
                    (0xFFFFFFFFu, 0x0000FFFFu), // Mask low word
                    (0xAAAAAAAAu, 0x55555555u), // No common bits
                    (0x12345678u, 0xFF00FF00u), // Specific pattern
                    (0xFFFFFFFFu, 0xFFFFFFFFu)  // Identity
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (initialValue, maskValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set initial register value
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initialValue; break;
                                case 2: initialState.Regs.I2 = initialValue; break;
                            }

                            // AND with immediate constant: BY1 and $0xFF
                            var assembly = $"{type}{reg} and ${maskValue}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} and ${maskValue} (initial=0x{initialValue:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "logical_and_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
            Assert.That(tests.Count, Is.EqualTo(generated));
        }

        /// <summary>
        /// Generate OR immediate constant tests
        /// Tests: BY1 or $0x0F, H1 or $0x5555, W1 or $0x0000FFFF, etc.
        /// </summary>
        [Test]
        public void Generate_Or_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating OR Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x00u, 0x0Fu),      // Set low nibble
                    (0xAAu, 0x55u),      // Fill all bits
                    (0x00u, 0xFFu),      // Set all bits
                    (0x12u, 0x00u)       // Identity (no change)
                }),
                ("H", new[] {
                    (0x0000u, 0x00FFu),  // Set low byte
                    (0x5555u, 0xAAAAu),  // Fill all bits
                    (0x1234u, 0x0F0Fu),  // Specific pattern
                    (0x0000u, 0xFFFFu)   // Set all bits
                }),
                ("W", new[] {
                    (0x00000000u, 0x0000FFFFu), // Set low word
                    (0xAAAAAAAAu, 0x55555555u), // Fill all bits
                    (0x12345678u, 0x00FF00FFu), // Specific pattern
                    (0x00000000u, 0xFFFFFFFFu)  // Set all bits
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (initialValue, orValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initialValue; break;
                                case 2: initialState.Regs.I2 = initialValue; break;
                            }

                            var assembly = $"{type}{reg} or ${orValue}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} or ${orValue} (initial=0x{initialValue:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "logical_or_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate XOR immediate constant tests
        /// Tests: BY1 xor $0xFF, H1 xor $0x5555, W1 xor $0xFFFFFFFF, etc.
        /// </summary>
        [Test]
        public void Generate_Xor_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating XOR Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0xFFu, 0xFFu),      // Invert all bits (result=0)
                    (0xAAu, 0x55u),      // Toggle all bits
                    (0x00u, 0xFFu),      // Set all bits
                    (0x12u, 0x00u)       // Identity (no change)
                }),
                ("H", new[] {
                    (0xFFFFu, 0xFFFFu),  // Clear all bits
                    (0x5555u, 0xAAAAu),  // Toggle all bits
                    (0x1234u, 0x0F0Fu),  // Specific pattern
                    (0x0000u, 0xFFFFu)   // Set all bits
                }),
                ("W", new[] {
                    (0xFFFFFFFFu, 0xFFFFFFFFu), // Clear all bits
                    (0xAAAAAAAAu, 0x55555555u), // Toggle all bits
                    (0x12345678u, 0xFF00FF00u), // Specific pattern
                    (0x00000000u, 0xFFFFFFFFu)  // Set all bits
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (initialValue, xorValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initialValue; break;
                                case 2: initialState.Regs.I2 = initialValue; break;
                            }

                            var assembly = $"{type}{reg} xor ${xorValue}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} xor ${xorValue} (initial=0x{initialValue:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "logical_xor_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate INV (invert/NOT) tests - no operands required
        /// Tests: BY1 inv, H1 inv, W1 inv, etc.
        /// </summary>
        [Test]
        public void Generate_Inv_Tests()
        {
            Console.WriteLine("Generating INV Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] { 0x00u, 0xFFu, 0xAAu, 0x55u, 0x12u }),
                ("H", new[] { 0x0000u, 0xFFFFu, 0x5555u, 0xAAAAu, 0x1234u }),
                ("W", new[] { 0x00000000u, 0xFFFFFFFFu, 0xAAAAAAAAu, 0x55555555u, 0x12345678u })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testValues) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var initialValue in testValues)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initialValue; break;
                                case 2: initialState.Regs.I2 = initialValue; break;
                            }

                            // INV takes no operands
                            var assembly = $"{type}{reg} inv";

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
                            Console.WriteLine($"\nFailed: {type}{reg} inv (initial=0x{initialValue:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "logical_inv.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate INVC (invert with carry) tests - W registers only
        /// Tests: W1 invc, W2 invc, etc.
        /// </summary>
        [Test]
        public void Generate_Invc_Tests()
        {
            Console.WriteLine("Generating INVC Tests...\n");

            var tests = new List<ND500Test>();

            // INVC is W-register only according to OpcodeTable
            var testValues = new[] { 0x00000000u, 0xFFFFFFFFu, 0xAAAAAAAAu, 0x55555555u, 0x12345678u };
            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var reg in registers)
            {
                foreach (var initialValue in testValues)
                {
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        switch (reg)
                        {
                            case 1: initialState.Regs.I1 = initialValue; break;
                            case 2: initialState.Regs.I2 = initialValue; break;
                        }

                        var assembly = $"W{reg} invc";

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
                        Console.WriteLine($"\nFailed: W{reg} invc (initial=0x{initialValue:X}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "logical_invc.json");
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
