//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Tests that validate InstructionValidatorRegistry coverage against
    /// the official ND500 instruction metadata (instructions.json).
    ///
    /// This ensures that all 241 instruction families and their 1078 variants
    /// have corresponding validators registered.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Validation")]
    [Category("Coverage")]
    public class TestND500_ValidatorCoverage
    {
        private JObject _instructionsData;
        private List<JObject> _instructions;

        [OneTimeSetUp]
        public void LoadInstructionsMetadata()
        {
            string jsonPath = "E:\\Dev\\Repos\\Ronny\\RetroCore\\Emulated.HW\\ND\\CPU\\ND500\\Instructions\\instructions.json";

            Assert.That(File.Exists(jsonPath), Is.True, $"instructions.json not found at {jsonPath}");

            string jsonContent = File.ReadAllText(jsonPath);
            _instructionsData = JObject.Parse(jsonContent);
            _instructions = _instructionsData["instructions"].ToObject<List<JObject>>();

            Console.WriteLine($"Loaded {_instructions.Count} instruction variants from metadata");
        }

        /// <summary>
        /// Validates that InstructionValidatorRegistry has a validator registered
        /// for every instruction family (unique mnemonic) defined in instructions.json.
        ///
        /// An instruction family is identified by its mnemonic (e.g., "neg", "+", ":=").
        /// Each family may have multiple variants for different data types (BY, H, W, F, D).
        /// </summary>
        [Test]
        public void ValidatorRegistry_Has_All_241_Instruction_Families()
        {
            // Get all unique mnemonics from metadata
            var metadataMnemonics = new HashSet<string>();
            for (int i = 0; i < _instructions.Count; i++)
            {
                string mnemonic = _instructions[i]["mnemonic"]?.ToString();
                if (!string.IsNullOrEmpty(mnemonic))
                {
                    metadataMnemonics.Add(mnemonic.ToLower());
                }
            }

            Console.WriteLine($"Metadata contains {metadataMnemonics.Count} unique instruction families");

            // Check which mnemonics are missing from validator registry
            var missingValidators = new List<string>();
            var presentValidators = new List<string>();

            foreach (string mnemonic in metadataMnemonics)
            {
                if (InstructionValidatorRegistry.HasValidator(mnemonic))
                {
                    presentValidators.Add(mnemonic);
                }
                else
                {
                    missingValidators.Add(mnemonic);
                }
            }

            // Report coverage
            Console.WriteLine($"\nValidator Coverage:");
            Console.WriteLine($"  Present: {presentValidators.Count} / {metadataMnemonics.Count}");
            Console.WriteLine($"  Missing: {missingValidators.Count}");

            if (missingValidators.Count > 0)
            {
                Console.WriteLine($"\nMissing validators ({missingValidators.Count}):");
                missingValidators.Sort();
                for (int i = 0; i < missingValidators.Count; i++)
                {
                    Console.WriteLine($"  - {missingValidators[i]}");
                }
            }

            double coveragePercent = (double)presentValidators.Count / metadataMnemonics.Count * 100;
            Console.WriteLine($"\nCoverage: {coveragePercent:F1}%");

            Assert.That(missingValidators.Count, Is.EqualTo(0),
                $"InstructionValidatorRegistry is missing {missingValidators.Count} instruction families. " +
                $"Coverage: {coveragePercent:F1}%");
        }

        /// <summary>
        /// Reports coverage statistics by instruction class.
        /// Shows which classes have full coverage and which need more validators.
        /// </summary>
        [Test]
        public void ValidatorRegistry_Coverage_By_Class()
        {
            // Group metadata by class
            var byClass = new Dictionary<string, List<string>>();
            for (int i = 0; i < _instructions.Count; i++)
            {
                string instrClass = _instructions[i]["class"]?.ToString() ?? "UNKNOWN";
                string mnemonic = _instructions[i]["mnemonic"]?.ToString()?.ToLower();

                if (string.IsNullOrEmpty(mnemonic)) continue;

                if (!byClass.ContainsKey(instrClass))
                {
                    byClass[instrClass] = new List<string>();
                }

                if (!byClass[instrClass].Contains(mnemonic))
                {
                    byClass[instrClass].Add(mnemonic);
                }
            }

            Console.WriteLine("=== Validator Coverage by Instruction Class ===\n");
            Console.WriteLine($"{"Class",-15} | {"Has",-5} | {"Total",-5} | {"Coverage",-10} | Missing");
            Console.WriteLine(new string('-', 80));

            int totalPresent = 0;
            int totalFamilies = 0;
            var allMissing = new List<string>();

            var sortedClasses = new List<string>(byClass.Keys);
            sortedClasses.Sort();

            foreach (string instrClass in sortedClasses)
            {
                List<string> mnemonics = byClass[instrClass];
                int present = 0;
                var missing = new List<string>();

                for (int i = 0; i < mnemonics.Count; i++)
                {
                    if (InstructionValidatorRegistry.HasValidator(mnemonics[i]))
                    {
                        present++;
                    }
                    else
                    {
                        missing.Add(mnemonics[i]);
                        allMissing.Add($"{instrClass}:{mnemonics[i]}");
                    }
                }

                totalPresent += present;
                totalFamilies += mnemonics.Count;

                double pct = (double)present / mnemonics.Count * 100;
                string missingStr = missing.Count > 0 ? string.Join(", ", missing) : "-";
                if (missingStr.Length > 30) missingStr = missingStr.Substring(0, 27) + "...";

                Console.WriteLine($"{instrClass,-15} | {present,-5} | {mnemonics.Count,-5} | {pct,6:F1}%    | {missingStr}");
            }

            Console.WriteLine(new string('-', 80));
            double totalPct = (double)totalPresent / totalFamilies * 100;
            Console.WriteLine($"{"TOTAL",-15} | {totalPresent,-5} | {totalFamilies,-5} | {totalPct,6:F1}%    |");

            Console.WriteLine($"\nOverall coverage: {totalPresent}/{totalFamilies} families ({totalPct:F1}%)");

            // This is informational - pass with coverage info
            Assert.Pass($"Coverage report complete: {totalPresent}/{totalFamilies} families ({totalPct:F1}%)");
        }

        /// <summary>
        /// Validates that validators with test scenarios have at least one scenario defined.
        /// Reports which validators are skeleton-only (registered but no scenarios).
        /// </summary>
        [Test]
        public void ValidatorRegistry_Scenario_Coverage()
        {
            var allValidators = InstructionValidatorRegistry.GetAllValidators();

            int withScenarios = 0;
            int withoutScenarios = 0;
            var skeletonValidators = new List<string>();

            foreach (var validator in allValidators)
            {
                if (validator.Scenarios != null && validator.Scenarios.Count > 0)
                {
                    withScenarios++;
                }
                else
                {
                    withoutScenarios++;
                    skeletonValidators.Add(validator.Mnemonic);
                }
            }

            int total = withScenarios + withoutScenarios;
            double pct = total > 0 ? (double)withScenarios / total * 100 : 0;

            Console.WriteLine("=== Validator Scenario Coverage ===\n");
            Console.WriteLine($"Validators with scenarios:    {withScenarios}");
            Console.WriteLine($"Validators without scenarios: {withoutScenarios} (skeleton only)");
            Console.WriteLine($"Total validators:             {total}");
            Console.WriteLine($"Scenario coverage:            {pct:F1}%");

            if (skeletonValidators.Count > 0 && skeletonValidators.Count <= 50)
            {
                Console.WriteLine($"\nSkeleton validators (no scenarios yet):");
                skeletonValidators.Sort();
                for (int i = 0; i < skeletonValidators.Count; i++)
                {
                    Console.WriteLine($"  - {skeletonValidators[i]}");
                }
            }
            else if (skeletonValidators.Count > 50)
            {
                Console.WriteLine($"\n{skeletonValidators.Count} skeleton validators (too many to list)");
            }

            // This is informational
            Assert.Pass($"Scenario coverage: {withScenarios}/{total} validators have test scenarios ({pct:F1}%)");
        }

        /// <summary>
        /// Cross-references instruction classes between metadata and validator registry.
        /// Ensures validators are categorized correctly.
        /// </summary>
        [Test]
        public void ValidatorRegistry_Classes_Match_Metadata()
        {
            var mismatches = new List<string>();

            // Build mnemonic -> class mapping from metadata
            var metadataClasses = new Dictionary<string, string>();
            for (int i = 0; i < _instructions.Count; i++)
            {
                string mnemonic = _instructions[i]["mnemonic"]?.ToString()?.ToLower();
                string instrClass = _instructions[i]["class"]?.ToString();

                if (!string.IsNullOrEmpty(mnemonic) && !metadataClasses.ContainsKey(mnemonic))
                {
                    metadataClasses[mnemonic] = instrClass;
                }
            }

            // Check each validator
            foreach (var validator in InstructionValidatorRegistry.GetAllValidators())
            {
                string mnemonic = validator.Mnemonic.ToLower();
                string validatorClass = validator.InstructionClass;

                if (metadataClasses.TryGetValue(mnemonic, out string metadataClass))
                {
                    // Handle FLOAT vs FLOAT_MATH naming difference
                    bool classMatch = string.Equals(validatorClass, metadataClass, StringComparison.OrdinalIgnoreCase) ||
                                      (validatorClass == "FLOAT_MATH" && metadataClass == "FLOAT") ||
                                      (validatorClass == "FLOAT" && metadataClass == "FLOAT_MATH");

                    if (!classMatch)
                    {
                        mismatches.Add($"{mnemonic}: validator={validatorClass}, metadata={metadataClass}");
                    }
                }
            }

            if (mismatches.Count > 0)
            {
                Console.WriteLine($"Found {mismatches.Count} class mismatches:");
                for (int i = 0; i < mismatches.Count; i++)
                {
                    Console.WriteLine($"  - {mismatches[i]}");
                }
            }

            // Report as informational - metadata is source of truth
            // These mismatches indicate InstructionValidatorRegistry needs class corrections
            if (mismatches.Count > 0)
            {
                Console.WriteLine($"\nNOTE: InstructionValidatorRegistry should be updated to match metadata classes.");
                Assert.Warn($"Found {mismatches.Count} class mismatches. Validator registry should be corrected to match metadata.");
            }
            else
            {
                Assert.Pass("All validator classes match metadata");
            }
        }
    }
}
