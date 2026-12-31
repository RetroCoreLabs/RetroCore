//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Tests.Models;
using Newtonsoft.Json;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Executes ND-500 instruction tests from JSON files
    /// Validates assembly text, executes instructions, and verifies results
    /// </summary>
    public static class ND500OpcodeTester
    {
        /// <summary>
        /// Load and execute all tests from a JSON file
        /// </summary>
        /// <param name="jsonFilePath">Path to JSON test file</param>
        /// <returns>Test results with pass/fail status</returns>
        public static TestSuiteResults ExecuteTestFile(string jsonFilePath)
        {
            if (!File.Exists(jsonFilePath))
                throw new FileNotFoundException($"Test file not found: {jsonFilePath}");

            var results = new TestSuiteResults
            {
                FilePath = jsonFilePath,
                FileName = Path.GetFileName(jsonFilePath)
            };

            try
            {
                // Load JSON tests
                var json = File.ReadAllText(jsonFilePath);
                var tests = JsonConvert.DeserializeObject<ND500Test[]>(json);

                if (tests == null || tests.Length == 0)
                {
                    results.AddError("No tests found in JSON file");
                    return results;
                }

                results.TotalTests = tests.Length;

                // Execute each test
                for (int i = 0; i < tests.Length; i++)
                {
                    var test = tests[i];
                    var testResult = ExecuteTest(test, i);
                    results.AddTestResult(testResult);
                }
            }
            catch (JsonException ex)
            {
                results.AddError($"JSON parsing error: {ex.Message}");
            }
            catch (Exception ex)
            {
                results.AddError($"Unexpected error: {ex.Message}");
            }

            return results;
        }

        /// <summary>
        /// Execute a single ND-500 test
        /// </summary>
        /// <param name="test">Test definition</param>
        /// <param name="testIndex">Test index for tracking</param>
        /// <param name="generation">The machine whose processor runs the case</param>
        /// <returns>Test result with pass/fail and error details</returns>
        public static TestResult ExecuteTest(ND500Test test, int testIndex = -1, Servicer.Nd500Generation generation = Servicer.Nd500Generation.ND500)
        {
            var result = new TestResult
            {
                TestIndex = testIndex,
                TestName = test.Name,
                ExpectedBytes = test.Bytes
            };

            try
            {
                // Test execution uses ONLY JSON data - no assembly validation at runtime
                // Assembly validation is done at generation time in ComprehensiveTestExporter

                // Step 1: Create CPU instance with memory and system bus
                // Use 16MB memory to match ND-500 hardware specification (24-bit physical addressing = 16MB maximum)
                var mem = TestMemory.Create(16 * 1024 * 1024);
                var systemBus = mem;
                var cpu = new CpuND500(new Registers(), systemBus);
                cpu.Generation = generation;
                var regs = cpu.regs;

                // Step 2: Setup initial state from JSON
                if (test.Initial != null)
                {
                    ApplyState(cpu, regs, mem, test.Initial);
                }

                // Store initial PC for instruction execution
                uint initialPC = test.Initial?.Regs?.PC ?? 0;
                regs.PC = initialPC;

                // Step 2.5: Some instructions (ENTS/ENTSN/ENTM/ENTB/ENTD/ENTF/ENTFN/ENTT/RETT)
                // are only legal immediately after a CALL/CALLG instruction executed.
                // The corpus flags such tests with "requiresCallContext" instead of forcing
                // every scenario to also generate a preceding CALL. Mirror the C reference
                // runner (test/test_instruction_validation.c) by seeding the CPU-internal
                // pending-call state directly, exactly as a real CALL/CALLG would have left it.
                if (test.RequiresCallContext)
                {
                    cpu.PendingCallReturnAddress = 0x5000;
                    cpu.PendingCallArgCount = 0;
                }

                // Step 3: Load instruction bytes from JSON into memory
                byte[] instructionBytes = new byte[test.Bytes.Length];
                for (int i = 0; i < test.Bytes.Length; i++)
                {
                    instructionBytes[i] = (byte)test.Bytes[i];
                    mem.WriteMemory((uint)(initialPC + i), instructionBytes[i]);
                }

                // Step 3.5: Take memory snapshot before execution (for StrictMemory mode)
                Dictionary<uint, byte> memorySnapshot = null;
                if (test.StrictMemory)
                {
                    memorySnapshot = CaptureMemorySnapshot(mem);
                }

                // Step 3.6: Remember ST1 before execution so newly-set IGNORABLE trap bits
                // (which do not throw) can still be recognized as "the expected trap"
                uint initialSt1 = regs.ST1;

                // Step 4: Execute instruction(s)
                int maxInstructions = test.MaxInstructions > 0 ? test.MaxInstructions : 1;
                long totalCycles = 0;
                bool timedOut = false;
                bool trapOccurred = false;
                bool ignorableTrapRaised = false;
                string actualTrapType = null;
                // The exact condition bit(s) raised. Each trap name stands for one status bit
                // (ND-05.009.4 section 6.5, Table 9); a case that gives expectedTrapBits is checked
                // on the bits as well, as the C reference runner does (nd500x test/test_conformance.c).
                ulong actualTrapBits = 0;

                try
                {
                    for (int instrNum = 1; instrNum <= maxInstructions; instrNum++)
                    {
                        long instrCycles = 0;
                        do
                        {
                            cpu.ExecuteOne();
                            instrCycles++;
                            totalCycles++;

                            if (totalCycles > 10000)
                            {
                                result.AddError($"Instruction execution exceeded 10000 clock cycles at PC=0x{regs.PC:X8} (after {instrNum - 1} of {maxInstructions} instructions)");
                                timedOut = true;
                                break;
                            }
                        }
                        while (false);

                        if (timedOut)
                            break;

                        // Detect newly-raised IGNORABLE traps (they set a status bit but never throw)
                        if (test.ExpectedTrap != null)
                        {
                            uint newlySetBits = regs.ST1 & ~initialSt1;
                            string ignorableTrapName = MapIgnorableTrapBitsToName(newlySetBits, out ulong ignorableBit);
                            if (ignorableTrapName != null)
                            {
                                trapOccurred = true;
                                ignorableTrapRaised = true;
                                actualTrapType = ignorableTrapName;
                                actualTrapBits = ignorableBit;
                                break;
                            }
                        }
                    }
                }
                catch (CPUException cpuEx)
                {
                    // Non-ignorable / fatal traps (ISE, IOS, XSE, PV, PGF, ...) abort the
                    // instruction and throw. CpuND500.ExecuteDecodedInstruction already
                    // restored regs.PC to the faulting instruction address before rethrowing.
                    trapOccurred = true;
                    actualTrapType = MapTrapConditionToName(cpuEx.TrapCondition);
                    actualTrapBits = (ulong)cpuEx.TrapCondition;
                }

                // Step 4.5: Check for unexpected memory changes (StrictMemory mode)
                if (test.StrictMemory && memorySnapshot != null)
                {
                    DetectUnexpectedMemoryChanges(mem, memorySnapshot, test.Initial, test.Final, result);
                }

                // Step 4.6: Validate trap expectations (mirrors the C reference runner)
                if (test.ExpectedTrap != null)
                {
                    if (!trapOccurred)
                    {
                        result.AddError($"Expected trap '{test.ExpectedTrap}' but no trap occurred");
                    }
                    else if (actualTrapType != test.ExpectedTrap)
                    {
                        result.AddError($"Trap type mismatch: expected '{test.ExpectedTrap}', got '{actualTrapType}'");
                    }
                    else if (test.ExpectedTrapBits.HasValue && actualTrapBits != test.ExpectedTrapBits.Value)
                    {
                        result.AddError($"Trap bits mismatch: expected 0x{test.ExpectedTrapBits.Value:X}, got 0x{actualTrapBits:X}");
                    }
                }
                else if (trapOccurred)
                {
                    result.AddError($"Unexpected trap occurred: '{actualTrapType}'");
                }

                // Step 5: Validate final state against JSON expected values.
                //
                // A NON-IGNORABLE trap aborts the instruction and leaves P on the instruction that
                // raised it, so the "final" a vector carries for such a case describes nothing the
                // machine reached and is not checked - the C reference runner has the same rule
                // (nd500x test/test_conformance.c). An IGNORABLE trap lets the instruction finish,
                // so its final state IS checked.
                bool nonIgnorableTrap = trapOccurred && !ignorableTrapRaised;
                if (test.Final != null && !nonIgnorableTrap)
                {
                    ValidateFinalState(regs, mem, test.Final, test.StUnchecked ?? 0u, result);
                }

                // Test passed if no errors were added
                result.Passed = result.Errors.Count == 0;
            }
            catch (Exception ex)
            {
                result.AddError($"Exception during test execution: {ex.Message}");
                result.Passed = false;
            }

            return result;
        }

        /// <summary>
        /// Map a thrown non-ignorable/fatal CpuND500.TrapCondition to the trap-type name
        /// string used by the corpus "expectedTrap" field (RetroCore.CPU.ND500.Tests.Validation.
        /// ComprehensiveTestFramework.TrapType enum names). One name per status bit, taken
        /// from the manual's own name for the bit (ND-05.009.4 section 6.5.3, Table 9: XSE
        /// index scaling error, IIC illegal instruction code, IOS illegal operand specifier,
        /// ISE instruction sequence error, PV protect violation, PGF page fault). Mirrors the C reference runner's
        /// trap->trap_name strings in test/test_instruction_validation.c.
        /// </summary>
        /// <param name="trap">The trap condition carried by the CPUException</param>
        /// <returns>Matching TrapType name, or the raw enum name if there is no mapping</returns>
        internal static string MapTrapConditionToName(CpuND500.TrapCondition trap)
        {
            switch (trap)
            {
                case CpuND500.TrapCondition.ISE: return "InstructionSequenceError";
                case CpuND500.TrapCondition.IOS: return "IllegalOperandSpecifier";
                case CpuND500.TrapCondition.IIC: return "IllegalInstructionCode";
                case CpuND500.TrapCondition.PV: return "ProtectViolation";
                case CpuND500.TrapCondition.PGF: return "PageFault";
                case CpuND500.TrapCondition.XSE: return "IndexScalingError";
                default: return trap.ToString();
            }
        }

        /// <summary>
        /// Detect a newly-set IGNORABLE trap status bit (these only set an ST1 flag and
        /// never throw a CPUException) and map it to the corpus "expectedTrap" name.
        /// Mirrors the C reference runner's ST1-flag polling in
        /// test/test_instruction_validation.c (checked only when a trap is expected).
        /// </summary>
        /// <param name="newlySetBits">ST1 bits that were 0 before execution and are now 1</param>
        /// <returns>Matching TrapType name, or null if none of the tracked bits were set</returns>
        private static string MapIgnorableTrapBitsToName(uint newlySetBits, out ulong bit)
        {
            // The first newly set bit in this order wins, the same order as the C reference runner.
            string name = MapIgnorableTrapBitsToName(newlySetBits);
            bit = 0;
            if (name == null)
            {
                return null;
            }

            CpuND500.TrapCondition[] order =
            {
                CpuND500.TrapCondition.DZ, CpuND500.TrapCondition.IOV, CpuND500.TrapCondition.FO,
                CpuND500.TrapCondition.FU, CpuND500.TrapCondition.IVO, CpuND500.TrapCondition.BO,
                CpuND500.TrapCondition.O, CpuND500.TrapCondition.STO, CpuND500.TrapCondition.STU,
                CpuND500.TrapCondition.DR, CpuND500.TrapCondition.IX,
            };
            for (int i = 0; i < order.Length; i++)
            {
                if ((newlySetBits & (uint)order[i]) != 0)
                {
                    bit = (ulong)order[i];
                    break;
                }
            }

            return name;
        }

        private static string MapIgnorableTrapBitsToName(uint newlySetBits)
        {
            if ((newlySetBits & (uint)CpuND500.TrapCondition.DZ) != 0) return "DivisionByZero";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.IOV) != 0) return "IllegalOperandValue";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.FO) != 0) return "FloatingOverflow";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.FU) != 0) return "FloatingUnderflow";
            // IVO(11) and O(9) were missing, so an invalid operation and an integer overflow both
            // read as "no trap occurred" however the instruction behaved: about 250 corpus rows,
            // the mathematical functions' invalid exits and MIN divided by -1 among them. The C
            // reference runner's table has both (nd500x test/test_conformance.c), and so do DR(25)
            // and IX(26), which are ignorable per manual 6.5.3.
            if ((newlySetBits & (uint)CpuND500.TrapCondition.IVO) != 0) return "InvalidOperation";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.BO) != 0) return "BcdOverflow";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.O) != 0) return "IntegerOverflow";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.STO) != 0) return "StackOverflow";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.STU) != 0) return "StackUnderflow";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.DR) != 0) return "DescriptorRange";
            if ((newlySetBits & (uint)CpuND500.TrapCondition.IX) != 0) return "IllegalIndex";
            return null;
        }

        /// <summary>
        /// Apply initial state to CPU registers and memory
        /// </summary>
        private static void ApplyState(CpuND500 cpu, Registers regs, RetroCore.SystemBus.SystemBus mem, ND500State state)
        {
            if (state.Regs != null)
            {
                var regState = state.Regs;

                // Integer registers (I1-I4)
                if (regState.I1.HasValue) regs.I1 = regState.I1.Value;
                if (regState.I2.HasValue) regs.I2 = regState.I2.Value;
                if (regState.I3.HasValue) regs.I3 = regState.I3.Value;
                if (regState.I4.HasValue) regs.I4 = regState.I4.Value;

                // Float accumulator registers (A1-A4)
                if (regState.A1.HasValue) regs.A1 = regState.A1.Value;
                if (regState.A2.HasValue) regs.A2 = regState.A2.Value;
                if (regState.A3.HasValue) regs.A3 = regState.A3.Value;
                if (regState.A4.HasValue) regs.A4 = regState.A4.Value;

                // Float extension registers (E1-E4)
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

                // The trap enable registers. The corpus seeds them for the store and load
                // instructions that name them, and for the trap delivery cases, but ApplyState
                // never applied them: "ote1=: I1" read a register that had stayed zero.
                if (regState.OTE1.HasValue) regs.OTE1 = regState.OTE1.Value;
                if (regState.OTE2.HasValue) regs.OTE2 = regState.OTE2.Value;
                if (regState.MTE1.HasValue) regs.MTE1 = regState.MTE1.Value;
                if (regState.MTE2.HasValue) regs.MTE2 = regState.MTE2.Value;
                if (regState.CTE1.HasValue) regs.CTE1 = regState.CTE1.Value;
                if (regState.CTE2.HasValue) regs.CTE2 = regState.CTE2.Value;
                if (regState.TEMM1.HasValue) regs.TEMM1 = regState.TEMM1.Value;
                if (regState.TEMM2.HasValue) regs.TEMM2 = regState.TEMM2.Value;
            }

            // The page tables the page-bit instructions read: RWIP, RPGU, ZWIP and ZPGU answer
            // out of the emulator's own PGU and WIP bit arrays, so a case that expects a bit set
            // has to seed it. Each entry is a [page, bit] pair.
            // ND-100 memory, which RIOM reads through the bridge. Each entry is an
            // [ND-100 word address, halfword] pair; the vectors seed the source data there.
            if (state.Nd100Memory != null)
            {
                for (int i = 0; i < state.Nd100Memory.Length; i++)
                {
                    if (state.Nd100Memory[i].Length < 2) continue;
                    cpu.WriteND100Word((uint)state.Nd100Memory[i][0], (ushort)state.Nd100Memory[i][1]);
                }
            }

            // Cleared first, then the listed bits set: an ordinary fetch or data access marks
            // pages too, so a case can only be read against the pages it names.
            cpu.ClearAllPGUBits();
            cpu.ClearAllWIPBits();
            if (state.Pgu != null)
            {
                for (int i = 0; i < state.Pgu.Length; i++)
                {
                    if (state.Pgu[i].Length != 2 || state.Pgu[i][1] == 0) continue;
                    cpu.SetPGUBit((uint)state.Pgu[i][0]);
                }
            }
            if (state.Wip != null)
            {
                for (int i = 0; i < state.Wip.Length; i++)
                {
                    if (state.Wip[i].Length != 2 || state.Wip[i][1] == 0) continue;
                    cpu.SetWIPBit((uint)state.Wip[i][0]);
                }
            }

            // Apply memory state
            // Each entry is [address, value] where value can be byte, halfword, or word
            // Multi-byte values are written in big-endian order (ND500 is big-endian)
            if (state.Ram != null)
            {
                for (int i = 0; i < state.Ram.Length; i++)
                {
                    var memEntry = state.Ram[i];
                    if (memEntry.Length == 2)
                    {
                        uint address = (uint)memEntry[0];
                        long value = memEntry[1];

                        // Determine width based on value range and write in big-endian
                        if (value >= -128 && value <= 255)
                        {
                            // Single byte
                            mem.WriteMemory(address, (byte)(value & 0xFF));
                        }
                        else if (value >= -32768 && value <= 65535)
                        {
                            // Halfword (2 bytes) - big-endian
                            mem.WriteMemory(address, (byte)((value >> 8) & 0xFF));
                            mem.WriteMemory(address + 1, (byte)(value & 0xFF));
                        }
                        else
                        {
                            // Word (4 bytes) - big-endian
                            uint uval = (uint)value;
                            mem.WriteMemory(address, (byte)((uval >> 24) & 0xFF));
                            mem.WriteMemory(address + 1, (byte)((uval >> 16) & 0xFF));
                            mem.WriteMemory(address + 2, (byte)((uval >> 8) & 0xFF));
                            mem.WriteMemory(address + 3, (byte)(uval & 0xFF));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Validate final CPU state matches expected state
        /// Uses sparse validation - only checks registers that appear in JSON
        /// </summary>
        private static void ValidateFinalState(Registers regs, RetroCore.SystemBus.SystemBus mem, ND500State expectedState, uint stUnchecked, TestResult result)
        {
            if (expectedState.Regs == null)
                return;

            var regState = expectedState.Regs;

            // If empty final state, don't validate anything
            if (regState.IsEmptyFinalState())
                return;

            // Validate only registers that were explicitly set in JSON
            if (regState.WasExplicitlySet("i1") && regs.I1 != regState.I1.Value)
                result.AddError($"I1 mismatch: expected 0x{regState.I1.Value:X8}, got 0x{regs.I1:X8}");

            if (regState.WasExplicitlySet("i2") && regs.I2 != regState.I2.Value)
                result.AddError($"I2 mismatch: expected 0x{regState.I2.Value:X8}, got 0x{regs.I2:X8}");

            if (regState.WasExplicitlySet("i3") && regs.I3 != regState.I3.Value)
                result.AddError($"I3 mismatch: expected 0x{regState.I3.Value:X8}, got 0x{regs.I3:X8}");

            if (regState.WasExplicitlySet("i4") && regs.I4 != regState.I4.Value)
                result.AddError($"I4 mismatch: expected 0x{regState.I4.Value:X8}, got 0x{regs.I4:X8}");

            if (regState.WasExplicitlySet("a1") && regs.A1 != regState.A1.Value)
                result.AddError($"A1 mismatch: expected 0x{regState.A1.Value:X8}, got 0x{regs.A1:X8}");

            if (regState.WasExplicitlySet("a2") && regs.A2 != regState.A2.Value)
                result.AddError($"A2 mismatch: expected 0x{regState.A2.Value:X8}, got 0x{regs.A2:X8}");

            if (regState.WasExplicitlySet("a3") && regs.A3 != regState.A3.Value)
                result.AddError($"A3 mismatch: expected 0x{regState.A3.Value:X8}, got 0x{regs.A3:X8}");

            if (regState.WasExplicitlySet("a4") && regs.A4 != regState.A4.Value)
                result.AddError($"A4 mismatch: expected 0x{regState.A4.Value:X8}, got 0x{regs.A4:X8}");

            if (regState.WasExplicitlySet("e1") && regs.E1 != regState.E1.Value)
                result.AddError($"E1 mismatch: expected 0x{regState.E1.Value:X8}, got 0x{regs.E1:X8}");

            if (regState.WasExplicitlySet("e2") && regs.E2 != regState.E2.Value)
                result.AddError($"E2 mismatch: expected 0x{regState.E2.Value:X8}, got 0x{regs.E2:X8}");

            if (regState.WasExplicitlySet("e3") && regs.E3 != regState.E3.Value)
                result.AddError($"E3 mismatch: expected 0x{regState.E3.Value:X8}, got 0x{regs.E3:X8}");

            if (regState.WasExplicitlySet("e4") && regs.E4 != regState.E4.Value)
                result.AddError($"E4 mismatch: expected 0x{regState.E4.Value:X8}, got 0x{regs.E4:X8}");

            if (regState.WasExplicitlySet("pc") && regs.PC != regState.PC.Value)
                result.AddError($"PC mismatch: expected 0x{regState.PC.Value:X8}, got 0x{regs.PC:X8}");

            if (regState.WasExplicitlySet("p") && regs.P != regState.P.Value)
                result.AddError($"P mismatch: expected 0x{regState.P.Value:X8}, got 0x{regs.P:X8}");

            if (regState.WasExplicitlySet("l") && regs.L != regState.L.Value)
                result.AddError($"L mismatch: expected 0x{regState.L.Value:X8}, got 0x{regs.L:X8}");

            if (regState.WasExplicitlySet("b") && regs.B != regState.B.Value)
                result.AddError($"B mismatch: expected 0x{regState.B.Value:X8}, got 0x{regs.B:X8}");

            if (regState.WasExplicitlySet("r") && regs.R != regState.R.Value)
                result.AddError($"R mismatch: expected 0x{regState.R.Value:X8}, got 0x{regs.R:X8}");

            if (regState.WasExplicitlySet("st"))
            {
                // The case's stUnchecked bits (ST1 bit numbers, see ND500Test.StUnchecked) are left
                // out; every other bit of the 64-bit ST is compared.
                ulong actualST = regs.ST.ReadBits();
                ulong compareMask = ~(ulong)stUnchecked;
                if ((actualST & compareMask) != (regState.ST.Value & compareMask))
                    result.AddError($"ST mismatch: expected 0x{regState.ST.Value:X16}, got 0x{actualST:X16}");
            }

            if (regState.WasExplicitlySet("tos") && regs.TOS != regState.TOS.Value)
                result.AddError($"TOS mismatch: expected 0x{regState.TOS.Value:X8}, got 0x{regs.TOS:X8}");

            if (regState.WasExplicitlySet("ll") && regs.LL != regState.LL.Value)
                result.AddError($"LL mismatch: expected 0x{regState.LL.Value:X8}, got 0x{regs.LL:X8}");

            if (regState.WasExplicitlySet("hl") && regs.HL != regState.HL.Value)
                result.AddError($"HL mismatch: expected 0x{regState.HL.Value:X8}, got 0x{regs.HL:X8}");

            if (regState.WasExplicitlySet("tha") && regs.THA != regState.THA.Value)
                result.AddError($"THA mismatch: expected 0x{regState.THA.Value:X8}, got 0x{regs.THA:X8}");

            if (regState.WasExplicitlySet("ced") && regs.CED != regState.CED.Value)
                result.AddError($"CED mismatch: expected 0x{regState.CED.Value:X8}, got 0x{regs.CED:X8}");

            if (regState.WasExplicitlySet("cad") && regs.CAD != regState.CAD.Value)
                result.AddError($"CAD mismatch: expected 0x{regState.CAD.Value:X8}, got 0x{regs.CAD:X8}");

            if (regState.WasExplicitlySet("ps") && regs.PS != regState.PS.Value)
                result.AddError($"PS mismatch: expected 0x{regState.PS.Value:X8}, got 0x{regs.PS:X8}");

            // Validate memory state
            // Each entry is [address, value] where value can be byte, halfword, or word
            // RAM entries MUST be individual bytes (0-255)
            // Reject multi-byte values - test data must use individual byte entries
            if (expectedState.Ram != null)
            {
                foreach (var memEntry in expectedState.Ram)
                {
                    if (memEntry.Length == 2)
                    {
                        uint address = (uint)memEntry[0];
                        int expectedValue = memEntry[1];

                        // STRICT: Reject values outside byte range
                        // Multi-byte values must be split into individual byte entries
                        if (expectedValue < 0 || expectedValue > 255)
                        {
                            result.AddError(
                                $"INVALID TEST DATA: RAM[0x{address:X8}] has value {expectedValue} (0x{unchecked((uint)expectedValue):X8}) " +
                                $"which is outside byte range (0-255). Test generator must split multi-byte values into individual bytes.");
                            continue;
                        }

                        byte expected = (byte)expectedValue;
                        byte actual = mem.ReadMemory(address);
                        if (actual != expected)
                        {
                            result.AddError($"Memory[0x{address:X8}] mismatch: expected 0x{expected:X2}, got 0x{actual:X2}");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Capture memory snapshot (all non-zero bytes)
        /// Used for StrictMemory mode to detect unexpected memory changes
        /// </summary>
        private static Dictionary<uint, byte> CaptureMemorySnapshot(RetroCore.SystemBus.SystemBus mem)
        {
            var snapshot = new Dictionary<uint, byte>();

            // Scan entire 16MB address space for non-zero bytes
            // This is more efficient than cloning the entire array
            uint memSize = 16 * 1024 * 1024;
            for (uint addr = 0; addr < memSize; addr++)
            {
                byte value = mem.ReadMemory(addr);
                if (value != 0)
                {
                    snapshot[addr] = value;
                }
            }

            return snapshot;
        }

        /// <summary>
        /// Detect unexpected memory changes in StrictMemory mode
        /// Reports any memory writes not in initial or expected final.ram
        /// </summary>
        private static void DetectUnexpectedMemoryChanges(
            RetroCore.SystemBus.SystemBus mem,
            Dictionary<uint, byte> memorySnapshot,
            ND500State initialState,
            ND500State finalState,
            TestResult result)
        {
            // Build set of expected changed addresses from final.ram
            var expectedChanges = new HashSet<uint>();
            if (finalState?.Ram != null)
            {
                for (int i = 0; i < finalState.Ram.Length; i++)
                {
                    if (finalState.Ram[i].Length == 2)
                    {
                        uint address = (uint)finalState.Ram[i][0];
                        expectedChanges.Add(address);
                    }
                }
            }

            // Scan for changes compared to snapshot
            uint memSize = 16 * 1024 * 1024;
            int unexpectedChangeCount = 0;
            const int maxReportedChanges = 10; // Limit error spam

            for (uint addr = 0; addr < memSize; addr++)
            {
                byte currentValue = mem.ReadMemory(addr);
                byte snapshotValue = memorySnapshot.ContainsKey(addr) ? memorySnapshot[addr] : (byte)0;

                // Check if this byte changed
                if (currentValue != snapshotValue)
                {
                    // If this address is in expected changes, it's OK
                    if (expectedChanges.Contains(addr))
                        continue;

                    // Unexpected change detected
                    unexpectedChangeCount++;
                    if (unexpectedChangeCount <= maxReportedChanges)
                    {
                        result.AddError($"Unexpected memory write: [0x{addr:X8}] changed from 0x{snapshotValue:X2} to 0x{currentValue:X2}");
                    }
                }
            }

            // Report total if we exceeded the limit
            if (unexpectedChangeCount > maxReportedChanges)
            {
                result.AddError($"... and {unexpectedChangeCount - maxReportedChanges} more unexpected memory changes (total: {unexpectedChangeCount})");
            }
        }

        /// <summary>
        /// Assert test results for NUnit integration
        /// </summary>
        public static void AssertTestResults(TestSuiteResults results)
        {
            if (!results.AllTestsPassed)
            {
                var errorMessage = $"Test suite failed: {results.FailedTests}/{results.TotalTests} tests failed\n\n";

                // Iterate through failed tests (avoiding LINQ Where)
                for (int i = 0; i < results.TestResults.Count; i++)
                {
                    var testResult = results.TestResults[i];
                    if (!testResult.Passed)
                    {
                        errorMessage += $"Test #{testResult.TestIndex}: {testResult.TestName}\n";
                        errorMessage += $"  Assembly: {testResult.TestName}\n";

                        // Format bytes without LINQ Select
                        errorMessage += "  Bytes:";
                        for (int j = 0; j < testResult.ExpectedBytes.Length; j++)
                        {
                            errorMessage += $" 0x{testResult.ExpectedBytes[j]:X2}";
                        }
                        errorMessage += "\n";

                        foreach (var error in testResult.Errors)
                        {
                            errorMessage += $"  ERROR: {error}\n";
                        }

                        errorMessage += "\n";
                    }
                }

                Assert.Fail(errorMessage);
            }
        }
    }

    /// <summary>
    /// Results from executing a test suite
    /// </summary>
    public class TestSuiteResults
    {
        public string FilePath { get; set; } = "";
        public string FileName { get; set; } = "";
        public int TotalTests { get; set; }
        public int PassedTests
        {
            get
            {
                int count = 0;
                for (int i = 0; i < TestResults.Count; i++)
                {
                    if (TestResults[i].Passed)
                        count++;
                }
                return count;
            }
        }
        public int FailedTests
        {
            get
            {
                int count = 0;
                for (int i = 0; i < TestResults.Count; i++)
                {
                    if (!TestResults[i].Passed)
                        count++;
                }
                return count;
            }
        }
        public bool AllTestsPassed => FailedTests == 0 && LoadErrors.Count == 0;
        public List<TestResult> TestResults { get; } = new List<TestResult>();
        public List<string> LoadErrors { get; } = new List<string>();

        public void AddTestResult(TestResult result)
        {
            TestResults.Add(result);
        }

        public void AddError(string error)
        {
            LoadErrors.Add(error);
        }

        public override string ToString()
        {
            if (LoadErrors.Count > 0)
            {
                return $"Failed to load {FileName}: {string.Join("; ", LoadErrors)}";
            }

            return $"{FileName}: {PassedTests}/{TotalTests} passed, {FailedTests} failed";
        }
    }

    /// <summary>
    /// Result from executing a single test
    /// </summary>
    public class TestResult
    {
        public int TestIndex { get; set; }
        public string TestName { get; set; } = "";
        public int[] ExpectedBytes { get; set; } = Array.Empty<int>();
        public bool Passed { get; set; }
        public List<string> Errors { get; } = new List<string>();

        public void AddError(string error)
        {
            Errors.Add(error);
        }

        public override string ToString()
        {
            if (Passed)
                return $"Test #{TestIndex} PASSED: {TestName}";

            return $"Test #{TestIndex} FAILED: {TestName}\n  {string.Join("\n  ", Errors)}";
        }
    }
}
