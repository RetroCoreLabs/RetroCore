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
    /// JSON-driven tests for BRANCH instructions
    /// Tests cover: GO, Conditional branches (IF=GO, IF<>GO, IF<GO, etc.) with BT trap conditions
    ///
    /// Each test validates:
    /// - Register values (before/after)
    /// - Program counter updates
    /// - Status flag changes (Z, S, C, O, BT)
    /// - TRAP conditions: BT (branch trap)
    ///
    /// Phase 2 of comprehensive ND-500 instruction testing
    /// Generated tests: ~20 branch tests with trap coverage
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Branch")]
    [Category("JSON")]
    public class TestND500_Instructions_Branch_JSON
    {
        /// <summary>
        /// Test GO (unconditional branch) operations
        /// Validates: PC updates, displacement handling, BT trap
        /// Coverage: ~4 tests
        /// Test cases: forward jumps, backward jumps (negative displacements may fail in assembler)
        /// </summary>
        [Test]
        [TestCaseSource(nameof(GoTests))]
        public void Test_GO(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        /// <summary>
        /// Test conditional branch operations (IF=GO, IF<>GO, IF<GO, IF<=GO, IF>GO, IF>=GO)
        /// Validates: PC updates based on status flags, branch taken/not taken
        /// Coverage: ~13 tests
        /// Test cases: Z flag, S flag, combinations, branch taken/not taken
        /// </summary>
        [Test]
        [TestCaseSource(nameof(ConditionalBranchTests))]
        public void Test_ConditionalBranch(ND500Test test)
        {
            var result = ND500OpcodeTester.ExecuteTest(test);
            Assert.IsTrue(result.Passed, result.ToString());
        }

        // ====================================================================
        // Test Case Sources - Load JSON files
        // ====================================================================

        // CasesFromFile also turns a NOT-YET-GENERATED corpus into one IGNORED case instead of a
        // failure - see its remarks, and plan item H1.
        public static IEnumerable<TestCaseData> GoTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("branch_go.json"), "GO");

        public static IEnumerable<TestCaseData> ConditionalBranchTests()
            => ND500TestGenerator.CasesFromFile(GetJsonPath("branch_conditional.json"), "ConditionalBranch");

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
