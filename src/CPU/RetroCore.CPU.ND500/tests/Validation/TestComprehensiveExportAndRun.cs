//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;
using RetroCore.CPU.ND500.Tests.Validation.Generators;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Tests that export comprehensive scenarios to JSON and run them against the emulator
    /// </summary>
    [TestFixture]
    // [Explicit] on the WHOLE fixture — this is exhaustive ND-500 CPU-instruction validation
    // (master-JSON generate + execute-all + per-category executes + audits), NOT bus-interface
    // coverage. RunConformanceCorpus runs the entire corpus with no failure limit,
    // each case newing a 16MB machine + CpuND500 → it far exceeds the CI --blame-hang-timeout
    // and hangs the ND500 testhost. We are not changing the CPU during bus-interface work, so
    // this must not run every time (same rationale as TestND500_GenerateComprehensiveTests).
    // Run on demand when the CPU/instruction set changes. NUnit [Explicit] tests cannot be
    // selected via `dotnet test --filter`; use the NUnit console or drop this attribute.
    // NOTE for the test-file sync procedure in nd500x/docs/SYNC-FLOAT-NATIVE-REBASE.md: that doc
    // says to run `dotnet test --filter "Generate_Master_JSON"`, which NO LONGER SELECTS anything
    // because of the [Explicit] below (NUnit excludes explicit tests from filter runs). To
    // regenerate, comment this attribute out, run the filter, then restore it.
    [Explicit("Exhaustive ND-500 CPU-instruction corpus (master JSON, 16MB machine per case) — " +
              "not bus coverage and exceeds the CI hang timeout. Run on demand when the CPU changes.")]
    public class TestComprehensiveExportAndRun
    {
        // Master file as per ND500_TEST_JSON_FORMAT.md documentation
        // The ND500 Conformance Corpus. Renamed from nd500_tests.json - the file is
        // the shared conformance fixture for BOTH emulators, not this project's test
        // data, and the old name said the opposite. nd500x reads the same file under
        // the same name (test/nd500-conformance.json, ctest name "conformance").
        private static readonly string OutputPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nd500-conformance.json");
        private static readonly string InstructionsJsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

        [Test]
        [Category("Export")]
        public void Generate_Master_JSON()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            int count = ComprehensiveTestExporter.GenerateAndExportAll(OutputPath);

            Console.WriteLine($"Exported {count} scenarios to: {OutputPath}");
            Assert.That(File.Exists(OutputPath), Is.True, "Output file should exist");

            var fileInfo = new FileInfo(OutputPath);
            Console.WriteLine($"File size: {fileInfo.Length:N0} bytes");
        }

        [Test]
        [Category("Execute")]
        public void RunConformanceCorpus()
        {
            ExecuteTestsFromJson(maxFailures: 0); // 0 = no limit
        }

        [Test]
        [Category("Execute")]
        public void Execute_Tests_StopAfter10Failures()
        {
            ExecuteTestsFromJson(maxFailures: 10);
        }

        private void ExecuteTestsFromJson(int maxFailures)
        {
            if (!File.Exists(OutputPath))
            {
                Assert.Ignore($"Export file not found. Run Generate_Master_JSON first: {OutputPath}");
                return;
            }

            var tests = ND500TestGenerator.LoadTestsFromFile(OutputPath);
            Console.WriteLine($"Loaded {tests.Length} tests from JSON");
            if (maxFailures > 0)
                Console.WriteLine($"Will stop after {maxFailures} failures\n");
            else
                Console.WriteLine();

            int passed = 0;

            int negativeCorrect = 0;   // negative tests that correctly MISMATCHED
            int failed = 0;
            int skipped = 0;
            var failures = new List<string>();
            bool stoppedEarly = false;

            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];

                try
                {
                    // Skip tests without bytes (should not happen with proper export)
                    if (test.Bytes == null || test.Bytes.Length == 0)
                    {
                        skipped++;
                        continue;
                    }

                    // Execute the test - JSON already has bytes and expected PC
                    var result = ND500OpcodeTester.ExecuteTest(test, i);

                    // NEGATIVE TESTS: a MISMATCH is the CORRECT outcome.
                    //
                    // The corpus deliberately ships a WRONG `final` for ~3,654 cases (marked
                    // isNegativeTest, with negativeTestType and expectedValidationFailure naming the
                    // injected error) to prove the validator can catch it. Comparing them like
                    // ordinary vectors and counting the intended mismatch as a failure is what made
                    // this runner report 3,920 failures when only ~266 were real - the negative
                    // cases were 93% of the total.
                    //
                    // The sibling sweep already had this right and records making the same mistake
                    // first: Nuget/RetroCore.CPU.Microcode.ND5000UC/tests/Nd500xCorpusSweepTests.cs
                    // - "the first run of this sweep counted all 3.6k as diverges".
                    //
                    // So the polarity inverts here, and a negative test that MATCHES is a real
                    // finding: it means the engine reproduces the injected wrong behaviour.
                    if (test.IsNegativeTest)
                    {
                        if (!result.Passed)
                        {
                            negativeCorrect++;
                        }
                        else
                        {
                            failed++;
                            failures.Add(
                                $"[{i}] {test.Name}: NEGATIVE TEST MATCHED - the engine reproduced the "
                                + $"injected wrong final ({test.NegativeTestType}, "
                                + $"{test.ExpectedValidationFailure}). {test.Assembly}");
                        }
                        continue;
                    }

                    if (result.Passed)
                    {
                        passed++;
                    }
                    else
                    {
                        failed++;
                        failures.Add($"[{i}] {test.Name}: {test.Assembly}");
                        for (int e = 0; e < result.Errors.Count && e < 3; e++)
                        {
                            failures.Add($"     {result.Errors[e]}");
                        }

                        // Stop early if we hit the failure limit
                        if (maxFailures > 0 && failed >= maxFailures)
                        {
                            stoppedEarly = true;
                            Console.WriteLine($"\n*** STOPPED after {maxFailures} failures at test {i + 1}/{tests.Length} ***\n");
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    failures.Add($"[{i}] {test.Name}: EXCEPTION - {ex.Message}");

                    if (maxFailures > 0 && failed >= maxFailures)
                    {
                        stoppedEarly = true;
                        Console.WriteLine($"\n*** STOPPED after {maxFailures} failures at test {i + 1}/{tests.Length} ***\n");
                        break;
                    }
                }

                // Progress every 1000 tests
                if ((i + 1) % 1000 == 0)
                {
                    Console.WriteLine($"Progress: {i + 1}/{tests.Length} - Passed: {passed}, Failed: {failed}, Skipped: {skipped}");
                }
            }

            Console.WriteLine($"\n=== RESULTS{(stoppedEarly ? " (STOPPED EARLY)" : "")} ===");
            Console.WriteLine($"Executed: {passed + failed}/{tests.Length}");
            Console.WriteLine($"Passed:   {passed}");
            Console.WriteLine($"Failed:   {failed}");
            Console.WriteLine($"Skipped:  {skipped}");
            Console.WriteLine($"NegativeOK: {negativeCorrect}  (negative tests that correctly mismatched - NOT failures)");
            if (passed + failed > 0)
                Console.WriteLine($"Pass Rate: {(passed * 100.0 / (passed + failed)):F2}%");

            if (failures.Count > 0)
            {
                Console.WriteLine($"\n=== Failures ===");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine(failures[i]);
                }
            }

            // ASSERT. This method used to end after the tally, so the test could not
            // fail however many corpus cases failed - a permanent green that told you
            // nothing. Nothing else covers this: nd500x's test_instruction_validation
            // runs the corpus against the C port only, so without an assertion here
            // NOTHING gated RetroCore's own CPU against the corpus it generates.
            if (failed > 0)
            {
                int show = failures.Count < 5 ? failures.Count : 5;
                var head = new System.Text.StringBuilder();
                for (int i = 0; i < show; i++)
                {
                    head.Append("\n  ");
                    head.Append(failures[i]);
                }
                Assert.Fail(
                    $"{failed} of {passed + failed} executed corpus cases FAILED" +
                    (stoppedEarly ? " (stopped early at the failure limit)" : "") +
                    $"; {passed} passed, {skipped} skipped." +
                    $"\nFirst {show} failure(s):{head}");
            }

            // A run that executes nothing must not look like a clean pass.
            Assert.That(passed + failed, Is.GreaterThan(0),
                "No corpus cases were executed - the file loaded but produced no runnable tests.");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteArithmeticTests()
        {
            ExecuteClassTests("ARITHMETIC");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteLogicalTests()
        {
            ExecuteClassTests("LOGICAL");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteShiftTests()
        {
            ExecuteClassTests("SHIFT");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteCompareTests()
        {
            ExecuteClassTests("COMPARE");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteBranchTests()
        {
            ExecuteClassTests("BRANCH");
        }

        [Test]
        [Category("Execute")]
        public void ExecuteMoveTests()
        {
            ExecuteClassTests("MOVE");
        }

        private void ExecuteClassTests(string instructionClass)
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            RegisterGeneratorForClass(orchestrator, instructionClass);

            var scenarios = orchestrator.GenerateScenariosForClass(instructionClass);
            var tests = ComprehensiveTestExporter.ConvertAll(scenarios);

            Console.WriteLine($"Executing {tests.Count} {instructionClass} tests...\n");

            int passed = 0;
            int failed = 0;
            int skipped = 0;
            var failures = new List<string>();

            for (int i = 0; i < tests.Count; i++)
            {
                var test = tests[i];

                try
                {
                    // Skip tests without bytes (assembly failed during export)
                    if (test.Bytes == null || test.Bytes.Length == 0)
                    {
                        skipped++;
                        continue;
                    }

                    // Execute the test - ConvertAll already populated bytes and PC
                    var result = ND500OpcodeTester.ExecuteTest(test, i);

                    if (result.Passed)
                    {
                        passed++;
                    }
                    else
                    {
                        failed++;
                        if (failures.Count < 50)
                        {
                            failures.Add($"[{i}] {test.Name}: {test.Assembly}");
                            for (int e = 0; e < result.Errors.Count && e < 2; e++)
                            {
                                failures.Add($"     {result.Errors[e]}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    if (failures.Count < 50)
                    {
                        failures.Add($"[{i}] {test.Name}: EXCEPTION - {ex.Message}");
                    }
                }
            }

            Console.WriteLine($"\n=== {instructionClass} RESULTS ===");
            Console.WriteLine($"Total:   {tests.Count}");
            Console.WriteLine($"Passed:  {passed}");
            Console.WriteLine($"Failed:  {failed}");
            Console.WriteLine($"Skipped: {skipped}");

            if (failures.Count > 0)
            {
                Console.WriteLine($"\n=== Failures ===");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine(failures[i]);
                }
            }

            // ASSERT - see the note in ExecuteTestsFromJson. Without this every
            // per-class Execute* test was permanently green.
            if (failed > 0)
            {
                int show = failures.Count < 5 ? failures.Count : 5;
                var head = new System.Text.StringBuilder();
                for (int i = 0; i < show; i++)
                {
                    head.Append("\n  ");
                    head.Append(failures[i]);
                }
                Assert.Fail(
                    $"{instructionClass}: {failed} of {passed + failed} cases FAILED; " +
                    $"{passed} passed, {skipped} skipped." +
                    $"\nFirst {show} failure(s):{head}");
            }

            Assert.That(passed + failed, Is.GreaterThan(0),
                $"{instructionClass}: no cases were executed.");
        }

        private void RegisterGeneratorForClass(ComprehensiveTestOrchestrator orchestrator, string instructionClass)
        {
            switch (instructionClass.ToUpperInvariant())
            {
                case "ARITHMETIC":
                    orchestrator.RegisterGenerator(new ComprehensiveArithmeticGenerator());
                    break;
                case "LOGICAL":
                    orchestrator.RegisterGenerator(new ComprehensiveLogicalGenerator());
                    break;
                case "SHIFT":
                    orchestrator.RegisterGenerator(new ComprehensiveShiftGenerator());
                    break;
                case "COMPARE":
                    orchestrator.RegisterGenerator(new ComprehensiveCompareGenerator());
                    break;
                case "BRANCH":
                    orchestrator.RegisterGenerator(new ComprehensiveBranchGenerator());
                    break;
                case "MOVE":
                    orchestrator.RegisterGenerator(new ComprehensiveMoveGenerator());
                    break;
                case "CALL":
                    orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());
                    break;
                case "CONTROL":
                    orchestrator.RegisterGenerator(new ComprehensiveControlGenerator());
                    break;
                case "BITFIELD":
                    orchestrator.RegisterGenerator(new ComprehensiveBitfieldGenerator());
                    break;
                case "STRING":
                    orchestrator.RegisterGenerator(new ComprehensiveStringGenerator());
                    break;
                case "FLOAT_MATH":
                    orchestrator.RegisterGenerator(new ComprehensiveFloatGenerator());
                    break;
                case "IO":
                    orchestrator.RegisterGenerator(new ComprehensiveIOGenerator());
                    break;
                case "SYSTEM":
                    orchestrator.RegisterGenerator(new ComprehensiveSystemGenerator());
                    break;
            }
        }

        private void RegisterAllGenerators(ComprehensiveTestOrchestrator orchestrator)
        {
            orchestrator.RegisterGenerator(new ComprehensiveArithmeticGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveLogicalGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveShiftGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveCompareGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveBranchGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveMoveGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveControlGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveBitfieldGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveStringGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveFloatGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveIOGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveSystemGenerator());
        }

        /// <summary>
        /// Audit all test scenarios for validation quality issues.
        /// Identifies tests that could pass without truly validating instruction behavior.
        /// </summary>
        [Test]
        [Category("Audit")]
        public void Audit_TestValidation_Quality()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            // Generate all scenarios
            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            RegisterAllGenerators(orchestrator);
            var scenarios = orchestrator.GenerateAllScenarios();

            Console.WriteLine($"Generated {scenarios.Count} scenarios for audit\n");

            // Run the audit
            var auditor = new TestValidationAuditor();
            var report = auditor.Audit(scenarios);

            // Print console summary
            string summary = auditor.GenerateConsoleSummary(report);
            Console.WriteLine(summary);

            // Export detailed report to JSON
            string auditOutputPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "validation_audit_report.json");
            auditor.ExportToJson(report, auditOutputPath);
            Console.WriteLine($"\nDetailed report exported to: {auditOutputPath}");

            // Assert validation coverage threshold
            double coverage = 100.0 * (report.TotalScenarios - report.ScenariosWithIssues) / report.TotalScenarios;
            Console.WriteLine($"\nValidation Coverage: {coverage:F1}%");

            // Currently we expect some issues - this test documents them
            // After fixes, we can increase the threshold
            Assert.That(report.TotalScenarios, Is.GreaterThan(0), "Should have generated scenarios");

            // Report key findings
            if (report.PcOnlyTests > 0)
                Console.WriteLine($"\nWARNING: {report.PcOnlyTests} tests only validate PC (no other registers)");
            if (report.MissingMemoryValidation > 0)
                Console.WriteLine($"WARNING: {report.MissingMemoryValidation} memory-modifying instructions have no memory validation");
            if (report.MissingRegisterValidation > 0)
                Console.WriteLine($"WARNING: {report.MissingRegisterValidation} tests missing expected register validation");
        }

        /// <summary>
        /// Audit only Float instruction tests
        /// </summary>
        [Test]
        [Category("Audit")]
        public void Audit_Float_Validation()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveFloatGenerator());
            var scenarios = orchestrator.GenerateScenariosForClass("FLOAT_MATH");

            Console.WriteLine($"Generated {scenarios.Count} FLOAT_MATH scenarios for audit\n");

            var auditor = new TestValidationAuditor();
            var report = auditor.Audit(scenarios);

            string summary = auditor.GenerateConsoleSummary(report);
            Console.WriteLine(summary);

            // Float tests should validate A/E registers
            Assert.That(report.PcOnlyTests, Is.EqualTo(0),
                $"Float tests should validate A/E registers, but {report.PcOnlyTests} only validate PC");
        }

        /// <summary>
        /// Audit only Move instruction tests
        /// </summary>
        [Test]
        [Category("Audit")]
        public void Audit_Move_Validation()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveMoveGenerator());
            var scenarios = orchestrator.GenerateScenariosForClass("MOVE");

            Console.WriteLine($"Generated {scenarios.Count} MOVE scenarios for audit\n");

            var auditor = new TestValidationAuditor();
            var report = auditor.Audit(scenarios);

            string summary = auditor.GenerateConsoleSummary(report);
            Console.WriteLine(summary);

            // Move tests with memory operations should validate memory
            if (report.MissingMemoryValidation > 0)
            {
                Console.WriteLine($"\nMissing memory validation in {report.MissingMemoryValidation} scenarios");
            }
        }

        /// <summary>
        /// Audit only Call instruction tests
        /// </summary>
        [Test]
        [Category("Audit")]
        public void Audit_Call_Validation()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());
            var scenarios = orchestrator.GenerateScenariosForClass("CALL");

            Console.WriteLine($"Generated {scenarios.Count} CALL scenarios for audit\n");

            var auditor = new TestValidationAuditor();
            var report = auditor.Audit(scenarios);

            string summary = auditor.GenerateConsoleSummary(report);
            Console.WriteLine(summary);

            // Call tests should validate TOS and stack
            if (report.MissingRegisterValidation > 0)
            {
                Console.WriteLine($"\nMissing TOS/stack validation in {report.MissingRegisterValidation} scenarios");
            }
        }

        /// <summary>
        /// Audit only Control instruction tests
        /// </summary>
        [Test]
        [Category("Audit")]
        public void Audit_Control_Validation()
        {
            if (!File.Exists(InstructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveControlGenerator());
            var scenarios = orchestrator.GenerateScenariosForClass("CONTROL");

            Console.WriteLine($"Generated {scenarios.Count} CONTROL scenarios for audit\n");

            var auditor = new TestValidationAuditor();
            var report = auditor.Audit(scenarios);

            string summary = auditor.GenerateConsoleSummary(report);
            Console.WriteLine(summary);

            // Control tests like TSET should validate memory
            if (report.MissingMemoryValidation > 0)
            {
                Console.WriteLine($"\nMissing memory validation in {report.MissingMemoryValidation} scenarios (e.g., TSET)");
            }
        }
    }
}
