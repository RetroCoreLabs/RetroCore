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
    /// JSON-driven tests for unary arithmetic instructions
    /// Tests cover: NEG (negate), ABS (absolute value)
    ///
    /// Each test validates:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O)
    ///
    /// Phase 7 of comprehensive ND-500 instruction testing
    /// Generated tests: 72+ unary arithmetic tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Arithmetic")]
    [Category("JSON")]
    public class TestND500_Instructions_ArithmeticUnary_JSON
    {
        /// <summary>
        /// Test NEG (negate) operations: tn neg
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: negated value, PC increment, status flags (Z, S, C, O)
        /// Coverage: ~36 tests
        /// Test cases: zero, positive, max positive, min negative (overflow), -1, patterns
        /// </summary>
        [Test]
        [TestCaseSource(nameof(NegTests))]
        public void Test_NEG(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test ABS (absolute value) operations: tn abs
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: absolute value, PC increment, status flags
        /// Coverage: ~36 tests
        /// Test cases: zero, positive, max positive, min negative (overflow), -1, patterns
        /// </summary>
        [Test]
        [TestCaseSource(nameof(AbsTests))]
        public void Test_ABS(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile does what the bodies here used to do, and additionally turns a
        // NOT-YET-GENERATED corpus file into one IGNORED case instead of a failure - see its
        // remarks, and plan item H1. A fresh checkout has no JSON corpus until a generator
        // fixture has run, and that is a setup condition, not a CPU defect.
        public static IEnumerable<TestCaseData> NegTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_neg.json"), "Neg");

        public static IEnumerable<TestCaseData> AbsTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("arithmetic_abs.json"), "Abs");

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
