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
    /// JSON-driven tests for Compare instructions (COMP operations)
    /// Tests cover: comp immediate, comp memory operand
    ///
    /// Each test validates:
    /// - Register values (before/after - register unchanged by COMP)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C)
    ///
    /// COMP performs: register - operand (result not stored, only status flags updated)
    /// Phase 5 of comprehensive ND-500 instruction testing
    /// Generated tests: 54+ compare instruction tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Compare")]
    [Category("JSON")]
    public class TestND500_Instructions_Compare_JSON
    {
        /// <summary>
        /// Test COMP immediate operations: tn comp $value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: register unchanged, PC increment, status flags (Z, S, C)
        /// Coverage: ~36 tests
        /// Test cases: equal, greater, less, overflow, underflow, signed edges
        /// </summary>
        [Test]
        [TestCaseSource(nameof(CompImmediateTests))]
        public void Test_COMP_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test COMP memory operand operations: tn comp memory_address
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: register unchanged, PC increment, status flags
        /// Coverage: ~18 tests
        /// Test cases: equal, greater, less
        /// </summary>
        [Test]
        [TestCaseSource(nameof(CompMemoryTests))]
        public void Test_COMP_Memory(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> CompImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("compare_comp_immediate.json"), "CompImmediate");

        public static IEnumerable<TestCaseData> CompMemoryTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("compare_comp_memory.json"), "CompMemory");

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
