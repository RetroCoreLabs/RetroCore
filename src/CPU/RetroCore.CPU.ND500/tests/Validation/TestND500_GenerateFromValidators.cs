//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Test that generates JSON test files from InstructionValidatorRegistry scenarios.
    ///
    /// This uses the explicit test scenarios defined in InstructionValidatorRegistry
    /// (with known initial states and expected final states) to create JSON test files
    /// that can later be used to verify instruction execution correctness.
    ///
    /// Workflow:
    /// 1. Run Generate_Master_JSON() to create nd500-conformance.json
    /// 2. Run RunConformanceCorpus() to validate against CPU emulator
    /// 3. The JSON file can also be used by C test runners for cross-validation
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Validation")]
    public class TestND500_GenerateFromValidators
    {
        /// <summary>
        /// Master JSON file name - one file with ALL test scenarios
        /// Output to Validation folder alongside documentation
        /// </summary>
        private const string MASTER_JSON_FILE = "nd500_tests.json";

        /// <summary>
        /// Generate JSON tests from all validators that have scenarios defined.
        /// These are the "golden" tests with explicit expected results.
        /// </summary>
        [Test]
        public void Generate_JSON_From_All_Validator_Scenarios()
        {
            Console.WriteLine("Generating JSON tests from InstructionValidatorRegistry...\n");

            // Get all tests from validators
            var tests = ND500TestGenerator.GenerateTestsFromValidators();

            Console.WriteLine($"Generated {tests.Length} tests from validator scenarios\n");

            if (tests.Length == 0)
            {
                Console.WriteLine("WARNING: No validator scenarios found!");
                Console.WriteLine("Add scenarios to InstructionValidatorRegistry to generate tests.");
                Assert.Warn("No validator scenarios defined yet");
                return;
            }

            // List the tests generated
            Console.WriteLine("Tests generated:");
            for (int i = 0; i < tests.Length; i++)
            {
                Console.WriteLine($"  {i + 1}. {tests[i].Name}");
            }

            // Save to JSON in Validation folder
            var outputPath = Path.Combine(GetValidationFolder(), "validator_scenarios.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests);

            Console.WriteLine($"\nSaved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length} bytes");

            Assert.That(tests.Length, Is.GreaterThan(0), "Should generate at least 1 test");
        }

        /// <summary>
        /// Generate JSON tests filtered by instruction class.
        /// </summary>
        [Test]
        [TestCase("ARITHMETIC", new[] { "+", "-", "*", "/", "neg", "abs", "incr", "decr" })]
        [TestCase("SHIFT", new[] { "shl", "shr" })]
        [TestCase("LOGICAL", new[] { "and", "or", "xor" })]
        [TestCase("COMPARE", new[] { "comp" })]
        [TestCase("MOVE", new[] { ":=", "=:" })]
        public void Generate_JSON_By_Class(string className, string[] mnemonics)
        {
            Console.WriteLine($"Generating JSON tests for {className} class...\n");

            var tests = ND500TestGenerator.GenerateTestsFromValidators(mnemonics);

            Console.WriteLine($"Generated {tests.Length} tests for {className}\n");

            if (tests.Length == 0)
            {
                Console.WriteLine($"No scenarios defined for {className} mnemonics");
                Assert.Pass($"No scenarios for {className} yet");
                return;
            }

            // List the tests
            for (int i = 0; i < tests.Length; i++)
            {
                Console.WriteLine($"  {tests[i].Name}");
            }

            // Save to class-specific JSON in Validation folder
            var outputPath = Path.Combine(GetValidationFolder(), $"validator_{className.ToLower()}.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests);

            Console.WriteLine($"\nSaved to: {outputPath}");

            Assert.That(tests.Length, Is.GreaterThan(0));
        }

        /// <summary>
        /// Report coverage of validator scenarios vs total instruction families.
        /// </summary>
        [Test]
        public void Report_Validator_Scenario_Statistics()
        {
            Console.WriteLine("=== Validator Scenario Statistics ===\n");

            var allValidators = InstructionValidatorRegistry.GetAllValidators();

            int totalValidators = 0;
            int withScenarios = 0;
            int totalScenarios = 0;

            Console.WriteLine("Validators with scenarios:");
            Console.WriteLine("--------------------------");

            foreach (var validator in allValidators)
            {
                totalValidators++;

                if (validator.Scenarios != null && validator.Scenarios.Count > 0)
                {
                    withScenarios++;
                    totalScenarios += validator.Scenarios.Count;

                    Console.WriteLine($"  {validator.Mnemonic} ({validator.InstructionClass}): {validator.Scenarios.Count} scenario(s)");

                    for (int i = 0; i < validator.Scenarios.Count; i++)
                    {
                        var scenario = validator.Scenarios[i];
                        Console.WriteLine($"    - {scenario.Name}: {scenario.Assembly}");
                    }
                }
            }

            Console.WriteLine($"\n--------------------------");
            Console.WriteLine($"Total validators:      {totalValidators}");
            Console.WriteLine($"With scenarios:        {withScenarios}");
            Console.WriteLine($"Total scenarios:       {totalScenarios}");
            Console.WriteLine($"Coverage:              {(double)withScenarios / totalValidators * 100:F1}%");

            Assert.Pass($"Coverage: {withScenarios}/{totalValidators} validators have {totalScenarios} scenarios");
        }

        /// <summary>
        /// Get the Validation source folder path (where this file lives)
        /// </summary>
        private string GetValidationFolder()
        {
            // Get the source folder path - this file is in Validation folder
            // We use the assembly location and navigate to the source
            var assemblyPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var binDir = Path.GetDirectoryName(assemblyPath);

            // Navigate from bin/Debug/net10.0 up to project root, then to Validation
            var projectRoot = Path.GetFullPath(Path.Combine(binDir, "..", "..", ".."));
            return TestContext.CurrentContext.WorkDirectory; // not the source folder: a test leaves nothing there
        }

        /// <summary>
        /// Execute all tests from in-memory generated scenarios.
        /// This runs tests against the C# CPU emulator without loading from file.
        /// </summary>
        [Test]
        public void Execute_Validator_Scenarios_From_JSON()
        {
            // First generate the JSON file
            var tests = ND500TestGenerator.GenerateTestsFromValidators();

            if (tests.Length == 0)
            {
                Assert.Warn("No validator scenarios to execute");
                return;
            }

            Console.WriteLine($"Executing {tests.Length} tests from validator scenarios...\n");

            int passed = 0;
            int failed = 0;

            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];
                var result = ND500OpcodeTester.ExecuteTest(test);

                if (result.Passed)
                {
                    passed++;
                    Console.WriteLine($"  [PASS] {test.Name}");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"  [FAIL] {test.Name}");
                    Console.WriteLine($"         {result}");
                }
            }

            Console.WriteLine($"\n========================================");
            Console.WriteLine($"Results: {passed} passed, {failed} failed");
            Console.WriteLine($"========================================");

            Assert.That(failed, Is.EqualTo(0), $"{failed} tests failed out of {tests.Length}");
        }

        #region Master JSON File Workflow

        /// <summary>
        /// Get the path to the master JSON test file.
        /// Located in the Validation source folder alongside documentation.
        /// </summary>
        private string GetMasterJsonPath()
        {
            return Path.Combine(GetValidationFolder(), MASTER_JSON_FILE);
        }

        /// <summary>
        /// DEPRECATED: Use TestComprehensiveExportAndRun.Generate_Master_JSON instead.
        /// This generates only validator-based scenarios (small subset).
        /// </summary>
        [Test]
        [Category("Generate")]
        [Ignore("Use TestComprehensiveExportAndRun.Generate_Master_JSON instead")]
        public void Generate_Validator_Tests_JSON()
        {
            Console.WriteLine("=== Generating Master JSON Test File ===\n");

            // Generate all tests from validators
            var tests = ND500TestGenerator.GenerateTestsFromValidators();

            if (tests.Length == 0)
            {
                Console.WriteLine("ERROR: No validator scenarios found!");
                Console.WriteLine("Add scenarios to InstructionValidatorRegistry first.");
                Assert.Fail("No validator scenarios defined");
                return;
            }

            // Save to master JSON file
            var outputPath = GetMasterJsonPath();
            ND500TestGenerator.SaveTestsToFile(outputPath, tests);

            // Report what was generated
            Console.WriteLine($"Generated {tests.Length} test scenarios:\n");

            // Group by instruction class for nice output
            string currentClass = null;
            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];
                // Extract mnemonic from test name (format: "mnemonic_scenario")
                string mnemonic = test.Name;
                int underscoreIdx = mnemonic.IndexOf('_');
                if (underscoreIdx > 0)
                    mnemonic = mnemonic.Substring(0, underscoreIdx);

                Console.WriteLine($"  {i + 1,3}. {test.Name,-30} [{test.Bytes.Length} bytes]");
            }

            var fileInfo = new FileInfo(outputPath);
            Console.WriteLine($"\n========================================");
            Console.WriteLine($"Master JSON file: {outputPath}");
            Console.WriteLine($"File size: {fileInfo.Length:N0} bytes");
            Console.WriteLine($"Total tests: {tests.Length}");
            Console.WriteLine($"========================================");

            Assert.That(tests.Length, Is.GreaterThan(0), "Should generate at least 1 test");
            Assert.That(File.Exists(outputPath), Is.True, "JSON file should exist");
        }

        /// <summary>
        /// DEPRECATED: Use TestComprehensiveExportAndRun.RunConformanceCorpus instead.
        /// </summary>
        [Test]
        [Category("Execute")]
        [Ignore("Use TestComprehensiveExportAndRun.RunConformanceCorpus instead")]
        public void Execute_Validator_Tests_From_JSON()
        {
            var jsonPath = GetMasterJsonPath();

            if (!File.Exists(jsonPath))
            {
                Console.WriteLine($"Master JSON file not found: {jsonPath}");
                Console.WriteLine("Run Generate_Master_JSON() first to create the test file.");
                Assert.Inconclusive("Master JSON file not found. Run Generate_Master_JSON first.");
                return;
            }

            Console.WriteLine($"=== Executing Tests from Master JSON ===\n");
            Console.WriteLine($"Loading: {jsonPath}\n");

            // Load tests from JSON file
            ND500Test[] tests;
            try
            {
                tests = ND500TestGenerator.LoadTestsFromFile(jsonPath);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Failed to load JSON file: {ex.Message}");
                return;
            }

            Console.WriteLine($"Loaded {tests.Length} tests from JSON file.\n");
            Console.WriteLine("Executing tests...\n");

            int passed = 0;
            int failed = 0;

            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];
                var result = ND500OpcodeTester.ExecuteTest(test, i);

                if (result.Passed)
                {
                    passed++;
                    Console.WriteLine($"  [{i + 1,3}] PASS: {test.Name}");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"  [{i + 1,3}] FAIL: {test.Name}");
                    // Show detailed errors
                    for (int j = 0; j < result.Errors.Count; j++)
                    {
                        Console.WriteLine($"         - {result.Errors[j]}");
                    }
                }
            }

            Console.WriteLine($"\n========================================");
            Console.WriteLine($"Results: {passed} passed, {failed} failed, {tests.Length} total");
            Console.WriteLine($"Pass rate: {(double)passed / tests.Length * 100:F1}%");
            Console.WriteLine($"========================================");

            Assert.That(failed, Is.EqualTo(0), $"{failed} tests failed out of {tests.Length}");
        }

        /// <summary>
        /// Combined: Generate AND Execute in one test.
        /// Useful for CI/CD pipelines.
        /// </summary>
        [Test]
        [Category("Generate")]
        [Category("Execute")]
        public void Generate_And_Execute_Master_JSON()
        {
            // Step 1: Generate
            Console.WriteLine("=== Step 1: Generating Master JSON ===\n");

            var tests = ND500TestGenerator.GenerateTestsFromValidators();

            if (tests.Length == 0)
            {
                Assert.Fail("No validator scenarios defined");
                return;
            }

            var outputPath = GetMasterJsonPath();
            ND500TestGenerator.SaveTestsToFile(outputPath, tests);
            Console.WriteLine($"Generated {tests.Length} tests to: {outputPath}\n");

            // Step 2: Execute (load from file to verify round-trip)
            Console.WriteLine("=== Step 2: Executing from JSON ===\n");

            var loadedTests = ND500TestGenerator.LoadTestsFromFile(outputPath);
            Console.WriteLine($"Loaded {loadedTests.Length} tests from JSON.\n");

            int passed = 0;
            int failed = 0;

            for (int i = 0; i < loadedTests.Length; i++)
            {
                var test = loadedTests[i];
                var result = ND500OpcodeTester.ExecuteTest(test, i);

                if (result.Passed)
                {
                    passed++;
                    Console.WriteLine($"  [PASS] {test.Name}");
                }
                else
                {
                    failed++;
                    Console.WriteLine($"  [FAIL] {test.Name}");
                    for (int j = 0; j < result.Errors.Count; j++)
                    {
                        Console.WriteLine($"         - {result.Errors[j]}");
                    }
                }
            }

            Console.WriteLine($"\n========================================");
            Console.WriteLine($"Results: {passed}/{loadedTests.Length} passed");
            Console.WriteLine($"JSON file: {outputPath}");
            Console.WriteLine($"========================================");

            Assert.That(failed, Is.EqualTo(0), $"{failed} tests failed out of {loadedTests.Length}");
        }

        #endregion
    }
}
