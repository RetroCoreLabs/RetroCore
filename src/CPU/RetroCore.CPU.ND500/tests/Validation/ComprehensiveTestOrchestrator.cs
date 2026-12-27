//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Orchestrates comprehensive test generation for ALL instruction variants
    /// Target: ~9,000 test scenarios covering 1,078 variants
    /// </summary>
    public class ComprehensiveTestOrchestrator
    {
        private readonly string _instructionsJsonPath;
        private readonly Dictionary<string, List<VariantDrivenGenerator>> _generators;
        private InstructionDatabase _database;

        /// <summary>
        /// Statistics for generation tracking
        /// </summary>
        public GenerationStatistics Stats { get; private set; }

        public ComprehensiveTestOrchestrator(string instructionsJsonPath)
        {
            _instructionsJsonPath = instructionsJsonPath;
            _generators = new Dictionary<string, List<VariantDrivenGenerator>>(StringComparer.OrdinalIgnoreCase);
            Stats = new GenerationStatistics();
        }

        /// <summary>
        /// Register a generator for an instruction class.
        ///
        /// A class may have MULTIPLE generators (each owning disjoint mnemonics):
        /// e.g. FLOAT_MATH is shared by ComprehensiveFloatGenerator (sqrt/sin/
        /// fconv/...) and ComprehensiveBcdGenerator (pwconv/padd/... packed BCD).
        /// The old single-slot dictionary let the LAST registration silently
        /// REPLACE the earlier one - that is how the entire float-math class
        /// vanished from the conformance corpus (found 2026-07-09): the BCD generator
        /// was registered after the float generator and shadowed it.
        /// </summary>
        public void RegisterGenerator(VariantDrivenGenerator generator)
        {
            if (!_generators.TryGetValue(generator.InstructionClass, out List<VariantDrivenGenerator> list))
            {
                list = new List<VariantDrivenGenerator>();
                _generators[generator.InstructionClass] = list;
            }
            list.Add(generator);
        }

        /// <summary>
        /// Load the instruction database
        /// </summary>
        public void LoadDatabase()
        {
            _database = InstructionSpecLoader.Load(_instructionsJsonPath);
            Stats.TotalVariants = _database.TotalInstructions;
            Stats.UniqueMnemonics = InstructionSpecLoader.GetUniqueMnemonics(_database).Count;
        }

        /// <summary>
        /// Generate ALL test scenarios for ALL variants
        /// </summary>
        public List<ComprehensiveTestScenario> GenerateAllScenarios()
        {
            if (_database == null)
                LoadDatabase();

            var allScenarios = new List<ComprehensiveTestScenario>();
            var classesList = InstructionSpecLoader.GetAllClasses(_database);

            for (int c = 0; c < classesList.Count; c++)
            {
                string instructionClass = classesList[c];
                var classScenarios = GenerateScenariosForClass(instructionClass);
                allScenarios.AddRange(classScenarios);

                Stats.ScenariosByClass[instructionClass] = classScenarios.Count;
            }

            Stats.TotalScenarios = allScenarios.Count;
            return allScenarios;
        }

        /// <summary>
        /// Generate scenarios for a specific instruction class
        /// </summary>
        public List<ComprehensiveTestScenario> GenerateScenariosForClass(string instructionClass)
        {
            if (_database == null)
                LoadDatabase();

            var scenarios = new List<ComprehensiveTestScenario>();

            if (!_generators.TryGetValue(instructionClass, out List<VariantDrivenGenerator> generators))
            {
                Stats.ClassesWithoutGenerator.Add(instructionClass);
                return scenarios;
            }

            var mnemonics = InstructionSpecLoader.GetMnemonicsByClass(_database, instructionClass);
            Stats.MnemonicsByClass[instructionClass] = mnemonics.Count;

            for (int m = 0; m < mnemonics.Count; m++)
            {
                string mnemonic = mnemonics[m];
                var variants = InstructionSpecLoader.GetInstructionsByMnemonic(_database, mnemonic);
                Stats.VariantsByMnemonic[mnemonic] = variants.Count;

                // Every generator registered for the class gets a shot at the
                // mnemonic; generators return empty lists for mnemonics they
                // do not own, so results are disjoint
                for (int g = 0; g < generators.Count; g++)
                {
                    // Mnemonics rewritten from the manual belong to ManualCoverageGenerator
                    // alone; the older generators' cases for them never assembled or were
                    // wrong, and must not add scenarios next to the new ones.
                    if (Generators.ManualCoverageGenerator.Owned.Contains(mnemonic)
                        && !(generators[g] is Generators.ManualCoverageGenerator))
                        continue;
                    try
                    {
                        List<ComprehensiveTestScenario> mnemonicScenarios = generators[g].GenerateForMnemonic(mnemonic, variants);
                        scenarios.AddRange(mnemonicScenarios);
                    }
                    catch (Exception ex)
                    {
                        Stats.GenerationErrors.Add($"{instructionClass}.{mnemonic}: {ex.Message}");
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Generate scenarios for a specific mnemonic
        /// </summary>
        public List<ComprehensiveTestScenario> GenerateScenariosForMnemonic(string mnemonic)
        {
            if (_database == null)
                LoadDatabase();

            var variants = InstructionSpecLoader.GetInstructionsByMnemonic(_database, mnemonic);
            if (variants.Count == 0)
                return new List<ComprehensiveTestScenario>();

            string instructionClass = variants[0].Class;
            if (!_generators.TryGetValue(instructionClass, out List<VariantDrivenGenerator> generators))
                return new List<ComprehensiveTestScenario>();

            var scenarios = new List<ComprehensiveTestScenario>();
            for (int g = 0; g < generators.Count; g++)
            {
                scenarios.AddRange(generators[g].GenerateForMnemonic(mnemonic, variants));
            }
            return scenarios;
        }

        /// <summary>
        /// Export scenarios to JSON file
        /// </summary>
        public void ExportToJson(List<ComprehensiveTestScenario> scenarios, string outputPath)
        {
            // Convert to ND500Test format for compatibility
            var tests = new List<Models.ND500Test>();

            for (int i = 0; i < scenarios.Count; i++)
            {
                var scenario = scenarios[i];
                var test = ConvertToND500Test(scenario);
                tests.Add(test);
            }

            string json = JsonConvert.SerializeObject(tests, Formatting.Indented);
            File.WriteAllText(outputPath, json);
        }

        /// <summary>
        /// Convert comprehensive scenario to ND500Test format
        /// </summary>
        private Models.ND500Test ConvertToND500Test(ComprehensiveTestScenario scenario)
        {
            var test = new Models.ND500Test
            {
                Name = scenario.Id ?? scenario.Name,
                Assembly = scenario.Assembly,
                Bytes = scenario.ExpectedBytes != null ? ConvertBytesToIntArray(scenario.ExpectedBytes) : new int[0],
                MaxInstructions = 1,
                Initial = new Models.ND500State(),
                Final = new Models.ND500State(),
            };

            // Set initial registers
            test.Initial.Regs = new Models.ND500RegisterState();
            if (scenario.InitialRegisters != null)
            {
                foreach (var kvp in scenario.InitialRegisters)
                {
                    SetRegisterValue(test.Initial.Regs, kvp.Key, kvp.Value);
                }
            }

            // Set initial memory
            if (scenario.InitialMemory != null && scenario.InitialMemory.Count > 0)
            {
                var ramList = new List<int[]>();
                foreach (var kvp in scenario.InitialMemory)
                {
                    ramList.Add(new int[] { (int)kvp.Key, (int)kvp.Value });
                }
                test.Initial.Ram = ramList.ToArray();
            }
            else
            {
                test.Initial.Ram = new int[0][];
            }

            // Set ND-100 memory for I/O testing (RIOM instruction)
            if (scenario.Nd100Memory != null && scenario.Nd100Memory.Count > 0)
            {
                var nd100List = new List<int[]>();
                foreach (var kvp in scenario.Nd100Memory)
                {
                    nd100List.Add(new int[] { (int)kvp.Key, kvp.Value });
                }
                test.Initial.Nd100Memory = nd100List.ToArray();
            }

            // Set expected registers (only if no trap expected)
            test.Final.Regs = new Models.ND500RegisterState();
            if (scenario.ExpectedTrap == TrapType.None && scenario.ExpectedRegisters != null)
            {
                foreach (var kvp in scenario.ExpectedRegisters)
                {
                    SetRegisterValue(test.Final.Regs, kvp.Key, kvp.Value);
                }
            }

            // Set expected memory
            if (scenario.ExpectedMemory != null && scenario.ExpectedMemory.Count > 0)
            {
                var ramList = new List<int[]>();
                foreach (var kvp in scenario.ExpectedMemory)
                {
                    ramList.Add(new int[] { (int)kvp.Key, (int)kvp.Value });
                }
                test.Final.Ram = ramList.ToArray();
            }
            else
            {
                test.Final.Ram = new int[0][];
            }

            return test;
        }

        private void SetRegisterValue(Models.ND500RegisterState regs, string regName, uint value)
        {
            switch (regName.ToLowerInvariant())
            {
                case "i1": regs.I1 = value; break;
                case "i2": regs.I2 = value; break;
                case "i3": regs.I3 = value; break;
                case "i4": regs.I4 = value; break;
                case "pc": regs.PC = value; break;
                case "st": regs.ST = value; break;
                case "b": regs.B = value; break;
                case "l": regs.L = value; break;
                case "p": regs.P = value; break;
                case "r": regs.R = value; break;
                case "a1": regs.A1 = value; break;
                case "a2": regs.A2 = value; break;
                case "a3": regs.A3 = value; break;
                case "a4": regs.A4 = value; break;
                case "e1": regs.E1 = value; break;
                case "e2": regs.E2 = value; break;
                case "e3": regs.E3 = value; break;
                case "e4": regs.E4 = value; break;
            }
        }

        private int[] ConvertBytesToIntArray(byte[] bytes)
        {
            var result = new int[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                result[i] = bytes[i];
            }
            return result;
        }

        /// <summary>
        /// Get summary report of generation
        /// </summary>
        public string GetSummaryReport()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("═══════════════════════════════════════════════════════════════════");
            sb.AppendLine("           COMPREHENSIVE TEST GENERATION REPORT");
            sb.AppendLine("═══════════════════════════════════════════════════════════════════");
            sb.AppendLine();
            sb.AppendLine($"Total Variants in Database:   {Stats.TotalVariants}");
            sb.AppendLine($"Unique Mnemonics:             {Stats.UniqueMnemonics}");
            sb.AppendLine($"Total Scenarios Generated:    {Stats.TotalScenarios}");
            sb.AppendLine($"Registered Generators:        {_generators.Count}");
            sb.AppendLine();

            sb.AppendLine("Scenarios by Class:");
            sb.AppendLine("───────────────────────────────────────────────────────────────────");
            foreach (var kvp in Stats.ScenariosByClass)
            {
                int mnemonics = Stats.MnemonicsByClass.ContainsKey(kvp.Key) ? Stats.MnemonicsByClass[kvp.Key] : 0;
                sb.AppendLine($"  {kvp.Key,-20} {mnemonics,4} mnemonics → {kvp.Value,6} scenarios");
            }

            if (Stats.ClassesWithoutGenerator.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Classes without Generator:");
                for (int i = 0; i < Stats.ClassesWithoutGenerator.Count; i++)
                {
                    sb.AppendLine($"  - {Stats.ClassesWithoutGenerator[i]}");
                }
            }

            if (Stats.GenerationErrors.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Generation Errors:");
                for (int i = 0; i < Stats.GenerationErrors.Count; i++)
                {
                    sb.AppendLine($"  - {Stats.GenerationErrors[i]}");
                }
            }

            sb.AppendLine();
            sb.AppendLine("═══════════════════════════════════════════════════════════════════");

            return sb.ToString();
        }
    }

    /// <summary>
    /// Statistics tracking for test generation
    /// </summary>
    public class GenerationStatistics
    {
        public int TotalVariants { get; set; }
        public int UniqueMnemonics { get; set; }
        public int TotalScenarios { get; set; }
        public Dictionary<string, int> ScenariosByClass { get; set; }
        public Dictionary<string, int> MnemonicsByClass { get; set; }
        public Dictionary<string, int> VariantsByMnemonic { get; set; }
        public List<string> ClassesWithoutGenerator { get; set; }
        public List<string> GenerationErrors { get; set; }

        public GenerationStatistics()
        {
            ScenariosByClass = new Dictionary<string, int>();
            MnemonicsByClass = new Dictionary<string, int>();
            VariantsByMnemonic = new Dictionary<string, int>();
            ClassesWithoutGenerator = new List<string>();
            GenerationErrors = new List<string>();
        }
    }
}
