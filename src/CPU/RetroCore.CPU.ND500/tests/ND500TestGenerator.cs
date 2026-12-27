//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.ND500.Tests.Models;
using RetroCore.CPU.ND500.Tests.Validation;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using NUnit.Framework;   // TestCaseData, for CasesFromFile (plan item H1)

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Generates JSON test files for ND-500 instructions
    /// Converts BuiltInstruction + state to ND500Test format
    /// </summary>
    public static class ND500TestGenerator
    {
        /// <summary>
        /// Generate a test from assembly text with expected CPU state
        /// </summary>
        /// <param name="assembly">Assembly text (e.g., "W1 := 0x1234")</param>
        /// <param name="initialState">Initial CPU and memory state (optional)</param>
        /// <param name="expectedFinalState">Expected final state after execution (optional)</param>
        /// <returns>ND500Test object</returns>
        /// <summary>ST1 bit 6, carry (C).</summary>
        public const uint StBitC = 1u << 6;

        /// <summary>ST1 bit 9, integer overflow (O).</summary>
        public const uint StBitO = 1u << 9;

        private const uint StBitDz = 1u << 12;

        /// <summary>
        /// True for a float ("/", DIV2, DIV3, REM with an F or D data type) whose run set DZ
        /// (ST1 bit 12) that was clear before: a floating divide by zero (6.5.1).
        /// </summary>
        public static bool IsFloatDivideByZero(string mnemonic, RetroCore.CPU.ND500.DataType dataType, uint stBefore, uint stAfter)
        {
            bool floatType = dataType == RetroCore.CPU.ND500.DataType.F || dataType == RetroCore.CPU.ND500.DataType.D;
            bool divide = mnemonic == "/" || mnemonic == "div2" || mnemonic == "div3" || mnemonic == "rem";
            return floatType && divide && (stBefore & StBitDz) == 0 && (stAfter & StBitDz) != 0;
        }

        public static ND500Test GenerateTest(
            string assembly,
            ND500State initialState = null,
            ND500State expectedFinalState = null)
        {
            // Assemble the instruction
            var assembled = ND500Assembler.AssembleSingleStatement(assembly);

            if (!assembled.Success)
            {
                throw new ArgumentException(
                    $"Assembly failed: {string.Join("; ", assembled.Errors)}\n" +
                    $"Assembly: {assembly}");
            }

            // Create test
            var test = new ND500Test
            {
                Name = assembly,
                Bytes = assembled.Bytes.Select(b => (int)b).ToArray(),
                Initial = initialState ?? new ND500State(),
                Final = expectedFinalState ?? new ND500State()
            };

            return test;
        }

        /// <summary>
        /// Generate a test by executing the instruction and capturing the final state
        /// </summary>
        /// <param name="assembly">Assembly text</param>
        /// <param name="initialState">Initial CPU and memory state</param>
        /// <param name="captureMemoryAddresses">List of memory addresses to capture in final state (null = none)</param>
        /// <param name="captureRegisters">List of register names to capture in final state</param>
        /// <returns>ND500Test with automatically captured final state</returns>
        public static ND500Test GenerateTestWithExecution(
            string assembly,
            ND500State initialState = null,
            uint[] captureMemoryAddresses = null,
            params string[] captureRegisters)
        {
            return GenerateTestWithExecution(assembly, initialState, captureMemoryAddresses, 1, captureRegisters);
        }

        /// <summary>
        /// Same as the single-instruction overload but runs <paramref name="maxInstructions"/> macro
        /// instructions before capturing the final state, and records that count in the test's
        /// <c>maxInstructions</c> so the functional runner and the microword sweep replay the same
        /// number. Used for instruction PAIRS that only make sense in sequence - CALL followed by
        /// ENTS/ENTF/ENTFN/ENTB, where the entry instruction consumes the pending-call state the CALL
        /// leaves in the CPU. The second instruction's bytes must already be in
        /// <paramref name="initialState"/> memory at the CALL target. [2026-09-09]
        /// </summary>
        public static ND500Test GenerateTestWithExecution(
            string assembly,
            ND500State initialState,
            uint[] captureMemoryAddresses,
            int maxInstructions,
            params string[] captureRegisters)
        {
            // Assemble the instruction
            var assembled = ND500Assembler.AssembleSingleStatement(assembly);

            if (!assembled.Success)
            {
                throw new ArgumentException(
                    $"Assembly failed: {string.Join("; ", assembled.Errors)}\n" +
                    $"Assembly: {assembly}");
            }

            return GenerateTestWithExecutionFromBytes(assembly, assembled.Bytes, initialState, captureMemoryAddresses, maxInstructions, captureRegisters);
        }

        /// <summary>
        /// Same as <see cref="GenerateTestWithExecution(string, ND500State, uint[], int, string[])"/>
        /// for an instruction given as its encoded bytes (Appendix A) instead of assembly text, for
        /// forms the assembler does not take (POLY with more than one coefficient: its table entry
        /// has a fixed count of three operands). <paramref name="name"/> becomes the case name.
        /// </summary>
        public static ND500Test GenerateTestWithExecutionFromBytes(
            string name,
            byte[] instructionBytes,
            ND500State initialState,
            uint[] captureMemoryAddresses,
            int maxInstructions,
            params string[] captureRegisters)
        {
            string assembly = name;
            var assembled = (Bytes: instructionBytes, Success: true);

            // Create CPU instance
            // Use 512KB memory to support heap allocations at higher addresses (e.g., 0x50000)
            var mem = new GenericMachineMemory(512 * 1024);
            var systemBus = new SystemBusAdapter(mem);
            var cpu = new CpuND500(new Registers(), systemBus);
            var regs = cpu.regs;

            // Apply initial state
            if (initialState != null)
            {
                ApplyState(regs, mem, initialState);
            }

            // Get initial PC
            uint initialPC = initialState?.Regs?.PC ?? 0;
            regs.PC = initialPC;

            // Load instruction bytes into memory
            for (int i = 0; i < assembled.Bytes.Length; i++)
            {
                mem.WriteMemory((uint)(initialPC + i), assembled.Bytes[i]);
            }

            // Execute maxInstructions macro instructions (1 for the whole single-instruction corpus).
            // Each instruction runs until the CPU reports its cycle budget spent (regs.Cycles == 0).
            if (maxInstructions < 1) maxInstructions = 1;
            long cycles = 0;
            // A non-ignorable trap (IOS, IIC, ISE, PV, ...) aborts the instruction and the CPU throws.
            // Such a case is KEPT, recorded as a trap case: expectedTrap (the runners' name) and
            // expectedTrapBits (the exact condition bit). Both runners check those two and do not
            // check the final state of an aborted instruction (ND500OpcodeTester, nd500x
            // test/test_conformance.c). Dropping the case lost every Table 13 IOS case.
            CPUException trap = null;
            try
            {
                for (int instr = 0; instr < maxInstructions; instr++)
                {
                    do
                    {
                        cpu.ExecuteOneClockCycle(false);
                        cycles++;

                        if (cycles > 10000)
                        {
                            throw new InvalidOperationException(
                                $"Instruction execution exceeded 10000 clock cycles at PC=0x{regs.PC:X8} (instruction {instr + 1} of {maxInstructions})\n" +
                                $"Assembly: {assembly}");
                        }
                    }
                    while (regs.Cycles > 0);
                }
            }
            catch (CPUException ex)
            {
                trap = ex;
            }

            // Capture final state
            var finalState = CaptureState(regs, mem, captureMemoryAddresses, captureRegisters);

            // Create test
            var test = new ND500Test
            {
                Name = assembly,
                Bytes = assembled.Bytes.Select(b => (int)b).ToArray(),
                Initial = initialState ?? new ND500State(),
                Final = finalState,
                MaxInstructions = maxInstructions
            };

            if (trap != null)
            {
                test.ExpectedTrap = ND500OpcodeTester.MapTrapConditionToName(trap.TrapCondition);
                test.ExpectedTrapBits = (ulong)trap.TrapCondition;
            }

            // A float divide by zero (DZ newly set by "/", DIV2, DIV3 or REM on F or D): ND-05.009.4
            // 6.5.1 gives the value left in the destination, not C and O, so the case does not
            // compare those two bits (owner decision: values the manual leaves open are not tested).
            uint initialSt1 = (uint)(initialState?.Regs?.ST ?? 0);
            var fetched = regs.fetchedInstruction;
            if (fetched != null && IsFloatDivideByZero(fetched.Mnemonic, fetched.DataType, initialSt1, (uint)regs.ST.ReadBits()))
            {
                test.StUnchecked = StBitC | StBitO;
            }

            return test;
        }

        /// <summary>
        /// Generate multiple tests from assembly text array
        /// </summary>
        public static ND500Test[] GenerateTests(string[] assemblyStatements, ND500State initialState = null)
        {
            var tests = new List<ND500Test>();

            foreach (var assembly in assemblyStatements)
            {
                if (string.IsNullOrWhiteSpace(assembly))
                    continue;

                try
                {
                    var test = GenerateTest(assembly, initialState);
                    tests.Add(test);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to generate test for: {assembly}");
                    Console.WriteLine($"Error: {ex.Message}");
                }
            }

            return tests.ToArray();
        }

        /// <summary>
        /// Generate tests from all validators in the InstructionValidatorRegistry
        /// </summary>
        /// <param name="mnemonicFilter">Optional filter for specific mnemonics (null = all)</param>
        /// <param name="includeTestName">Include mnemonic and scenario name in test name</param>
        /// <returns>Array of tests with explicit initial and expected final states</returns>
        public static ND500Test[] GenerateTestsFromValidators(string[] mnemonicFilter = null, bool includeTestName = true)
        {
            var tests = new List<ND500Test>();
            var validators = InstructionValidatorRegistry.GetAllValidators();

            foreach (var validator in validators)
            {
                // Apply mnemonic filter if specified
                if (mnemonicFilter != null && mnemonicFilter.Length > 0)
                {
                    if (!mnemonicFilter.Contains(validator.Mnemonic, StringComparer.OrdinalIgnoreCase))
                        continue;
                }

                foreach (var scenario in validator.Scenarios)
                {
                    try
                    {
                        var test = GenerateTest(
                            scenario.Assembly,
                            scenario.InitialState,
                            scenario.ExpectedFinalState);

                        // Set descriptive test name while preserving assembly
                        if (includeTestName)
                        {
                            // Store original assembly in Assembly field for validation
                            test.Assembly = test.Name;
                            // Set descriptive name
                            test.Name = $"{validator.Mnemonic}_{scenario.Name}";
                        }

                        tests.Add(test);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Failed to generate test for: {validator.Mnemonic} - {scenario.Name}");
                        Console.WriteLine($"Assembly: {scenario.Assembly}");
                        Console.WriteLine($"Error: {ex.Message}");
                    }
                }
            }

            return tests.ToArray();
        }

        /// <summary>
        /// Generate tests from validators and save to JSON file
        /// </summary>
        /// <param name="filePath">Output file path</param>
        /// <param name="mnemonicFilter">Optional filter for specific mnemonics</param>
        public static void GenerateAndSaveTestsFromValidators(string filePath, string[] mnemonicFilter = null)
        {
            var tests = GenerateTestsFromValidators(mnemonicFilter);
            SaveTestsToFile(filePath, tests);
            Console.WriteLine($"Generated {tests.Length} tests from validators and saved to {filePath}");
        }

        /// <summary>
        /// Save tests to JSON file
        /// </summary>
        public static void SaveTestsToFile(string filePath, ND500Test[] tests)
        {
            var settings = new JsonSerializerSettings
            {
                Formatting = Formatting.Indented,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Include, // Include default values (e.g., validateAssembly: false)
                ContractResolver = new CamelCasePropertyNamesContractResolver()
            };

            var json = JsonConvert.SerializeObject(tests, settings);
            File.WriteAllText(filePath, json);
        }

        /// <summary>
        /// Load tests from JSON file
        /// </summary>
        public static ND500Test[] LoadTestsFromFile(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Test file not found: {filePath}");

            var json = File.ReadAllText(filePath);
            return JsonConvert.DeserializeObject<ND500Test[]>(json);
        }

        /// <summary>
        /// Turn one generated JSON corpus file into NUnit cases, and turn a MISSING file into a
        /// single IGNORED case instead of a failure.
        /// </summary>
        /// <param name="filePath">
        /// Full path of the generated corpus file.
        /// </param>
        /// <param name="namePrefix">
        /// Prefix for the NUnit case names, for example "Neg".
        /// </param>
        /// <returns>
        /// One case per test in the corpus, or a single ignored case when
        /// <paramref name="filePath"/> does not exist.
        /// </returns>
        /// <remarks>
        /// WHY THIS EXISTS (plan item H1). These corpus files are GENERATOR OUTPUT and are not in
        /// git, so on a fresh checkout they do not exist until a generator fixture has been run.
        /// <see cref="LoadTestsFromFile"/> throws in that case, and because every caller is a
        /// <c>TestCaseSource</c> enumerator, NUnit reports a missing FIXTURE as ~21 failing tests
        /// and quietly discovers ~638 fewer. A clean checkout therefore looks broken when nothing
        /// is wrong with the CPU at all.
        ///
        /// A missing generator output is a SETUP condition, so it yields one ignored case naming
        /// the file. It deliberately does NOT return an empty sequence: that discovers zero tests
        /// silently, which is exactly how a real corpus loss would hide - and losing the corpus
        /// without noticing is far worse than a fresh checkout looking untidy.
        /// </remarks>
        public static IEnumerable<TestCaseData> CasesFromFile(string filePath, string namePrefix)
        {
            if (!File.Exists(filePath))
            {
                yield return new TestCaseData((ND500Test)null)
                    .SetName($"{namePrefix}_FIXTURE_NOT_GENERATED")
                    .SetDescription($"Corpus file not generated: {filePath}")
                    .Ignore("fixture not generated - run the TestND500_Generate* fixture first");
                yield break;
            }

            foreach (var test in LoadTestsFromFile(filePath))
            {
                yield return new TestCaseData(test)
                    .SetName($"{namePrefix}_{test.Name}")
                    .SetDescription($"{test.Name}");
            }
        }

        /// <summary>
        /// Apply state to CPU registers and memory (helper method)
        /// </summary>
        private static void ApplyState(Registers regs, GenericMachineMemory mem, ND500State state)
        {
            if (state.Regs != null)
            {
                var regState = state.Regs;

                // Integer registers
                if (regState.I1.HasValue) regs.I1 = regState.I1.Value;
                if (regState.I2.HasValue) regs.I2 = regState.I2.Value;
                if (regState.I3.HasValue) regs.I3 = regState.I3.Value;
                if (regState.I4.HasValue) regs.I4 = regState.I4.Value;

                // Float registers
                if (regState.A1.HasValue) regs.A1 = regState.A1.Value;
                if (regState.A2.HasValue) regs.A2 = regState.A2.Value;
                if (regState.A3.HasValue) regs.A3 = regState.A3.Value;
                if (regState.A4.HasValue) regs.A4 = regState.A4.Value;

                // Float extensions
                if (regState.E1.HasValue) regs.E1 = regState.E1.Value;
                if (regState.E2.HasValue) regs.E2 = regState.E2.Value;
                if (regState.E3.HasValue) regs.E3 = regState.E3.Value;
                if (regState.E4.HasValue) regs.E4 = regState.E4.Value;

                // Addressing registers
                if (regState.PC.HasValue) regs.PC = regState.PC.Value;
                if (regState.P.HasValue) regs.P = regState.P.Value;
                if (regState.L.HasValue) regs.L = regState.L.Value;
                if (regState.B.HasValue) regs.B = regState.B.Value;
                if (regState.R.HasValue) regs.R = regState.R.Value;

                // Status and control registers
                if (regState.ST.HasValue) regs.ST.WriteBits(regState.ST.Value);
                if (regState.TOS.HasValue) regs.TOS = regState.TOS.Value;
                if (regState.LL.HasValue) regs.LL = regState.LL.Value;
                if (regState.HL.HasValue) regs.HL = regState.HL.Value;
                if (regState.THA.HasValue) regs.THA = regState.THA.Value;
                if (regState.CED.HasValue) regs.CED = regState.CED.Value;
                if (regState.CAD.HasValue) regs.CAD = regState.CAD.Value;
                if (regState.PS.HasValue) regs.PS = regState.PS.Value;

                // Trap enable registers
                if (regState.OTE1.HasValue) regs.OTE1 = regState.OTE1.Value;
                if (regState.OTE2.HasValue) regs.OTE2 = regState.OTE2.Value;
                // The same set the replay (ND500OpcodeTester.ApplyState) applies. Without these a
                // case could list a TEMM it was never recorded with: OTE1:= recorded the TEMM = 0
                // trap while its initial state said TEMM1 = FFFFFFFF.
                if (regState.MTE1.HasValue) regs.MTE1 = regState.MTE1.Value;
                if (regState.MTE2.HasValue) regs.MTE2 = regState.MTE2.Value;
                if (regState.CTE1.HasValue) regs.CTE1 = regState.CTE1.Value;
                if (regState.CTE2.HasValue) regs.CTE2 = regState.CTE2.Value;
                if (regState.TEMM1.HasValue) regs.TEMM1 = regState.TEMM1.Value;
                if (regState.TEMM2.HasValue) regs.TEMM2 = regState.TEMM2.Value;
            }

            // Apply memory state
            // RAM entries MUST be individual bytes (0-255) - reject invalid data
            if (state.Ram != null)
            {
                foreach (var memEntry in state.Ram)
                {
                    if (memEntry.Length == 2)
                    {
                        uint address = (uint)memEntry[0];
                        int rawValue = memEntry[1];

                        // STRICT: Reject values outside byte range - fail loudly instead of silent truncation
                        if (rawValue < 0 || rawValue > 255)
                        {
                            throw new InvalidOperationException(
                                $"RAM entry at address 0x{address:X8} has value {rawValue} (0x{unchecked((uint)rawValue):X8}) " +
                                $"which exceeds byte range (0-255). Test data is corrupted - regenerate tests.");
                        }

                        mem.WriteMemory(address, (byte)rawValue);
                    }
                }
            }
        }

        /// <summary>
        /// Capture CPU state to ND500State object
        /// </summary>
        private static ND500State CaptureState(Registers regs, GenericMachineMemory mem, uint[] captureMemoryAddresses, string[] captureRegisters)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState()
            };

            if (captureRegisters == null || captureRegisters.Length == 0)
            {
                // Capture all registers by default
                captureRegisters = new[]
                {
                    "i1", "i2", "i3", "i4",
                    "a1", "a2", "a3", "a4",
                    "e1", "e2", "e3", "e4",
                    "pc", "p", "l", "b", "r",
                    "st", "tos", "ll", "hl", "tha", "ced", "cad", "ps",
                    "ote1", "ote2"
                };
            }

            // Capture specified registers
            foreach (var regName in captureRegisters)
            {
                switch (regName.ToLower())
                {
                    case "i1": state.Regs.I1 = regs.I1; break;
                    case "i2": state.Regs.I2 = regs.I2; break;
                    case "i3": state.Regs.I3 = regs.I3; break;
                    case "i4": state.Regs.I4 = regs.I4; break;

                    case "a1": state.Regs.A1 = regs.A1; break;
                    case "a2": state.Regs.A2 = regs.A2; break;
                    case "a3": state.Regs.A3 = regs.A3; break;
                    case "a4": state.Regs.A4 = regs.A4; break;

                    case "e1": state.Regs.E1 = regs.E1; break;
                    case "e2": state.Regs.E2 = regs.E2; break;
                    case "e3": state.Regs.E3 = regs.E3; break;
                    case "e4": state.Regs.E4 = regs.E4; break;

                    case "pc": state.Regs.PC = regs.PC; break;
                    case "p": state.Regs.P = regs.P; break;
                    case "l": state.Regs.L = regs.L; break;
                    case "b": state.Regs.B = regs.B; break;
                    case "r": state.Regs.R = regs.R; break;

                    case "st": state.Regs.ST = (uint)regs.ST.ReadBits(); break;
                    case "tos": state.Regs.TOS = regs.TOS; break;
                    case "ll": state.Regs.LL = regs.LL; break;
                    case "hl": state.Regs.HL = regs.HL; break;
                    case "tha": state.Regs.THA = regs.THA; break;
                    case "ced": state.Regs.CED = regs.CED; break;
                    case "cad": state.Regs.CAD = regs.CAD; break;
                    case "ps": state.Regs.PS = regs.PS; break;

                    // Trap enable registers
                    case "ote1": state.Regs.OTE1 = regs.OTE1; break;
                    case "ote2": state.Regs.OTE2 = regs.OTE2; break;
                }
            }

            // Capture specified memory addresses
            if (captureMemoryAddresses != null && captureMemoryAddresses.Length > 0)
            {
                var ramList = new List<int[]>();
                foreach (var address in captureMemoryAddresses)
                {
                    // Read 4 bytes from memory and store each as individual byte entries
                    // RAM entries must be bytes (0-255), not 32-bit words
                    for (int i = 0; i < 4; i++)
                    {
                        byte b = mem.ReadMemory(address + (uint)i);
                        ramList.Add(new int[] { (int)(address + i), b });
                    }
                }
                state.Ram = ramList.ToArray();
            }

            return state;
        }

        /// <summary>
        /// Create initial state helper with PC set
        /// </summary>
        public static ND500State CreateInitialState(uint pc = 0x1000)
        {
            return new ND500State
            {
                // Seed the STATUS register EXPLICITLY to 0 so every generated vector pins the
                // privilege context to USER MODE: ST bit1 = PIA (Privileged Instructions Allowed,
                // ND-500 Ref. Ch 6.5.4) = 0. These are user-program data-instruction tests, so the
                // semantically-correct context is user mode (privileged instructions would trap),
                // and PIA=0 is exactly what the functional CpuND500 already starts from and captures
                // - so seeding it here does NOT change any expected value, it just makes the initial
                // ST (and its PIA bit) PRESENT in the JSON. That lets a runner that would otherwise
                // DEFAULT to PIA=1 (nd500x) read PIA from the vector instead, so the full-ST
                // comparison agrees across all three cores without any core changing its semantics.
                // This is the standard for every dual-written mnemonic (TestND500_DualWriter).
                Regs = new ND500RegisterState { PC = pc, ST = 0 },
                Ram = new int[0][]
            };
        }

        /// <summary>
        /// Create expected final state helper
        /// </summary>
        public static ND500State CreateExpectedState(params (string register, uint value)[] registerValues)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState(),
                Ram = new int[0][]
            };

            foreach (var (register, value) in registerValues)
            {
                switch (register.ToLower())
                {
                    case "i1": state.Regs.I1 = value; break;
                    case "i2": state.Regs.I2 = value; break;
                    case "i3": state.Regs.I3 = value; break;
                    case "i4": state.Regs.I4 = value; break;

                    case "a1": state.Regs.A1 = value; break;
                    case "a2": state.Regs.A2 = value; break;
                    case "a3": state.Regs.A3 = value; break;
                    case "a4": state.Regs.A4 = value; break;

                    case "e1": state.Regs.E1 = value; break;
                    case "e2": state.Regs.E2 = value; break;
                    case "e3": state.Regs.E3 = value; break;
                    case "e4": state.Regs.E4 = value; break;

                    case "pc": state.Regs.PC = value; break;
                    case "p": state.Regs.P = value; break;
                    case "l": state.Regs.L = value; break;
                    case "b": state.Regs.B = value; break;
                    case "r": state.Regs.R = value; break;

                    case "tos": state.Regs.TOS = value; break;
                    case "ll": state.Regs.LL = value; break;
                    case "hl": state.Regs.HL = value; break;
                    case "tha": state.Regs.THA = value; break;
                    case "ced": state.Regs.CED = value; break;
                    case "cad": state.Regs.CAD = value; break;
                    case "ps": state.Regs.PS = value; break;

                    // Trap enable registers
                    case "ote1": state.Regs.OTE1 = value; break;
                    case "ote2": state.Regs.OTE2 = value; break;
                }
            }

            return state;
        }
    }
}
