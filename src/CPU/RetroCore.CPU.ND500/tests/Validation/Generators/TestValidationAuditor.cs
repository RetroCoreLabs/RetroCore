//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Audits test scenarios for validation quality issues.
    /// Identifies tests that could pass without truly validating instruction behavior.
    /// </summary>
    public class TestValidationAuditor
    {
        /// <summary>
        /// Audit results for a single scenario
        /// </summary>
        public class ScenarioAuditResult
        {
            public string ScenarioId { get; set; }
            public string ScenarioName { get; set; }
            public string Mnemonic { get; set; }
            public string InstructionClass { get; set; }
            public string DataType { get; set; }
            public List<string> Issues { get; set; } = new List<string>();
            public int ExpectedRegisterCount { get; set; }
            public int ExpectedMemoryCount { get; set; }
            public bool IsPcOnly { get; set; }
            public bool HasNoChange { get; set; }
            public bool MissingMemoryValidation { get; set; }
            public bool MissingRegisterValidation { get; set; }
        }

        /// <summary>
        /// Overall audit report
        /// </summary>
        public class AuditReport
        {
            public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
            public int TotalScenarios { get; set; }
            public int ScenariosWithIssues { get; set; }
            public int PcOnlyTests { get; set; }
            public int NoChangeTests { get; set; }
            public int MissingMemoryValidation { get; set; }
            public int MissingRegisterValidation { get; set; }
            public Dictionary<string, ClassAuditSummary> ByClass { get; set; } = new Dictionary<string, ClassAuditSummary>();
            public Dictionary<string, MnemonicAuditSummary> ByMnemonic { get; set; } = new Dictionary<string, MnemonicAuditSummary>();
            public List<ScenarioAuditResult> ProblematicScenarios { get; set; } = new List<ScenarioAuditResult>();
        }

        public class ClassAuditSummary
        {
            public int TotalScenarios { get; set; }
            public int WithIssues { get; set; }
            public int PcOnly { get; set; }
            public int NoMemoryValidation { get; set; }
            public double ValidationCoverage => TotalScenarios > 0 ? 100.0 * (TotalScenarios - WithIssues) / TotalScenarios : 0;
        }

        public class MnemonicAuditSummary
        {
            public string InstructionClass { get; set; }
            public int TotalScenarios { get; set; }
            public int WithIssues { get; set; }
            public List<string> CommonIssues { get; set; } = new List<string>();
        }

        // Instructions that are expected to modify memory
        private static readonly HashSet<string> MemoryModifyingInstructions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Move/Store operations
            "=:", "lput", "bmove", "clrk", "stz",
            // Stack operations
            "call", "calls", "entm", "entd", "entb", "entr",
            // Control operations
            "tset",
            // String operations
            "smove", "sfill",
            // BCD operations
            "padd", "psub", "pmpy", "pdiv", "pshift", "pshiftr", "ppack", "pupack"
        };

        // Instructions that modify special registers
        private static readonly HashSet<string> SpecialRegisterInstructions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b:=", "l:=", "r:=", "p:=", "hl:=", "ll:=", "tha:=", "tos:=",
            "b=:", "l=:", "r=:", "p=:", "hl=:", "ll=:", "tha=:", "tos=:"
        };

        // Instructions that should modify float registers
        private static readonly HashSet<string> FloatInstructions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "+", "-", "*", "/", "abs", "neg", "fconv", "wconv", "dconv",
            "fadd", "fsub", "fmul", "fdiv", "fabs", "fneg",
            "sin", "cos", "tan", "asin", "acos", "atan", "sqrt", "exp", "log", "poly"
        };

        /// <summary>
        /// Audit a list of scenarios and produce a report
        /// </summary>
        public AuditReport Audit(List<ComprehensiveTestScenario> scenarios)
        {
            var report = new AuditReport
            {
                TotalScenarios = scenarios.Count
            };

            foreach (var scenario in scenarios)
            {
                var result = AuditScenario(scenario);

                // Update class summary
                if (!report.ByClass.TryGetValue(scenario.InstructionClass, out var classSummary))
                {
                    classSummary = new ClassAuditSummary();
                    report.ByClass[scenario.InstructionClass] = classSummary;
                }
                classSummary.TotalScenarios++;

                // Update mnemonic summary
                if (!report.ByMnemonic.TryGetValue(scenario.Mnemonic, out var mnemonicSummary))
                {
                    mnemonicSummary = new MnemonicAuditSummary { InstructionClass = scenario.InstructionClass };
                    report.ByMnemonic[scenario.Mnemonic] = mnemonicSummary;
                }
                mnemonicSummary.TotalScenarios++;

                if (result.Issues.Count > 0)
                {
                    report.ScenariosWithIssues++;
                    classSummary.WithIssues++;
                    mnemonicSummary.WithIssues++;

                    // Track common issues per mnemonic
                    foreach (var issue in result.Issues)
                    {
                        if (!mnemonicSummary.CommonIssues.Contains(issue))
                            mnemonicSummary.CommonIssues.Add(issue);
                    }

                    report.ProblematicScenarios.Add(result);
                }

                if (result.IsPcOnly)
                {
                    report.PcOnlyTests++;
                    classSummary.PcOnly++;
                }

                if (result.HasNoChange)
                    report.NoChangeTests++;

                if (result.MissingMemoryValidation)
                {
                    report.MissingMemoryValidation++;
                    classSummary.NoMemoryValidation++;
                }

                if (result.MissingRegisterValidation)
                    report.MissingRegisterValidation++;
            }

            return report;
        }

        /// <summary>
        /// Audit a single scenario
        /// </summary>
        public ScenarioAuditResult AuditScenario(ComprehensiveTestScenario scenario)
        {
            var result = new ScenarioAuditResult
            {
                ScenarioId = scenario.Id ?? scenario.Name,
                ScenarioName = scenario.Name,
                Mnemonic = scenario.Mnemonic,
                InstructionClass = scenario.InstructionClass,
                DataType = scenario.DataType,
                ExpectedRegisterCount = scenario.ExpectedRegisters?.Count ?? 0,
                ExpectedMemoryCount = scenario.ExpectedMemory?.Count ?? 0
            };

            // Skip trap-expecting scenarios - they have different validation requirements
            if (scenario.ExpectedTrap != TrapType.None)
                return result;

            // Check 1: PC-only validation
            if (scenario.ExpectedRegisters != null)
            {
                var nonPcRegisters = scenario.ExpectedRegisters.Keys
                    .Where(k => !k.Equals("pc", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (nonPcRegisters.Count == 0 && scenario.ExpectedRegisters.ContainsKey("pc"))
                {
                    result.IsPcOnly = true;
                    result.Issues.Add("PC_ONLY: Test only validates PC, no other registers");
                }
            }

            // Check 2: No change between initial and expected
            if (scenario.InitialRegisters != null && scenario.ExpectedRegisters != null)
            {
                bool hasChange = false;
                foreach (var kvp in scenario.ExpectedRegisters)
                {
                    if (kvp.Key.Equals("pc", StringComparison.OrdinalIgnoreCase))
                        continue; // PC should change

                    if (scenario.InitialRegisters.TryGetValue(kvp.Key, out uint initialValue))
                    {
                        if (initialValue != kvp.Value)
                        {
                            hasChange = true;
                            break;
                        }
                    }
                    else
                    {
                        hasChange = true; // New register in expected means change
                        break;
                    }
                }

                // Check memory changes too
                if (!hasChange && scenario.ExpectedMemory != null && scenario.ExpectedMemory.Count > 0)
                {
                    foreach (var kvp in scenario.ExpectedMemory)
                    {
                        if (scenario.InitialMemory == null ||
                            !scenario.InitialMemory.TryGetValue(kvp.Key, out uint initialValue) ||
                            initialValue != kvp.Value)
                        {
                            hasChange = true;
                            break;
                        }
                    }
                }

                // Only flag as no-change if it's not a NOOP-type instruction
                if (!hasChange && !IsNoopInstruction(scenario.Mnemonic))
                {
                    result.HasNoChange = true;
                    result.Issues.Add("NO_CHANGE: Initial and expected state are identical (excluding PC)");
                }
            }

            // Check 3: Memory-modifying instruction without memory validation
            if (ShouldValidateMemory(scenario.Mnemonic))
            {
                if (scenario.ExpectedMemory == null || scenario.ExpectedMemory.Count == 0)
                {
                    result.MissingMemoryValidation = true;
                    result.Issues.Add($"MISSING_MEMORY: {scenario.Mnemonic} should modify memory but has no memory validation");
                }
            }

            // Check 4: Special register instruction without register validation
            if (IsSpecialRegisterInstruction(scenario.Mnemonic))
            {
                string expectedReg = GetExpectedRegisterForInstruction(scenario.Mnemonic);
                if (expectedReg != null && scenario.ExpectedRegisters != null)
                {
                    if (!scenario.ExpectedRegisters.ContainsKey(expectedReg))
                    {
                        result.MissingRegisterValidation = true;
                        result.Issues.Add($"MISSING_REG: {scenario.Mnemonic} should validate {expectedReg} register");
                    }
                }
            }

            // Check 5: Float instruction without A/E register validation
            if (IsFloatInstruction(scenario.InstructionClass, scenario.Mnemonic, scenario.DataType))
            {
                bool hasFloatReg = scenario.ExpectedRegisters != null &&
                    (scenario.ExpectedRegisters.ContainsKey("a1") ||
                     scenario.ExpectedRegisters.ContainsKey("a2") ||
                     scenario.ExpectedRegisters.ContainsKey("a3") ||
                     scenario.ExpectedRegisters.ContainsKey("a4") ||
                     scenario.ExpectedRegisters.ContainsKey("e1") ||
                     scenario.ExpectedRegisters.ContainsKey("e2") ||
                     scenario.ExpectedRegisters.ContainsKey("e3") ||
                     scenario.ExpectedRegisters.ContainsKey("e4"));

                if (!hasFloatReg)
                {
                    result.MissingRegisterValidation = true;
                    result.Issues.Add("MISSING_FLOAT_REG: Float operation should validate A/E registers");
                }
            }

            // Check 6: Stack operation without TOS validation
            if (IsStackOperation(scenario.Mnemonic))
            {
                if (scenario.ExpectedRegisters == null || !scenario.ExpectedRegisters.ContainsKey("tos"))
                {
                    result.MissingRegisterValidation = true;
                    result.Issues.Add("MISSING_TOS: Stack operation should validate TOS register");
                }
            }

            return result;
        }

        private bool IsNoopInstruction(string mnemonic)
        {
            return mnemonic.Equals("noop", StringComparison.OrdinalIgnoreCase) ||
                   mnemonic.Equals("nop", StringComparison.OrdinalIgnoreCase);
        }

        private bool ShouldValidateMemory(string mnemonic)
        {
            return MemoryModifyingInstructions.Contains(mnemonic);
        }

        private bool IsSpecialRegisterInstruction(string mnemonic)
        {
            return SpecialRegisterInstructions.Contains(mnemonic);
        }

        private string GetExpectedRegisterForInstruction(string mnemonic)
        {
            if (mnemonic.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                (mnemonic.Contains(":=") || mnemonic.Contains("=:")))
                return "b";
            if (mnemonic.StartsWith("l", StringComparison.OrdinalIgnoreCase) &&
                (mnemonic.Contains(":=") || mnemonic.Contains("=:")))
                return "l";
            if (mnemonic.StartsWith("r", StringComparison.OrdinalIgnoreCase) &&
                (mnemonic.Contains(":=") || mnemonic.Contains("=:")))
                return "r";
            if (mnemonic.StartsWith("p", StringComparison.OrdinalIgnoreCase) &&
                (mnemonic.Contains(":=") || mnemonic.Contains("=:")))
                return "p";
            if (mnemonic.StartsWith("hl", StringComparison.OrdinalIgnoreCase))
                return "hl";
            if (mnemonic.StartsWith("ll", StringComparison.OrdinalIgnoreCase))
                return "ll";
            if (mnemonic.StartsWith("tha", StringComparison.OrdinalIgnoreCase))
                return "tha";
            if (mnemonic.StartsWith("tos", StringComparison.OrdinalIgnoreCase))
                return "tos";
            return null;
        }

        private bool IsFloatInstruction(string instructionClass, string mnemonic, string dataType)
        {
            if (instructionClass.Equals("FLOAT_MATH", StringComparison.OrdinalIgnoreCase))
                return true;

            // Arithmetic with F or D data type
            if ((dataType == "F" || dataType == "D") &&
                (instructionClass.Equals("ARITHMETIC", StringComparison.OrdinalIgnoreCase)))
                return true;

            // Only flag as float instruction if dataType is F/D and mnemonic is a float-capable operator
            if ((dataType == "F" || dataType == "D") && FloatInstructions.Contains(mnemonic))
                return true;

            return false;
        }

        private bool IsStackOperation(string mnemonic)
        {
            var stackOps = new[] { "call", "calls", "ret", "rett", "entm", "entd", "entb", "entr", "push", "pop" };
            return stackOps.Any(op => mnemonic.Equals(op, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Generate a console-friendly summary report
        /// </summary>
        public string GenerateConsoleSummary(AuditReport report)
        {
            var sb = new StringBuilder();

            sb.AppendLine();
            sb.AppendLine("================================================================================");
            sb.AppendLine("                    TEST VALIDATION AUDIT REPORT");
            sb.AppendLine("================================================================================");
            sb.AppendLine();
            sb.AppendLine($"Generated: {report.GeneratedAt:yyyy-MM-dd HH:mm:ss} UTC");
            sb.AppendLine();

            sb.AppendLine("--- OVERALL STATISTICS ---");
            sb.AppendLine($"Total Scenarios:              {report.TotalScenarios,8}");
            sb.AppendLine($"Scenarios with Issues:        {report.ScenariosWithIssues,8} ({100.0 * report.ScenariosWithIssues / report.TotalScenarios:F1}%)");
            sb.AppendLine($"PC-Only Tests:                {report.PcOnlyTests,8}");
            sb.AppendLine($"No-Change Tests:              {report.NoChangeTests,8}");
            sb.AppendLine($"Missing Memory Validation:    {report.MissingMemoryValidation,8}");
            sb.AppendLine($"Missing Register Validation:  {report.MissingRegisterValidation,8}");
            sb.AppendLine();

            sb.AppendLine("--- BY INSTRUCTION CLASS ---");
            sb.AppendLine($"{"Class",-20} {"Total",8} {"Issues",8} {"PC-Only",8} {"NoMem",8} {"Coverage",10}");
            sb.AppendLine(new string('-', 70));

            foreach (var kvp in report.ByClass.OrderByDescending(x => x.Value.WithIssues))
            {
                var summary = kvp.Value;
                sb.AppendLine($"{kvp.Key,-20} {summary.TotalScenarios,8} {summary.WithIssues,8} {summary.PcOnly,8} {summary.NoMemoryValidation,8} {summary.ValidationCoverage,9:F1}%");
            }
            sb.AppendLine();

            // Show top problematic mnemonics
            sb.AppendLine("--- TOP 20 PROBLEMATIC MNEMONICS ---");
            sb.AppendLine($"{"Mnemonic",-15} {"Class",-15} {"Total",6} {"Issues",6} {"Issue Types"}");
            sb.AppendLine(new string('-', 80));

            foreach (var kvp in report.ByMnemonic
                .Where(x => x.Value.WithIssues > 0)
                .OrderByDescending(x => x.Value.WithIssues)
                .Take(20))
            {
                var summary = kvp.Value;
                string issues = string.Join(", ", summary.CommonIssues.Select(i => i.Split(':')[0]));
                sb.AppendLine($"{kvp.Key,-15} {summary.InstructionClass,-15} {summary.TotalScenarios,6} {summary.WithIssues,6} {issues}");
            }
            sb.AppendLine();

            sb.AppendLine("================================================================================");
            sb.AppendLine($"VALIDATION COVERAGE: {100.0 * (report.TotalScenarios - report.ScenariosWithIssues) / report.TotalScenarios:F1}%");
            sb.AppendLine("================================================================================");

            return sb.ToString();
        }

        /// <summary>
        /// Export full audit report to JSON
        /// </summary>
        public void ExportToJson(AuditReport report, string outputPath)
        {
            var json = JsonConvert.SerializeObject(report, Formatting.Indented, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });
            File.WriteAllText(outputPath, json);
        }
    }
}
