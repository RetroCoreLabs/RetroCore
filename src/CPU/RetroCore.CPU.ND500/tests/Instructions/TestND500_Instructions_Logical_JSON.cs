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
    /// JSON-driven tests for Logical instructions (AND, OR, XOR, INV operations)
    /// Tests cover: and immediate, or immediate, xor immediate, inv, invc
    ///
    /// Each test validates:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes
    /// - Memory state (if applicable)
    ///
    /// Phase 4 of comprehensive ND-500 instruction testing
    /// Generated tests: ~80+ logical instruction tests
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Logical")]
    [Category("JSON")]
    public class TestND500_Instructions_Logical_JSON
    {
        /// <summary>
        /// Test AND immediate operations: tn and immediate_value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: result value, PC increment, status flags
        /// Coverage: ~24 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(AndImmediateTests))]
        public void Test_AND_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test OR immediate operations: tn or immediate_value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: result value, PC increment, status flags
        /// Coverage: ~24 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(OrImmediateTests))]
        public void Test_OR_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test XOR immediate operations: tn xor immediate_value
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: result value, PC increment, status flags
        /// Coverage: ~24 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(XorImmediateTests))]
        public void Test_XOR_Immediate(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test INV (invert/NOT) operations: tn inv
        /// Data types: BY, H, W
        /// Registers: I1-I2
        /// Validates: inverted value, PC increment, status flags
        /// Coverage: ~30 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(InvTests))]
        public void Test_INV(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test INVC (invert with carry) operations: Wn invc
        /// Data types: W only
        /// Registers: I1-I2
        /// Validates: inverted value with carry, PC increment, status flags
        /// Coverage: ~10 tests
        /// </summary>
        [Test]
        [TestCaseSource(nameof(InvcTests))]
        public void Test_INVC(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> AndImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("logical_and_immediate.json"), "AndImmediate");

        public static IEnumerable<TestCaseData> OrImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("logical_or_immediate.json"), "OrImmediate");

        public static IEnumerable<TestCaseData> XorImmediateTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("logical_xor_immediate.json"), "XorImmediate");

        public static IEnumerable<TestCaseData> InvTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("logical_inv.json"), "Inv");

        public static IEnumerable<TestCaseData> InvcTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("logical_invc.json"), "Invc");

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
