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
    /// JSON-driven tests for TEST instruction
    /// Tests cover: test immediate, test memory operand
    ///
    /// Each test validates:
    /// - Status flag changes (Z, S, C)
    /// - Program counter updates
    ///
    /// TEST performs: value - 0 (tests if value is zero, only status flags updated)
    /// Phase 6 of comprehensive ND-500 instruction testing
    /// Generated tests: 54+ TEST instruction tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Compare")]
    [Category("JSON")]
    public class TestND500_Instructions_Test_JSON
    {
        /// <summary>
        /// Test TEST immediate operations: t test $value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: status flags (Z, S, C), PC increment
        /// Coverage: ~36 tests
        /// Test cases: zero, positive, sign bit set, all bits set, patterns
        /// </summary>
        [Test]
        [TestCaseSource(nameof(TestImmediateTests))]
        public void Test_TEST_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test TEST memory operand operations: t test memory_address
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: status flags, PC increment
        /// Coverage: ~18 tests
        /// Test cases: zero, positive, sign bit
        /// </summary>
        [Test]
        [TestCaseSource(nameof(TestMemoryTests))]
        public void Test_TEST_Memory(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> TestImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("compare_test_immediate.json"), "TestImmediate");

        public static IEnumerable<TestCaseData> TestMemoryTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("compare_test_memory.json"), "TestMemory");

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
