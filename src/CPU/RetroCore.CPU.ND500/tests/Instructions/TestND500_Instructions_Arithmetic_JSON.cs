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
    /// JSON-driven tests for Arithmetic instructions (ADD, SUB operations)
    /// Tests cover: add immediate, add memory, sub immediate
    ///
    /// Phase 3 of comprehensive ND-500 instruction testing
    /// Generated tests: ~66 arithmetic instruction tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Arithmetic")]
    [Category("JSON")]
    public class TestND500_Instructions_Arithmetic_JSON
    {
        /// <summary>
        /// Test ADD immediate operations: tn + immediate_value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Coverage: ~24 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(AddImmediateTests))]
        public void Test_ADD_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test ADD from memory operations: tn + $address
        /// Data types: BY, H, W
        /// Addresses: 0x2000, 0x3000
        /// Coverage: ~24 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(AddMemoryTests))]
        public void Test_ADD_Memory(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test SUB immediate operations: tn - immediate_value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Coverage: ~18 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(SubImmediateTests))]
        public void Test_SUB_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> AddImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_add_immediate.json"), "AddImmediate");

        public static IEnumerable<TestCaseData> AddMemoryTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_add_memory.json"), "AddMemory");

        public static IEnumerable<TestCaseData> SubImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_sub_immediate.json"), "SubImmediate");

        // ====================================================================
        // Helper Methods
        // ====================================================================

        private static string GetJsonPath(string filename)
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, "Instructions", "JsonTests", filename);
        }
    }
}
