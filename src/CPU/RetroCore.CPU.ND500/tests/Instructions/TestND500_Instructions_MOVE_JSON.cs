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
    /// JSON-driven tests for MOVE instructions (data movement operations)
    /// Tests cover: load immediate, load from memory, store to memory
    ///
    /// Phase 2 of comprehensive ND-500 instruction testing
    /// Generated tests: ~184 MOVE instruction tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("MOVE")]
    [Category("JSON")]
    public class TestND500_Instructions_MOVE_JSON
    {
        /// <summary>
        /// Test load immediate operations: tn := immediate_value
        /// Data types: BY, H, W, F, D
        /// Registers: I1-I4
        /// Coverage: ~88 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(LoadImmediateTests))]
        public void Test_MOVE_LoadImmediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test load from memory operations: tn := $address
        /// Data types: BY, H, W
        /// Addresses: 0x2000, 0x3000
        /// Coverage: ~60 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(LoadMemoryTests))]
        public void Test_MOVE_LoadMemory(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test store to memory operations: tn =: $address
        /// Data types: BY, H, W
        /// Addresses: 0x2000, 0x3000
        /// Coverage: ~36 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(StoreMemoryTests))]
        public void Test_MOVE_StoreMemory(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> LoadImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("move_load_immediate.json"), "LoadImmediate");

        public static IEnumerable<TestCaseData> LoadMemoryTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("move_load_memory.json"), "LoadMemory");

        public static IEnumerable<TestCaseData> StoreMemoryTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("move_store_memory.json"), "StoreMemory");

        // ====================================================================
        // Helper Methods
        // ====================================================================

        private static string GetJsonPath(string filename)
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            var jsonPath = Path.Combine(testDir, "Instructions", "JsonTests", filename);

            if (!File.Exists(jsonPath))
            {
                throw new FileNotFoundException(
                    $"JSON test file not found: {jsonPath}\n" +
                    $"Run TestND500_GenerateMoveTests to generate test files first.");
            }

            return jsonPath;
        }
    }
}
