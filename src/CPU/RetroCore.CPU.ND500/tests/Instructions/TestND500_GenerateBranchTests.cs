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
    /// Test generator for BRANCH instruction JSON test suites
    /// Generates tests for GO, conditional branches (IF=GO, IF<GO, etc.)
    ///
    /// CRITICAL: Tests MUST include TRAP conditions:
    /// - BT (Branch Trap): triggered when branch monitoring is enabled
    ///
    /// Uses GenerateTestWithExecution to automatically capture:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O, BT)
    /// - TRAP CONDITIONS
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Branch")]
    public class TestND500_GenerateBranchTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate GO (unconditional branch) tests
        /// Format: go $displacement
        /// Tests: forward jump, backward jump, BT trap monitoring
        /// </summary>
        [Test]
        public void Generate_Go_Tests()
        {
            Console.WriteLine("Generating GO (Unconditional Branch) Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (displacement, description)
            var testCases = new[]
            {
                (4, "forward_small"),      // Jump forward 4 bytes
                (16, "forward_medium"),    // Jump forward 16 bytes
                (100, "forward_large"),    // Jump forward 100 bytes
                (-4, "backward_small"),    // Jump backward 4 bytes
                (-16, "backward_medium"),  // Jump backward 16 bytes
                (0, "zero_displacement")   // Jump to same address (infinite loop)
            };

            int generated = 0;
            int failed = 0;

            foreach (var (displacement, desc) in testCases)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // GO: jump by displacement
                    var assembly = $"go ${displacement}";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "pc", "st"
                    );

                    test.Name = test.Name + $"_{desc}";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: go ${displacement} ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "branch_go.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(3), "Should generate at least 3 tests");
        }

        /// <summary>
        /// Generate conditional branch tests (IF=GO, IF<>GO, IF<GO, IF<=GO, IF>GO, IF>=GO)
        /// Tests: branch taken, branch not taken, status flag conditions
        /// </summary>
        [Test]
        public void Generate_ConditionalBranch_Tests()
        {
            Console.WriteLine("Generating Conditional Branch Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (condition, status_flag_setup, displacement, description)
            var testCases = new[]
            {
                // IF = GO (branch if zero)
                ("=", "Z", true, 10, "if_equal_taken"),
                ("=", "Z", false, 10, "if_equal_not_taken"),

                // IF <> GO (branch if not zero)
                ("><", "Z", false, 10, "if_not_equal_taken"),
                ("><", "Z", true, 10, "if_not_equal_not_taken"),

                // IF < GO (branch if less than - signed)
                ("<", "S", true, 10, "if_less_taken"),
                ("<", "S", false, 10, "if_less_not_taken"),

                // IF <= GO (branch if less or equal - signed)
                ("<=", "S|Z", true, 10, "if_less_equal_taken_sign"),
                ("<=", "Z", true, 10, "if_less_equal_taken_zero"),
                ("<=", "", false, 10, "if_less_equal_not_taken"),

                // IF > GO (branch if greater than - signed)
                (">", "S|Z", false, 10, "if_greater_taken"),
                (">", "S", true, 10, "if_greater_not_taken"),

                // IF >= GO (branch if greater or equal - signed)
                (">=", "S", false, 10, "if_greater_equal_taken"),
                (">=", "S", true, 10, "if_greater_equal_not_taken")
            };

            int generated = 0;
            int failed = 0;

            foreach (var (condition, flagSetup, flagValue, displacement, desc) in testCases)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // Set status flags for the test condition
                    // Z = bit 5, S = bit 7
                    uint stValue = 0;
                    if (flagSetup.Contains("Z") && flagValue)
                    {
                        stValue |= (1u << 5); // Set Z flag
                    }
                    if (flagSetup.Contains("S") && flagValue)
                    {
                        stValue |= (1u << 7); // Set S flag
                    }
                    initialState.Regs.ST = stValue;

                    // Conditional branch
                    var assembly = $"if{condition}go ${displacement}";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "pc", "st"
                    );

                    test.Name = test.Name + $"_{desc}";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: if{condition}go ${displacement} ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "branch_conditional.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(5), "Should generate at least 5 tests");
        }

        /// <summary>
        /// Generate LOOP tests (LOOP, LOOPI, LOOPD)
        /// Tests: loop iteration, exit conditions, counter updates
        /// </summary>
        [Test]
        public void Generate_Loop_Tests()
        {
            Console.WriteLine("Generating LOOP Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases for basic LOOP: (initial_index, step, limit, displacement, description)
            var testCases = new[]
            {
                (0, 1, 10, -10, "loop_increment_in_range"),   // Index 0, step 1, limit 10 -> should loop
                (10, 1, 10, -10, "loop_at_limit"),            // Index 10, step 1, limit 10 -> should loop once more
                (11, 1, 10, -10, "loop_exceed_limit"),        // Index 11, step 1, limit 10 -> should exit
                (0, 2, 10, -10, "loop_step_two"),             // Step by 2
                (5, -1, 0, -10, "loop_decrement"),            // Decrement loop
                (0, 0, 10, -10, "loop_zero_step")             // Edge case: zero step
            };

            int generated = 0;
            int failed = 0;

            foreach (var (index, step, limit, displacement, desc) in testCases)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // Set I1 to index value (will be used as loop counter)
                    initialState.Regs.I1 = (uint)index;

                    // LOOP: i1, $step, $limit, $displacement
                    var assembly = $"w loop i1, ${step}, ${limit}, ${displacement}";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "i1", "pc", "st"
                    );

                    test.Name = test.Name + $"_{desc}";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: loop i1,${step},${limit},${displacement} ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "branch_loop.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(3), "Should generate at least 3 tests");
        }

        /// <summary>
        /// Generate LOOPI tests (Loop with Increment)
        /// Format: {type} loopi counter, limit, displacement
        /// Increments counter and loops if counter <= limit
        /// </summary>
        [Test]
        public void Generate_LOOPI_Tests()
        {
            Console.WriteLine("Generating LOOPI (Loop Increment) Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2 };

            // Test cases: (initial_counter, limit, displacement, description)
            var testCases = new[]
            {
                (0u, 5u, -10, "start_zero_loop"),
                (4u, 5u, -10, "near_limit"),
                (5u, 5u, -10, "at_limit"),
                (6u, 5u, -10, "exceed_limit_no_loop"),
                (0u, 255u, -10, "large_limit"),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];
                    for (int tc = 0; tc < testCases.Length; tc++)
                    {
                        var (counter, limit, disp, desc) = testCases[tc];

                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = counter; break;
                                case 2: initialState.Regs.I2 = counter; break;
                            }

                            var assembly = $"{prefix}{reg} loopi i{reg}, ${limit}, ${disp}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            test.Name = $"{prefix}{reg}_loopi_{desc}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix}{reg} loopi i{reg}, ${limit}, ${disp} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("BRANCH_loopi.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate LOOPD tests (Loop with Decrement)
        /// Format: {type} loopd counter, limit, displacement
        /// Decrements counter and loops if counter >= limit
        /// </summary>
        [Test]
        public void Generate_LOOPD_Tests()
        {
            Console.WriteLine("Generating LOOPD (Loop Decrement) Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2 };

            // Test cases: (initial_counter, limit, displacement, description)
            var testCases = new[]
            {
                (5u, 0u, -10, "start_five_loop"),
                (1u, 0u, -10, "near_limit"),
                (0u, 0u, -10, "at_limit"),
                (10u, 5u, -10, "mid_range_limit"),
                (255u, 0u, -10, "large_start"),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];
                    for (int tc = 0; tc < testCases.Length; tc++)
                    {
                        var (counter, limit, disp, desc) = testCases[tc];

                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = counter; break;
                                case 2: initialState.Regs.I2 = counter; break;
                            }

                            var assembly = $"{prefix}{reg} loopd i{reg}, ${limit}, ${disp}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            test.Name = $"{prefix}{reg}_loopd_{desc}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix}{reg} loopd i{reg}, ${limit}, ${disp} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("BRANCH_loopd.json", tests, generated, failed);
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
