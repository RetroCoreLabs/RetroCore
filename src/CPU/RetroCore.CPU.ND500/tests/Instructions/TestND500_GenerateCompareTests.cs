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
    /// Test generator for Compare instruction JSON test suites
    /// Generates tests for COMP (compare register with operand)
    ///
    /// COMP performs: Rn - operand (result not saved, only status flags updated)
    /// Status flags: Z (zero), S (sign XOR overflow), C (carry)
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after - register unchanged by COMP)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Compare")]
    public class TestND500_GenerateCompareTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate COMP immediate tests
        /// Tests: BY1 comp $value, H1 comp $value, W1 comp $value
        /// Validates: status flags (Z, S, C), PC increment, register unchanged
        /// </summary>
        [Test]
        public void Generate_Comp_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating COMP Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (register value, compare value, description)
            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x50u, 0x50u),  // Equal (Z=1, S=0, C=0)
                    (0x50u, 0x30u),  // Greater (Z=0, S=0, C=0)
                    (0x30u, 0x50u),  // Less (Z=0, S=1, C=1)
                    (0xFFu, 0x01u),  // High value - 1
                    (0x00u, 0x01u),  // Zero - 1 (underflow)
                    (0x7Fu, 0x80u)   // Signed comparison edge
                }),
                ("H", new[] {
                    (0x1234u, 0x1234u),  // Equal
                    (0x5000u, 0x3000u),  // Greater
                    (0x3000u, 0x5000u),  // Less
                    (0xFFFFu, 0x0001u),  // High - 1
                    (0x0000u, 0x0001u),  // Zero - 1
                    (0x7FFFu, 0x8000u)   // Signed edge
                }),
                ("W", new[] {
                    (0x12345678u, 0x12345678u),  // Equal
                    (0x50000000u, 0x30000000u),  // Greater
                    (0x30000000u, 0x50000000u),  // Less
                    (0xFFFFFFFFu, 0x00000001u),  // High - 1
                    (0x00000000u, 0x00000001u),  // Zero - 1
                    (0x7FFFFFFFu, 0x80000000u)   // Signed edge
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (regValue, compareValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set register to compare
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = regValue; break;
                                case 2: initialState.Regs.I2 = regValue; break;
                            }

                            // COMP: register - immediate (result not stored)
                            var assembly = $"{type}{reg} comp ${compareValue}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"  // Capture register (should be unchanged), PC, and status
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} comp ${compareValue} (reg=0x{regValue:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "compare_comp_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate COMP memory operand tests
        /// Tests: BY1 comp 0x2000, H1 comp 0x3000, W1 comp 0x4000
        /// Validates: status flags, PC increment, register unchanged
        /// </summary>
        [Test]
        public void Generate_Comp_MemoryOperand_Tests()
        {
            Console.WriteLine("Generating COMP Memory Operand Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] {
                    (0x50u, 0x2000u, 0x50u),  // Equal
                    (0x80u, 0x2100u, 0x40u),  // Greater
                    (0x40u, 0x2200u, 0x80u)   // Less
                }),
                ("H", new[] {
                    (0x1234u, 0x3000u, 0x1234u),  // Equal
                    (0x5000u, 0x3100u, 0x3000u),  // Greater
                    (0x3000u, 0x3200u, 0x5000u)   // Less
                }),
                ("W", new[] {
                    (0x12345678u, 0x4000u, 0x12345678u),  // Equal
                    (0x50000000u, 0x4100u, 0x30000000u),  // Greater
                    (0x30000000u, 0x4200u, 0x50000000u)   // Less
                })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, testCases) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var (regValue, memAddr, memValue) in testCases)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set register
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = regValue; break;
                                case 2: initialState.Regs.I2 = regValue; break;
                            }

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

                            var assembly = $"{type}{reg} comp {memAddr}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} comp {memAddr} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "compare_comp_memory.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(5), "Should generate at least 5 tests");
        }

        /// <summary>
        /// Generate COMP2 tests (Compare two operands)
        /// Format: {type} comp2 op1, op2
        /// Compares op1 with op2 (op1 - op2), sets status flags
        /// </summary>
        [Test]
        public void Generate_COMP2_Tests()
        {
            Console.WriteLine("Generating COMP2 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };

            // Test pairs: (op1_value, op2_value)
            var testPairs = new[]
            {
                (0x50u, 0x50u),      // Equal
                (0x80u, 0x40u),      // op1 > op2
                (0x40u, 0x80u),      // op1 < op2
                (0x00u, 0x00u),      // Both zero
                (0xFFFFFFFFu, 0x01u), // Max - 1
                (0x01u, 0xFFFFFFFFu), // 1 - Max (underflow)
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFF : prefix == "H" ? 0xFFFF : 0xFFFFFFFF;

                for (int r = 0; r < registers.Length - 1; r++) // -1 to leave room for second reg
                {
                    var reg1 = registers[r];
                    var reg2 = registers[r + 1];

                    for (int tp = 0; tp < testPairs.Length; tp++)
                    {
                        var (val1, val2) = testPairs[tp];
                        val1 &= mask;
                        val2 &= mask;

                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set operand registers
                            switch (reg1)
                            {
                                case 1: initialState.Regs.I1 = val1; break;
                                case 2: initialState.Regs.I2 = val1; break;
                                case 3: initialState.Regs.I3 = val1; break;
                            }
                            switch (reg2)
                            {
                                case 1: initialState.Regs.I1 = val2; break;
                                case 2: initialState.Regs.I2 = val2; break;
                                case 3: initialState.Regs.I3 = val2; break;
                            }

                            var assembly = $"{prefix} comp2 i{reg1}, i{reg2}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg1}", $"i{reg2}", "pc", "st"
                            );

                            test.Name = $"{prefix}_comp2_i{reg1}_i{reg2}_{val1:X}_{val2:X}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix} comp2 i{reg1}, i{reg2} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("COMPARE_comp2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate PCOMP tests (Packed compare)
        /// Format: pcomp op1, op2
        /// Compares packed decimal values
        /// </summary>
        [Test]
        public void Generate_PCOMP_Tests()
        {
            Console.WriteLine("Generating PCOMP Tests...\n");

            var tests = new List<ND500Test>();
            var registers = new[] { 1, 2, 3 };

            // Test packed values
            var testPairs = new[]
            {
                (0x0000u, 0x0000u),  // Both zero
                (0x1234u, 0x1234u),  // Equal
                (0x5678u, 0x1234u),  // op1 > op2
                (0x1234u, 0x5678u),  // op1 < op2
                (0x9999u, 0x0001u),  // Max packed BCD - 1
            };

            int generated = 0;
            int failed = 0;

            for (int r = 0; r < registers.Length - 1; r++)
            {
                var reg1 = registers[r];
                var reg2 = registers[r + 1];

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (val1, val2) = testPairs[tp];

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Set operand registers
                        switch (reg1)
                        {
                            case 1: initialState.Regs.I1 = val1; break;
                            case 2: initialState.Regs.I2 = val1; break;
                            case 3: initialState.Regs.I3 = val1; break;
                        }
                        switch (reg2)
                        {
                            case 1: initialState.Regs.I1 = val2; break;
                            case 2: initialState.Regs.I2 = val2; break;
                            case 3: initialState.Regs.I3 = val2; break;
                        }

                        var assembly = $"pcomp i{reg1}, i{reg2}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, $"i{reg1}", $"i{reg2}", "pc", "st"
                        );

                        test.Name = $"pcomp_i{reg1}_i{reg2}_{val1:X}_{val2:X}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: pcomp i{reg1}, i{reg2} - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("COMPARE_pcomp.json", tests, generated, failed);
        }

        private void SaveTests(string filename, List<ND500Test> tests, int generated, int failed)
        {
            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            var testDir = TestContext.CurrentContext.TestDirectory;
            var outputDir = Path.Combine(testDir, "TestData/JsonTests/Comprehensive");
            Directory.CreateDirectory(outputDir);
            var outputPath = Path.Combine(outputDir, filename);

            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(0), "Should generate at least 1 test");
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
