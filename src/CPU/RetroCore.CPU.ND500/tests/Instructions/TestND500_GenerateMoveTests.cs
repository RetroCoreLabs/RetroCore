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
    /// Test generator for MOVE instruction JSON test suites
    /// Run this once to generate comprehensive MOVE test files
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("MOVE")]
    public class TestND500_GenerateMoveTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        [Test]
        // [Explicit("Run manually to generate test files")] // Temporarily disabled for generation
        public void Generate_LoadImmediate_Tests()
        {
            Console.WriteLine("Generating Load Immediate Tests...\n");

            var tests = new List<ND500Test>();

            // Data types to test
            var dataTypes = new[]
            {
                ("BY", new[] { 0x00u, 0x01u, 0x7Fu, 0x80u, 0xFFu }),
                ("H", new[] { 0x0000u, 0x0001u, 0x7FFFu, 0x8000u, 0xFFFFu }),
                ("W", new[] { 0x00000000u, 0x00000001u, 0x12345678u, 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFFu }),
                ("F", new[] { 0x00000000u, 0x3F800000u, 0xBF800000u, 0x40490FDBu }), // 0.0, 1.0, -1.0, π
                ("D", new[] { 0x00000000u, 0x3FF00000u }) // 0.0, 1.0 (double)
            };

            var registers = new[] { 1, 2, 3, 4 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, values) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var value in values)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                            var assembly = $"{type}{reg} := 0x{value:X}";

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
                            Console.WriteLine($"\nFailed: {type}{reg} := 0x{value:X} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "move_load_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(50), "Should generate at least 50 tests");
            Assert.That(tests.Count, Is.EqualTo(generated));
        }

        [Test]
        // [Explicit("Run manually to generate test files")] // Temporarily disabled for generation
        public void Generate_LoadMemory_Tests()
        {
            Console.WriteLine("Generating Load Memory Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" }; // Skip F and D for memory tests
            var registers = new[] { 1, 2 }; // Limit to 2 registers
            var addresses = new[] { 0x2000u, 0x3000u };
            var values = new[] { 0x00u, 0x42u, 0xFFu, 0x1234u, 0xFFFFu };

            int generated = 0;
            int failed = 0;

            foreach (var type in dataTypes)
            {
                int size = type == "BY" ? 1 : type == "H" ? 2 : 4;

                foreach (var reg in registers)
                {
                    foreach (var addr in addresses)
                    {
                        foreach (var value in values)
                        {
                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // Pre-fill memory with test value
                                var memList = new List<int[]>();
                                for (int i = 0; i < size; i++)
                                {
                                    byte byteVal = (byte)((value >> (i * 8)) & 0xFF);
                                    memList.Add(new[] { (int)(addr + i), (int)byteVal });
                                }
                                initialState.Ram = memList.ToArray();

                                // nd500-as syntax: bare address = ABSOLUTE, $address = CONSTANT
                                var assembly = $"{type}{reg} := 0x{addr:X}";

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
                                Console.WriteLine($"\nFailed: {type}{reg} := 0x{addr:X} - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "move_load_memory.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");

            Assert.That(generated, Is.GreaterThan(20), "Should generate at least 20 tests");
        }

        [Test]
        // [Explicit("Run manually to generate test files")] // Temporarily disabled for generation
        public void Generate_StoreMemory_Tests()
        {
            Console.WriteLine("Generating Store Memory Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" }; // Skip F and D for memory tests
            var registers = new[] { 1, 2 }; // Limit to 2 registers
            var addresses = new[] { 0x2000u, 0x3000u };
            var values = new[] { 0x00u, 0x42u, 0xFFu, 0x1234u, 0xFFFFu };

            int generated = 0;
            int failed = 0;

            foreach (var type in dataTypes)
            {
                int size = type == "BY" ? 1 : type == "H" ? 2 : 4;

                foreach (var reg in registers)
                {
                    foreach (var addr in addresses)
                    {
                        foreach (var value in values.Take(3)) // Limit values per combination
                        {
                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // Set register initial value
                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = value; break;
                                    case 2: initialState.Regs.I2 = value; break;
                                    case 3: initialState.Regs.I3 = value; break;
                                    case 4: initialState.Regs.I4 = value; break;
                                }

                                // nd500-as syntax: bare address = ABSOLUTE, $address = CONSTANT
                                var assembly = $"{type}{reg} =: 0x{addr:X}";

                                var test = ND500TestGenerator.GenerateTestWithExecution(
                                    assembly,
                                    initialState,
                                    null, "pc", "st" // Don't capture registers, just PC and status
                                );

                                tests.Add(test);
                                generated++;
                                Console.Write(".");
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"\nFailed: {type}{reg} =: 0x{addr:X} - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "move_store_memory.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        [Test]
        [Explicit("Run manually to generate test files")]
        public void Generate_All_Move_Tests()
        {
            Console.WriteLine("========================================");
            Console.WriteLine("Generating ALL MOVE Tests");
            Console.WriteLine("========================================\n");

            Generate_LoadImmediate_Tests();
            Console.WriteLine();
            Generate_LoadMemory_Tests();
            Console.WriteLine();
            Generate_StoreMemory_Tests();

            Console.WriteLine("\n========================================");
            Console.WriteLine("Generation Complete!");
            Console.WriteLine("========================================");
        }

        private void EnsureOutputDir()
        {
            var dir = GetOutputDir();
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                Console.WriteLine($"Created directory: {dir}");
            }
        }

        private string GetOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, OUTPUT_DIR);
        }
    }
}
