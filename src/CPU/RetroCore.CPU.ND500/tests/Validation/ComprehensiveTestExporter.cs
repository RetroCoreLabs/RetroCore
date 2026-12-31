//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.ND500.Tests.Models;
using RetroCore.CPU.ND500.Tests.Validation.Generators;
using Newtonsoft.Json;
using global::Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Exports ComprehensiveTestScenario objects to ND500Test JSON format
    /// </summary>
    public static class ComprehensiveTestExporter
    {
        /// <summary>
        /// Convert a ComprehensiveTestScenario to ND500Test format
        /// Assembles the instruction to populate Bytes and correct PC
        /// </summary>
        public static ND500Test ConvertToND500Test(ComprehensiveTestScenario scenario)
        {
            // Assemble the instruction to get actual bytes
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(scenario.Assembly);
            int[] bytes;
            uint pcIncrement;

            if (assembled.Success && assembled.Bytes != null && assembled.Bytes.Length > 0)
            {
                bytes = new int[assembled.Bytes.Length];
                for (int i = 0; i < assembled.Bytes.Length; i++)
                {
                    bytes[i] = assembled.Bytes[i];
                }
                pcIncrement = (uint)assembled.Bytes.Length;
            }
            else
            {
                // Assembly failed - return null to skip this scenario
                return null;
            }

            var test = new ND500Test
            {
                Name = scenario.Name,
                Assembly = scenario.Assembly,
                Bytes = bytes,
                MaxInstructions = scenario.MaxInstructions,
                RequiresCallContext = scenario.RequiresCallContext,
                Initial = new ND500State(),
                Final = new ND500State()
            };

            // Export negative test fields if this is a NegativeTestScenario
            if (scenario is NegativeTestScenario negativeScenario)
            {
                test.IsNegativeTest = negativeScenario.IsNegativeTest;
                test.NegativeTestType = negativeScenario.NegativeTestType;
                test.ExpectedValidationFailure = negativeScenario.ExpectedValidationFailure;
            }

            // Export expected trap if this scenario expects a trap
            if (scenario.ExpectedTrap != TrapType.None)
            {
                test.ExpectedTrap = scenario.ExpectedTrap.ToString();
                // Exact condition mask - see ComprehensiveTestScenario.ExpectedTrapBits
                // for why the name alone is not enough, and DeriveTrapBits for which
                // tokens can be resolved and which are left unpinned on purpose.
                // Shared with the trap-coverage gate so the corpus and the coverage
                // report can never disagree about what a scenario asserts.
                ulong bits = DeriveTrapBits(scenario);
                if (bits != 0)
                    test.ExpectedTrapBits = bits;
            }

            // ST bits the manual leaves open for this case are not compared by either runner.
            if (scenario.StUnchecked != 0)
                test.StUnchecked = scenario.StUnchecked;

            // Convert initial registers
            test.Initial.Regs = new ND500RegisterState();
            if (scenario.InitialRegisters.TryGetValue("pc", out uint pc))
                test.Initial.Regs.PC = pc;
            if (scenario.InitialRegisters.TryGetValue("st", out uint st))
                test.Initial.Regs.ST = st;
            if (scenario.InitialRegisters.TryGetValue("i1", out uint i1))
                test.Initial.Regs.I1 = i1;
            if (scenario.InitialRegisters.TryGetValue("i2", out uint i2))
                test.Initial.Regs.I2 = i2;
            if (scenario.InitialRegisters.TryGetValue("i3", out uint i3))
                test.Initial.Regs.I3 = i3;
            if (scenario.InitialRegisters.TryGetValue("i4", out uint i4))
                test.Initial.Regs.I4 = i4;
            if (scenario.InitialRegisters.TryGetValue("b", out uint b))
                test.Initial.Regs.B = b;
            if (scenario.InitialRegisters.TryGetValue("l", out uint l))
                test.Initial.Regs.L = l;
            if (scenario.InitialRegisters.TryGetValue("p", out uint p))
                test.Initial.Regs.P = p;
            if (scenario.InitialRegisters.TryGetValue("r", out uint r))
                test.Initial.Regs.R = r;
            // Additional registers supported in test model
            if (scenario.InitialRegisters.TryGetValue("hl", out uint hl))
                test.Initial.Regs.HL = hl;
            if (scenario.InitialRegisters.TryGetValue("ll", out uint ll))
                test.Initial.Regs.LL = ll;
            if (scenario.InitialRegisters.TryGetValue("tos", out uint tos))
                test.Initial.Regs.TOS = tos;
            if (scenario.InitialRegisters.TryGetValue("tha", out uint tha))
                test.Initial.Regs.THA = tha;
            foreach (var (name, set) in SpecialRegisters)
                if (scenario.InitialRegisters.TryGetValue(name, out uint sv))
                    set(test.Initial.Regs, sv);
            // Float registers (A1-A4, E1-E4)
            if (scenario.InitialRegisters.TryGetValue("a1", out uint a1))
                test.Initial.Regs.A1 = a1;
            if (scenario.InitialRegisters.TryGetValue("a2", out uint a2))
                test.Initial.Regs.A2 = a2;
            if (scenario.InitialRegisters.TryGetValue("a3", out uint a3))
                test.Initial.Regs.A3 = a3;
            if (scenario.InitialRegisters.TryGetValue("a4", out uint a4))
                test.Initial.Regs.A4 = a4;
            if (scenario.InitialRegisters.TryGetValue("e1", out uint e1))
                test.Initial.Regs.E1 = e1;
            if (scenario.InitialRegisters.TryGetValue("e2", out uint e2))
                test.Initial.Regs.E2 = e2;
            if (scenario.InitialRegisters.TryGetValue("e3", out uint e3))
                test.Initial.Regs.E3 = e3;
            if (scenario.InitialRegisters.TryGetValue("e4", out uint e4))
                test.Initial.Regs.E4 = e4;

            // Convert expected registers
            test.Final.Regs = new ND500RegisterState();

            // Calculate expected PC based on instruction type
            uint initialPC = 0;
            scenario.InitialRegisters.TryGetValue("pc", out initialPC);

            // For BRANCH instructions, handle PC specially
            if (scenario.InstructionClass == "BRANCH")
            {
                // Check for absolute branches (JUMPG) - use scenario's expected PC directly
                bool isAbsolute = false;
                for (int t = 0; t < scenario.Tags.Count; t++)
                {
                    if (scenario.Tags[t] == "absolute")
                    {
                        isAbsolute = true;
                        break;
                    }
                }

                if (isAbsolute)
                {
                    // Absolute branch: use expected PC from scenario (target address)
                    scenario.ExpectedRegisters.TryGetValue("pc", out uint absPC);
                    test.Final.Regs.PC = absPC;
                }
                else
                {
                    // Relative branch: check if taken or not
                    bool isTaken = false;
                    for (int t = 0; t < scenario.Tags.Count; t++)
                    {
                        if (scenario.Tags[t] == "taken")
                        {
                            isTaken = true;
                            break;
                        }
                    }

                    if (isTaken)
                    {
                        // Branch taken: PC = instruction_start + displacement
                        // All C# branch implementations use fi.StartAddress + displacement
                        // Generator already computes expectedPC = initialPC + displacement
                        // No adjustment needed - use generator's PC directly
                        scenario.ExpectedRegisters.TryGetValue("pc", out uint generatorPC);
                        test.Final.Regs.PC = generatorPC;
                    }
                    else
                    {
                        // Branch not taken: PC = initialPC + actual instruction size
                        test.Final.Regs.PC = initialPC + pcIncrement;
                    }
                }
            }
            else if (scenario.InstructionClass == "CALL")
            {
                // CALL class includes instructions that modify PC (CALL, RET, CHAIN, etc.)
                // Use scenario's expected PC if set, otherwise default
                if (scenario.ExpectedRegisters.TryGetValue("pc", out uint callPC))
                {
                    test.Final.Regs.PC = callPC;
                }
                else
                {
                    test.Final.Regs.PC = initialPC + pcIncrement;
                }
            }
            else
            {
                // Non-branch, non-call: PC = initialPC + actual instruction size
                test.Final.Regs.PC = initialPC + pcIncrement;
            }
            if (scenario.ExpectedRegisters.TryGetValue("st", out uint est))
                test.Final.Regs.ST = est;
            if (scenario.ExpectedRegisters.TryGetValue("i1", out uint ei1))
                test.Final.Regs.I1 = ei1;
            if (scenario.ExpectedRegisters.TryGetValue("i2", out uint ei2))
                test.Final.Regs.I2 = ei2;
            if (scenario.ExpectedRegisters.TryGetValue("i3", out uint ei3))
                test.Final.Regs.I3 = ei3;
            if (scenario.ExpectedRegisters.TryGetValue("i4", out uint ei4))
                test.Final.Regs.I4 = ei4;
            if (scenario.ExpectedRegisters.TryGetValue("b", out uint eb))
                test.Final.Regs.B = eb;
            if (scenario.ExpectedRegisters.TryGetValue("l", out uint el))
                test.Final.Regs.L = el;
            if (scenario.ExpectedRegisters.TryGetValue("p", out uint ep))
                test.Final.Regs.P = ep;
            if (scenario.ExpectedRegisters.TryGetValue("r", out uint er))
                test.Final.Regs.R = er;
            // Float/double registers (A1-A4 for float, E1-E4 for double extension)
            if (scenario.ExpectedRegisters.TryGetValue("a1", out uint ea1))
                test.Final.Regs.A1 = ea1;
            if (scenario.ExpectedRegisters.TryGetValue("a2", out uint ea2))
                test.Final.Regs.A2 = ea2;
            if (scenario.ExpectedRegisters.TryGetValue("a3", out uint ea3))
                test.Final.Regs.A3 = ea3;
            if (scenario.ExpectedRegisters.TryGetValue("a4", out uint ea4))
                test.Final.Regs.A4 = ea4;
            if (scenario.ExpectedRegisters.TryGetValue("e1", out uint ee1))
                test.Final.Regs.E1 = ee1;
            if (scenario.ExpectedRegisters.TryGetValue("e2", out uint ee2))
                test.Final.Regs.E2 = ee2;
            if (scenario.ExpectedRegisters.TryGetValue("e3", out uint ee3))
                test.Final.Regs.E3 = ee3;
            if (scenario.ExpectedRegisters.TryGetValue("e4", out uint ee4))
                test.Final.Regs.E4 = ee4;
            // Stack and special registers
            if (scenario.ExpectedRegisters.TryGetValue("tos", out uint etos))
                test.Final.Regs.TOS = etos;
            if (scenario.ExpectedRegisters.TryGetValue("ll", out uint ell))
                test.Final.Regs.LL = ell;
            if (scenario.ExpectedRegisters.TryGetValue("hl", out uint ehl))
                test.Final.Regs.HL = ehl;
            if (scenario.ExpectedRegisters.TryGetValue("tha", out uint etha))
                test.Final.Regs.THA = etha;
            foreach (var (name, set) in SpecialRegisters)
                if (scenario.ExpectedRegisters.TryGetValue(name, out uint esv))
                    set(test.Final.Regs, esv);

            // Convert InitialMemory to RAM array format: [[address, value], ...]
            // Values > 255 are split into individual bytes (big-endian for ND-500)
            if (scenario.InitialMemory != null && scenario.InitialMemory.Count > 0)
            {
                var ramList = new List<int[]>();
                foreach (var kvp in scenario.InitialMemory)
                {
                    SplitValueToBytes(ramList, kvp.Key, kvp.Value);
                }
                test.Initial.Ram = ramList.ToArray();
            }
            else
            {
                test.Initial.Ram = new int[0][];
            }

            // Convert InitialProgramMemory to program_ram array format: [[address, value], ...]
            // This is PROGRAM SPACE memory, separate from data space (ram)
            // Used for tests that validate CALL/CALLG entry point checks from program space
            if (scenario.InitialProgramMemory != null && scenario.InitialProgramMemory.Count > 0)
            {
                var progRamList = new List<int[]>();
                foreach (var kvp in scenario.InitialProgramMemory)
                {
                    SplitValueToBytes(progRamList, kvp.Key, kvp.Value);
                }
                test.Initial.ProgramRam = progRamList.ToArray();
            }

            // Convert Nd100Memory for I/O instruction testing (RIOM)
            // Format: [[nd100_word_address, halfword_value], ...]
            if (scenario.Nd100Memory != null && scenario.Nd100Memory.Count > 0)
            {
                var nd100List = new List<int[]>();
                foreach (var kvp in scenario.Nd100Memory)
                {
                    nd100List.Add(new int[] { (int)kvp.Key, kvp.Value });
                }
                test.Initial.Nd100Memory = nd100List.ToArray();
            }

            // Convert ExpectedMemory to RAM array format: [[address, value], ...]
            // Values > 255 are split into individual bytes (big-endian for ND-500)
            if (scenario.ExpectedMemory != null && scenario.ExpectedMemory.Count > 0)
            {
                var finalRamList = new List<int[]>();
                foreach (var kvp in scenario.ExpectedMemory)
                {
                    SplitValueToBytes(finalRamList, kvp.Key, kvp.Value);
                }
                test.Final.Ram = finalRamList.ToArray();
            }
            else
            {
                test.Final.Ram = new int[0][];
            }

            // Convert ExpectedProgramMemory to final state program_ram (if specified)
            if (scenario.ExpectedProgramMemory != null && scenario.ExpectedProgramMemory.Count > 0)
            {
                var finalProgRamList = new List<int[]>();
                foreach (var kvp in scenario.ExpectedProgramMemory)
                {
                    SplitValueToBytes(finalProgRamList, kvp.Key, kvp.Value);
                }
                test.Final.ProgramRam = finalProgRamList.ToArray();
            }

            // PGU/WIP page bits as [page, bit] pairs.
            test.Initial.Pgu = PageBits(scenario.InitialPgu);
            test.Initial.Wip = PageBits(scenario.InitialWip);
            test.Final.Pgu = PageBits(scenario.ExpectedPgu);
            test.Final.Wip = PageBits(scenario.ExpectedWip);

            // Convert ExpectedNd100Memory for validating I/O memory after instruction
            // Format: [[nd100_word_address, halfword_value], ...]
            if (scenario.ExpectedNd100Memory != null && scenario.ExpectedNd100Memory.Count > 0)
            {
                var expectedNd100List = new List<int[]>();
                foreach (var kvp in scenario.ExpectedNd100Memory)
                {
                    expectedNd100List.Add(new int[] { (int)kvp.Key, kvp.Value });
                }
                test.Final.Nd100Memory = expectedNd100List.ToArray();
            }

            return test;
        }

        private static int[][] PageBits(Dictionary<uint, uint> bits)
        {
            if (bits == null) return null;
            var list = new List<int[]>();
            foreach (var kv in bits) list.Add(new[] { (int)kv.Key, (int)kv.Value });
            return list.ToArray();
        }

        /// <summary>
        /// Split a multi-byte value into individual byte entries for RAM format.
        /// Values > 255 are split into 32-bit words in big-endian order (ND-500 byte order).
        ///
        /// Note: The ND-500 uses 32-bit words for all multi-byte memory operations
        /// (stack frame fields, addresses, etc.). We do not use 16-bit halfword
        /// storage based on value size, as this would produce incorrect byte offsets
        /// for values like 0x5000 stored in 32-bit fields like RETA.
        /// </summary>
        /// <param name="ramList">List to add byte entries to</param>
        /// <param name="address">Starting address</param>
        /// <param name="value">Value to store (may be multi-byte)</param>
        private static void SplitValueToBytes(List<int[]> ramList, uint address, uint value)
        {
            if (value <= 0xFF)
            {
                // Single byte - store directly
                ramList.Add(new int[] { (int)address, (int)value });
            }
            else
            {
                // Word (32-bit) - split into 4 bytes, big-endian
                // Always use 32-bit for multi-byte values (ND-500 architecture)
                ramList.Add(new int[] { (int)address, (int)((value >> 24) & 0xFF) });
                ramList.Add(new int[] { (int)(address + 1), (int)((value >> 16) & 0xFF) });
                ramList.Add(new int[] { (int)(address + 2), (int)((value >> 8) & 0xFF) });
                ramList.Add(new int[] { (int)(address + 3), (int)(value & 0xFF) });
            }
        }

        /// <summary>
        /// Convert multiple scenarios to ND500Test format
        /// Skips scenarios that fail to assemble
        /// </summary>
        public static List<ND500Test> ConvertAll(List<ComprehensiveTestScenario> scenarios)
        {
            var tests = new List<ND500Test>(scenarios.Count);
            for (int i = 0; i < scenarios.Count; i++)
            {
                var scenario = scenarios[i];
                var test = ConvertToND500Test(scenario);
                if (test != null)
                {
                    tests.Add(test);
                }
            }
            return tests;
        }

        /// <summary>
        /// Export scenarios to JSON file
        /// </summary>
        public static void ExportToJson(List<ComprehensiveTestScenario> scenarios, string filePath)
        {
            var tests = ConvertAll(scenarios);
            SaveToJson(tests, filePath);
        }

        /// <summary>
        /// Save ND500Test list to JSON file
        /// </summary>
        public static void SaveToJson(List<ND500Test> tests, string filePath)
        {
            var settings = new JsonSerializerSettings
            {
                Formatting = Formatting.Indented,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Include,
                ContractResolver = new CamelCasePropertyNamesContractResolver()
            };

            string json = JsonConvert.SerializeObject(tests, settings);
            File.WriteAllText(filePath, json);
        }

        /// <summary>
        /// Build every scenario the corpus is made of, with all generators registered.
        /// </summary>
        /// <remarks>
        /// Split out of <see cref="GenerateAndExportAll(string, bool, double)"/> so the
        /// trap-coverage gate measures the SAME corpus that gets exported. When the
        /// registration list lived only inside the export path, any check written
        /// elsewhere had to re-list the fourteen generators by hand - and a coverage
        /// report that silently omits a generator reports full coverage of a corpus
        /// nobody ships. One list, one place.
        ///
        /// Negative tests are deliberately NOT included here: they are derived from
        /// the positive ones and only exist to prove the harness can fail.
        ///
        /// The flag-preset twins ARE included (<see cref="FlagPresetTwins"/>): every
        /// clean positive scenario the manual's Data status bits can predict gets a
        /// copy with Z, C, S, K and O set beforehand, so flag preservation is tested.
        /// </remarks>
        public static List<ComprehensiveTestScenario> GenerateAllScenarios(out ComprehensiveTestOrchestrator orchestrator)
        {
            // instructions.json is copied to bin directory during build
            string instructionsJsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

            orchestrator = new ComprehensiveTestOrchestrator(instructionsJsonPath);

            // Register all generators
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
            // The decimal instructions (chapter 17) span four classes; see ComprehensiveBcdGenerator.
            foreach (string decimalClass in new[] { "ARITHMETIC", "COMPARE", "SHIFT", "FLOAT_MATH" })
                orchestrator.RegisterGenerator(new ComprehensiveBcdGenerator(decimalClass));
            // Instructions that had no vector, written from the manual; see ManualCoverageGenerator.
            foreach (string gapClass in new[] { "MOVE", "ARITHMETIC", "SYSTEM", "BRANCH", "STRING", "CALL" })
                orchestrator.RegisterGenerator(new ManualCoverageGenerator(gapClass));
            // Float arithmetic with operands that separate the manual's rounding from host IEEE.
            foreach (string floatClass in new[] { "ARITHMETIC", "COMPARE" })
                orchestrator.RegisterGenerator(new FloatExactGenerator(floatClass));
            // SIN..ALOG10 on F as the B30 microcode computes them, SQRT on F and D; see FloatMathGenerator.
            orchestrator.RegisterGenerator(new FloatMathGenerator());

            List<ComprehensiveTestScenario> scenarios = orchestrator.GenerateAllScenarios();
            FlagPresetTwins.Append(scenarios);
            return scenarios;
        }

        /// <summary>
        /// Domain and trap-enable registers a scenario may set or expect. The model always had
        /// ced/cad/ps/ote1/ote2, but they were never copied, so a scenario naming them was
        /// silently exported without them.
        /// </summary>
        private static readonly (string Name, Action<ND500RegisterState, uint> Set)[] SpecialRegisters =
        {
            ("ced", (r, v) => r.CED = v), ("cad", (r, v) => r.CAD = v), ("ps", (r, v) => r.PS = v),
            ("ote1", (r, v) => r.OTE1 = v), ("ote2", (r, v) => r.OTE2 = v),
            ("mte1", (r, v) => r.MTE1 = v), ("mte2", (r, v) => r.MTE2 = v),
            ("cte1", (r, v) => r.CTE1 = v), ("cte2", (r, v) => r.CTE2 = v),
            ("temm1", (r, v) => r.TEMM1 = v), ("temm2", (r, v) => r.TEMM2 = v),
        };

        /// <summary>
        /// The exact ND-500 condition bits a scenario asserts, or 0 for "not pinned".
        /// </summary>
        /// <remarks>
        /// An explicit <see cref="ComprehensiveTestScenario.ExpectedTrapBits"/> always
        /// wins. Otherwise the bit is the one status bit the trap token names; every token
        /// names exactly one bit (ND-05.009.4 section 6.5).
        /// </remarks>
        public static ulong DeriveTrapBits(ComprehensiveTestScenario scenario)
        {
            if (scenario.ExpectedTrap == TrapType.None)
                return 0;

            ulong bits = scenario.ExpectedTrapBits;
            if (bits != 0)
                return bits;

            switch (scenario.ExpectedTrap)
            {
                case TrapType.IntegerOverflow:          return 1UL <<  9; // O
                case TrapType.InvalidOperation:         return 1UL << 11; // IVO
                case TrapType.DivisionByZero:           return 1UL << 12; // DZ
                case TrapType.FloatingUnderflow:        return 1UL << 13; // FU
                case TrapType.FloatingOverflow:         return 1UL << 14; // FO
                case TrapType.BcdOverflow:              return 1UL << 15; // BO
                case TrapType.IllegalOperandValue:      return 1UL << 16; // IOV
                case TrapType.DescriptorRange:          return 1UL << 25; // DR
                case TrapType.IllegalIndex:             return 1UL << 26; // IX
                case TrapType.StackOverflow:            return 1UL << 27; // STO
                case TrapType.StackUnderflow:           return 1UL << 28; // STU
                case TrapType.IndexScalingError:        return 1UL << 32; // XSE
                case TrapType.IllegalInstructionCode:   return 1UL << 33; // IIC
                case TrapType.IllegalOperandSpecifier:  return 1UL << 34; // IOS
                case TrapType.InstructionSequenceError: return 1UL << 35; // ISE
                case TrapType.ProtectViolation:         return 1UL << 36; // PV
                case TrapType.PageFault:                return 1UL << 38; // PGF
                default:
                    throw new System.ArgumentOutOfRangeException(nameof(scenario), scenario.ExpectedTrap, "trap token with no status bit");
            }
        }

        /// <summary>
        /// The cases nd500x's tools/gen_float_const_cases.py (FConst_) and tools/gen_87_cases.py
        /// (Ext87_) write, in the same order, from the C# ports in ScriptCaseGenerators.cs. They
        /// follow the generated scenarios in the export, where nd500x's file has them.
        /// </summary>
        public static List<JObject> ScriptCases()
        {
            var cases = FloatConstCaseGenerator.AllCases();
            cases.AddRange(Ext87CaseGenerator.AllCases());
            return cases;
        }

        /// <summary>
        /// Generate all comprehensive scenarios and export to JSON
        /// </summary>
        public static int GenerateAndExportAll(string outputPath)
        {
            return GenerateAndExportAll(outputPath, generateNegativeTests: true, negativeSampleRate: 0.05);
        }

        /// <summary>
        /// Generate all comprehensive scenarios and export to JSON
        /// </summary>
        /// <param name="outputPath">Output path for JSON file</param>
        /// <param name="generateNegativeTests">Whether to generate negative tests (expected to fail)</param>
        /// <param name="negativeSampleRate">Sample rate for negative tests (0.0 to 1.0)</param>
        public static int GenerateAndExportAll(string outputPath, bool generateNegativeTests, double negativeSampleRate)
        {
            // Generate all scenarios. Shared with the trap-coverage gate so the
            // two can never measure different corpora - see GenerateAllScenarios.
            ComprehensiveTestOrchestrator orchestrator;
            var scenarios = GenerateAllScenarios(out orchestrator);
            Console.WriteLine($"[DEBUG] Total positive scenarios generated: {scenarios.Count}");
            Console.WriteLine($"[DEBUG] Classes without generator: {string.Join(", ", orchestrator.Stats.ClassesWithoutGenerator)}");
            Console.WriteLine($"[DEBUG] Scenarios by class:");
            foreach (var kvp in orchestrator.Stats.ScenariosByClass)
                Console.WriteLine($"  {kvp.Key}: {kvp.Value}");
            if (orchestrator.Stats.GenerationErrors.Count > 0)
            {
                Console.WriteLine($"[DEBUG] Generation errors ({orchestrator.Stats.GenerationErrors.Count}):");
                foreach (var err in orchestrator.Stats.GenerationErrors.Take(10))
                    Console.WriteLine($"  {err}");
            }

            // Generate negative tests from positive tests
            int negativeTestCount = 0;
            if (generateNegativeTests && negativeSampleRate > 0)
            {
                Console.WriteLine($"[DEBUG] Generating negative tests (sample rate: {negativeSampleRate * 100:F1}%)...");

                // Include all non-trap tests - the generator handles tests with any expected output
                // (registers, memory, or flags)
                var validatableTests = scenarios.FindAll(s =>
                    s.ExpectedTrap == TrapType.None &&
                    (s.ExpectedRegisters.Count > 0 || (s.ExpectedMemory != null && s.ExpectedMemory.Count > 0)));

                var negativeTests = NegativeTestGenerator.GenerateNegativeTests(validatableTests, negativeSampleRate);
                negativeTestCount = negativeTests.Count;

                Console.WriteLine($"[DEBUG] Generated {negativeTestCount} negative tests from {validatableTests.Count} validatable positive tests");

                // Add negative tests to the scenario list
                // We need to cast them since NegativeTestScenario inherits from ComprehensiveTestScenario
                foreach (var negTest in negativeTests)
                {
                    scenarios.Add(negTest);
                }
            }

            // Count assembly failures -- broken down by instruction class so a whole
            // class silently dropping out of the export (like FLOAT_MATH did) is visible
            int assemblyFailed = 0;
            int trapCount = 0;
            var failedAssemblies = new HashSet<string>();
            var failuresByClass = new Dictionary<string, int>();
            var failureSamplesByClass = new Dictionary<string, List<string>>();
            // Every dropped scenario, so a generator that silently loses its vectors can be
            // found by name: written next to the JSON as <name>.assembly-failures.txt.
            var failureLines = new List<string>();
            foreach (var s in scenarios)
            {
                if (s.ExpectedTrap != TrapType.None) trapCount++;
                var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(s.Assembly);
                if (!assembled.Success || assembled.Bytes == null || assembled.Bytes.Length == 0)
                {
                    assemblyFailed++;
                    string why = (assembled.Errors != null && assembled.Errors.Count > 0) ? assembled.Errors[0].Message : "(no error message)";
                    failureLines.Add($"{s.InstructionClass}\t{s.Mnemonic}\t{s.Name}\t{s.Assembly.Replace('\n', ';')}\t{why}");
                    if (failedAssemblies.Count < 20)
                        failedAssemblies.Add(s.Assembly);

                    string cls = s.InstructionClass ?? "(none)";
                    failuresByClass.TryGetValue(cls, out int n);
                    failuresByClass[cls] = n + 1;
                    if (!failureSamplesByClass.TryGetValue(cls, out List<string> samples))
                    {
                        samples = new List<string>();
                        failureSamplesByClass[cls] = samples;
                    }
                    if (samples.Count < 5 && !samples.Contains(s.Assembly))
                        samples.Add(s.Assembly);
                }
            }
            Console.WriteLine($"[DEBUG] Scenarios with ExpectedTrap: {trapCount}");
            Console.WriteLine($"[DEBUG] Negative tests generated: {negativeTestCount}");
            Console.WriteLine($"[DEBUG] Assembly failures: {assemblyFailed}");
            string failuresPath = System.IO.Path.ChangeExtension(outputPath, ".assembly-failures.txt");
            failureLines.Sort(StringComparer.Ordinal);
            System.IO.File.WriteAllLines(failuresPath, failureLines);
            Console.WriteLine($"[DEBUG] Every assembly failure: {failuresPath}");
            Console.WriteLine($"[DEBUG] Will export: {scenarios.Count - assemblyFailed}");
            if (assemblyFailed > 0)
            {
                Console.WriteLine("[DEBUG] Assembly failures by instruction class:");
                var failedClasses = new List<string>(failuresByClass.Keys);
                for (int c = 0; c < failedClasses.Count; c++)
                {
                    string cls = failedClasses[c];
                    Console.WriteLine($"  {cls}: {failuresByClass[cls]}");
                    List<string> samples = failureSamplesByClass[cls];
                    for (int i = 0; i < samples.Count; i++)
                    {
                        RetroCore.CPU.ND500.Assembler.Models.AssembledStatement result = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(samples[i]);
                        string err = (result.Errors != null && result.Errors.Count > 0) ? result.Errors[0].Message : "(no error message)";
                        Console.WriteLine($"    - {samples[i]}  =>  {err}");
                    }
                }
            }

            // Export to JSON: the generated scenarios, then the cases that nd500x's two Python
            // scripts used to add (tools/gen_float_const_cases.py, tools/gen_87_cases.py), now made
            // here so that one export is the whole of nd500x's test/nd500-conformance.json.
            List<JObject> scriptCases = ScriptCases();
            var json = JArray.FromObject(ConvertAll(scenarios), JsonSerializer.Create(new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Include,
                ContractResolver = new CamelCasePropertyNamesContractResolver()
            }));
            for (int i = 0; i < scriptCases.Count; i++)
                json.Add(scriptCases[i]);

            // Cases chosen by the kind of input. They come last, so that the places and the sampled negative tests of the cases above stay as they are.
            List<JObject> inputClassCases = InputClassCases(json);
            for (int i = 0; i < inputClassCases.Count; i++)
                json.Add(inputClassCases[i]);
            File.WriteAllText(outputPath, json.ToString(Formatting.Indented));
            Console.WriteLine($"[DEBUG] Script cases (FConst_, Ext87_): {scriptCases.Count}");
            Console.WriteLine($"[DEBUG] Cases by kind of input: {inputClassCases.Count}");

            return scenarios.Count + scriptCases.Count + inputClassCases.Count;
        }

        /// <summary>
        /// The cases chosen by the kind of input: those that stand alone, and the second copies of the cases that are there already.
        /// </summary>
        /// <param name="others">
        /// All cases of the other generators.
        /// </param>
        /// <returns>
        /// The new cases.
        /// </returns>
        internal static List<JObject> InputClassCases(JArray others)
        {
            string table = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");
            List<JObject> cases = Generators.InputClassCaseGenerator.AllCases();
            InstructionSpec[] instructions = InstructionSpecLoader.Load(table).Instructions;
            List<JObject> unused = Generators.InputClassCaseGenerator.UnusedCodes(others, cases, instructions);
            cases.AddRange(unused);
            cases.AddRange(Generators.InputClassCaseGenerator.Twins(others, instructions));
            return cases;
        }
    }
}
