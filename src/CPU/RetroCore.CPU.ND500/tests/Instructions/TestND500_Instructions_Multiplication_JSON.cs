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
    /// JSON-driven tests for MULTIPLICATION instructions
    /// Tests cover: MULTIPLY (*) with TRAP conditions
    ///
    /// Each test validates:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O)
    /// - TRAP conditions: O (overflow)
    ///
    /// Phase 10 of comprehensive ND-500 instruction testing
    /// Generated tests: 48 multiplication tests with trap coverage
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Arithmetic")]
    [Category("Multiplication")]
    [Category("JSON")]
    public class TestND500_Instructions_Multiplication_JSON
    {
        /// <summary>
        /// Test MULTIPLY (*) operations: Rn * operand -> Rn
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: product, PC increment, status flags (Z, S, O)
        /// Coverage: ~48 tests
        /// Test cases: normal multiplication, zero operands, overflow conditions, negative operands
        /// </summary>
        [Test]
        [TestCaseSource(nameof(MultiplyTests))]
        public void Test_MULTIPLY(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> MultiplyTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_multiply.json"), "Multiply");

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
