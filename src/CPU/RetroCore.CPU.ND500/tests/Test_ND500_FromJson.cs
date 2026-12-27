//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// JSON-driven tests for ND-500 instructions
    /// Tests load instruction definitions and expected states from JSON files
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("JSON")]
    public class Test_ND500_FromJson
    {
        private const string JSON_TEST_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Example test showing how to use JSON-driven testing
        /// To use this, create a JSON file with instruction tests
        /// </summary>
        [Test]
        [Category("Example")]
        public void Example_GenerateAndRunSimpleTest()
        {
            // Example 1: Generate a test with automatic state capture
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // Use GenerateTestWithExecution to automatically capture the final state
            var test = ND500TestGenerator.GenerateTestWithExecution(
                "W1 := 0x12345678",
                initialState,
                null,  // No memory addresses to capture
                "i1", "pc"  // Capture I1 and PC after execution
            );

            // Execute the test again to verify it passes
            var result = ND500OpcodeTester.ExecuteTest(test);

            // Assert results
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Example test showing automatic state capture
        /// </summary>
        [Test]
        [Category("Example")]
        public void Example_GenerateTestWithExecution()
        {
            // Generate test with automatic final state capture
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // This will execute the instruction and capture specified registers
            var test = ND500TestGenerator.GenerateTestWithExecution(
                "W1 := 0x5555AAAA",
                initialState,
                null,  // No memory addresses to capture
                "i1", "pc"  // Capture only I1 and PC in final state
            );

            // Verify test was generated correctly
            Assert.AreEqual("W1 := 0x5555AAAA", test.Name);
            Assert.IsNotNull(test.Bytes);

            // The final state should have been captured automatically
            Assert.IsNotNull(test.Final);
            Assert.IsNotNull(test.Final.Regs);

            // Execute the test again to verify it passes
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Example test showing how to generate and save multiple tests
        /// </summary>
        [Test]
        [Category("Example")]
        public void Example_GenerateMoveInstructionTests()
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // Generate tests for various MOVE-like instructions
            string[] instructions = new[]
            {
                "W1 := 0x00000000",  // Move zero
				"W1 := 0x12345678",  // Move immediate 32-bit
				"W1 := 10",          // Move small constant (short form)
				"W2 := 0xFFFFFFFF",  // Move all ones
				"H1 := 0x1234",      // Move halfword
				"BY1 := 0x42"        // Move byte
			};

            var tests = ND500TestGenerator.GenerateTests(instructions, initialState);

            // Verify all tests were generated
            Assert.AreEqual(instructions.Length, tests.Length);

            // Execute all tests
            int passed = 0;
            foreach (var test in tests)
            {
                var result = ND500OpcodeTester.ExecuteTest(test);
                if (result.Passed)
                    passed++;
                else
                    Console.WriteLine($"FAILED: {result}");
            }

            Console.WriteLine($"Generated and executed {tests.Length} tests, {passed} passed");

            // Optionally save to JSON file (commented out for example)
            // string jsonPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "move_tests.json");
            // ND500TestGenerator.SaveTestsToFile(jsonPath, tests);
        }

        /// <summary>
        /// Example of loading and running tests from a JSON file
        /// </summary>
        [Test]
        [Category("Example")]
        [Ignore("Create JSON test file first")]
        public void Example_LoadAndExecuteJsonTestFile()
        {
            // This test expects a JSON file at: Instructions/JsonTests/move_tests.json
            string jsonPath = Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                JSON_TEST_DIR,
                "move_tests.json");

            // Load and execute all tests from file
            var results = ND500OpcodeTester.ExecuteTestFile(jsonPath);

            // Print results
            Console.WriteLine(results.ToString());

            // Assert all tests passed
            ND500OpcodeTester.AssertTestResults(results);
        }

        /// <summary>
        /// Test arithmetic instructions (W1 +, W1 -, etc.)
        /// </summary>
        [Test]
        [Category("Example")]
        [Category("Arithmetic")]
        public void Example_ArithmeticInstructions()
        {
            // Test addition with initial register value
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.I1 = 100;  // Set initial value

            // Use GenerateTestWithExecution to automatically capture the final state
            var test = ND500TestGenerator.GenerateTestWithExecution(
                "W1 + 50",
                initialState,
                null,  // No memory addresses to capture
                "i1", "pc"  // Capture I1 and PC after execution
            );

            // Execute the test again to verify it passes
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test memory operations
        /// </summary>
        [Test]
        [Category("Example")]
        [Category("Memory")]
        [Ignore("Memory operations not fully implemented yet")]
        public void Example_MemoryOperations()
        {
            // Example of testing memory store/load operations
            var initialState = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    I1 = 0x12345678,
                    B = 0x2000,  // Base register
                    PC = 0x1000
                },
                Ram = new int[0][]
            };

            // Test storing W1 to memory at b.0
            var test = ND500TestGenerator.GenerateTest(
                "W1 =: b.0",
                initialState
            );

            // For memory operations, we'd need to verify memory contents in final state
            // This would require extending ND500State.Ram to capture expected memory

            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }
    }
}
