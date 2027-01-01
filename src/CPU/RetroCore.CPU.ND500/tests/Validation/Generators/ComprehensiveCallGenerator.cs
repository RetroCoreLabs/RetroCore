//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for CALL instruction class
    ///
    /// CALL instructions include:
    /// - callg - Call global (with index table)
    /// - call - Subroutine call
    /// - entm, entd, ents, entsn, entf, entfn, entt, entb - Entry instructions
    /// - ret, retk, retd, rett, retb, retbk - Return instructions
    /// - ifkret - Conditional return if key
    /// - chain - Chain to another routine
    /// </summary>
    public class ComprehensiveCallGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "CALL";

        private const int SIZE_CALL = 2;

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                // Call instructions
                case "call":
                    scenarios.AddRange(GenerateCallScenarios(variant, dataType));
                    break;
                case "callg":
                    scenarios.AddRange(GenerateCallgScenarios(variant, dataType));
                    break;

                // Entry instructions (setup stack frame)
                case "entm":
                case "entd":
                case "ents":
                case "entsn":
                case "entf":
                case "entfn":
                case "entt":
                case "entb":
                    scenarios.AddRange(GenerateEntryScenarios(variant, dataType, mnemonic));
                    break;

                // Return instructions
                case "ret":
                case "retk":
                case "retd":
                case "rett":
                case "retb":
                case "retbk":
                    scenarios.AddRange(GenerateReturnScenarios(variant, dataType, mnemonic));
                    break;

                // Conditional return
                case "ifkret":
                    scenarios.AddRange(GenerateIfkretScenarios(variant, dataType));
                    break;

                // Chain
                case "chain":
                    scenarios.AddRange(GenerateChainScenarios(variant, dataType));
                    break;
            }

            return scenarios;
        }

        #region CALL Scenarios

        private List<ComprehensiveTestScenario> GenerateCallScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Call to various addresses
            uint[] targetAddresses = { 0x1100, 0x2000, 0x3000 };

            for (int i = 0; i < targetAddresses.Length; i++)
            {
                scenarios.Add(CreateCallScenario(variant, targetAddresses[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateCallScenario(InstructionSpec variant, uint targetAddress)
        {
            // CALL requires 3 operands: <addr>,<numargs>,<arg>
            // Use 0 arguments for basic test
            string assembly = $"call ${targetAddress},$0,$0";
            uint stackBase = 0x10000;
            uint initialTos = stackBase + 0x100;

            // CALL instruction size depends on operand encoding
            // With 3 constant operands ($target,$0,$0), size is approximately 6-8 bytes
            uint returnAddress = DefaultPC + 8; // Approximate

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Call_{targetAddress:X}",
                Category = "Call",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "call",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = stackBase;
            scenario.InitialRegisters["tos"] = initialTos;

            // Set up initial stack frame at B
            scenario.InitialMemory[stackBase + 0] = 0;                  // PREVB
            scenario.InitialMemory[stackBase + 4] = 0;                  // RETA (will be overwritten)
            scenario.InitialMemory[stackBase + 8] = stackBase + 0x20;   // SP

            // Set up valid entry point opcode at target address
            // CALL/CALLG validates that target is a valid entry instruction:
            // - ENTS (0xB8), ENTSN (0xBA), ENTT (0xBC), ENTB (0xBD)
            // - ENTD (0x9C), ENTF (0xDD), ENTFN (0xDE), ENTM (0xDF)
            // Use InitialMemory for simple tests (without MMU, program/data map to same location)
            // Use InitialProgramMemory only for separate program-vs-data-space regression tests
            scenario.InitialMemory[targetAddress] = 0xB8;  // ENTS opcode

            // After CALL: PC = target, return address stored
            scenario.ExpectedRegisters["pc"] = targetAddress;
            scenario.ExpectedRegisters["b"] = stackBase;  // B unchanged until ENT

            scenario.Tags.Add("call");
            scenario.Tags.Add("subroutine");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region CALLG Scenarios

        private List<ComprehensiveTestScenario> GenerateCallgScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // CALLG - call with general operand (address value is target)
            // Use reasonable target addresses (not 0 which is typically invalid)
            scenarios.Add(CreateCallgScenario(variant, 0x2000));
            scenarios.Add(CreateCallgScenario(variant, 0x3000));
            scenarios.Add(CreateCallgScenario(variant, 0x4000));

            // ARGUMENT-PASSING regression guard (added 2026-08-10). Every CALLG case above uses
            // ZERO arguments and asserts only PC - so the RETURN ADDRESS (L) after a CALLG that
            // passes arguments was checked by NOTHING. That is exactly the field the microword
            // CALLG-with-args bug corrupted: it never consumed the argument operands, so L (and the
            // MON stop's NUMPA / saved-P) sat one operand short - mid-instruction. Fixed in the
            // microword CpuND5000UC 2026-08-10 (RetroCore commit 04215c62c); nd500x and the functional
            // CpuND500 were already correct. These vectors lock all three cores on the arg'd-CALLG
            // return address so the divergence can never come back unseen. See task SYNC-1/SYNC-2.
            scenarios.Add(CreateCallgOneArgScenario(variant, 0x2000));
            scenarios.Add(CreateCallgOneArgScenario(variant, 0x3000));

            // CRITICAL REGRESSION: Program vs Data space entry opcode validation
            // Bug fixed 2025-12-31: CALLG was using ReadMemory (data space) instead of
            // FetchMemory (program space) to validate entry point opcode.
            // Reference: ND-500 Reference Manual, Chapter 2 (Memory Architecture)
            //
            // NOTE: These tests require full MMU configuration in the test runner.
            // Currently disabled until test runner MMU support is complete.
            // The fix is validated by DOM file execution test: Test_NCA06_CALL_Investigation
            // scenarios.AddRange(CreateCallgProgramSpaceTests(variant));

            return scenarios;
        }

        /// <summary>
        /// CALLG WITH ONE ARGUMENT - the arg-passing form whose RETURN ADDRESS the microword
        /// CALLG bug corrupted (fixed 2026-08-10). The argument <c>b.16</c> is a local (B+16)
        /// MEMORY operand - a legal CALLG argument (registers/constants are illegal). The C# ND500
        /// assembler accepts exactly one arg operand for CALL/CALLG (two-arg forms fail to assemble,
        /// verified 2026-08-10), and one argument is sufficient: the regression is purely that the
        /// return address must advance PAST the argument operand.
        ///
        /// The return address is computed from the ACTUAL assembled length (not hardcoded), so the
        /// vector stays correct whatever encoding the assembler chooses for the target constant.
        /// The case runs the ENTS too. What L holds between a call and its entry point is not the business of a program: the microprogram of the
        /// ND-500 has the address of the argument list there. After the ENTS the return address is in L and in B.RETA, and the address of the
        /// argument in the new data field (13.11).
        /// </summary>
        private ComprehensiveTestScenario CreateCallgOneArgScenario(InstructionSpec variant, uint targetAddress)
        {
            string assembly = $"callg ${targetAddress},$1,b.16";

            // Return address = PC after the WHOLE instruction, including the b.16 argument operand.
            // Assemble it to learn the exact byte length rather than assuming an encoding.
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            uint instrLen = (assembled.Success && assembled.Bytes != null) ? (uint)assembled.Bytes.Length : 6u;
            uint returnAddress = DefaultPC + instrLen;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Callg_OneArg_{targetAddress:X}",
                Category = "Callg",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "callg",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
                Description = "CALLG with one memory-operand argument: the return address in L must be "
                              + "PAST the argument operand. Regression guard for the microword CALLG-args "
                              + "bug (return address left one operand short). Args pass by ADDRESS.",
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = STACK_BASE;                 // b.16 resolves to B+16 inside the frame
            scenario.InitialRegisters["tos"] = STACK_BASE + 0x10000;

            // ENTS 64:B at the target, and B.SP of the caller.
            const uint newB = STACK_BASE + 0x100;
            const uint stackDemand = 0x40;
            scenario.MaxInstructions = 2;
            scenario.InitialMemory[targetAddress] = 0xB8;
            scenario.InitialMemory[targetAddress + 1] = 0xCD;
            scenario.InitialMemory[targetAddress + 2] = (byte)stackDemand;
            SetWord(scenario.InitialMemory, STACK_BASE + 8, newB);

            // The guard: L holds the return address PAST the argument.
            scenario.ExpectedRegisters["pc"] = targetAddress + 3;
            scenario.ExpectedRegisters["l"] = returnAddress;
            scenario.ExpectedRegisters["b"] = newB;
            SetWord(scenario.ExpectedMemory, newB, STACK_BASE);                     // B.PREVB
            SetWord(scenario.ExpectedMemory, newB + 4, returnAddress);              // B.RETA
            SetWord(scenario.ExpectedMemory, newB + 8, newB + stackDemand);         // B.SP
            SetWord(scenario.ExpectedMemory, newB + 16, 1);                         // B.N
            SetWord(scenario.ExpectedMemory, newB + 20, STACK_BASE + 16);           // the address of the argument

            scenario.Tags.Add("call");
            scenario.Tags.Add("global");
            scenario.Tags.Add("arguments");
            scenario.Tags.Add("return_address");
            scenario.Tags.Add("regression");

            scenario.GenerateId();
            return scenario;
        }

        private static void SetWord(Dictionary<uint, uint> memory, uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                memory[address + (uint)i] = (value >> (24 - 8 * i)) & 0xFF;
            }
        }

        /// <summary>
        /// Generate CALLG tests that validate entry opcode is read from PROGRAM space.
        ///
        /// On ND-500, program and data use separate capability tables (PMON vs DMON).
        /// CALLG must read the entry opcode from PROGRAM space to validate the target
        /// is a valid entry point (ENTS/ENTM/etc).
        ///
        /// Bug fixed 2025-12-31: CALLG used ReadMemory (data space) which caused ISE trap
        /// when program and data segments had different content at the same virtual address.
        ///
        /// These tests set up:
        /// - Program space (program_ram): Valid ENTS opcode (0xB8) at target address
        /// - Data space (ram): Invalid opcode (0x00) at same target address
        ///
        /// If CALLG correctly uses FetchMemory (program space): Succeeds
        /// If CALLG incorrectly uses ReadMemory (data space): ISE trap (wrong opcode)
        /// </summary>
        private List<ComprehensiveTestScenario> CreateCallgProgramSpaceTests(InstructionSpec variant)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Entry point opcodes (from ND-500 Reference Manual)
            const byte ENTS_OPCODE = 0xB8;   // Entry standard
            const byte ENTM_OPCODE = 0xDF;   // Entry module
            const byte INVALID_OPCODE = 0x00; // Invalid/zero opcode

            // Target address for CALLG - must be in a segment that can have
            // different program/data mappings. Use segment 1 (0x08xxxxxx)
            uint[] targetAddresses = new uint[] { 0x08002000, 0x08003000 };

            foreach (var targetAddr in targetAddresses)
            {
                // Test 1: ENTS opcode in program space, zeros in data space
                // Should SUCCEED if reading from correct (program) space
                var successScenario = new ComprehensiveTestScenario
                {
                    Name = $"CALLG_ProgramSpace_ENTS_At_{targetAddr:X8}",
                    Category = "ProgramDataSpaceValidation",
                    Assembly = $"callg ${targetAddr},$0,$0",
                    DataType = "W",
                    Mnemonic = "callg",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = 0,
                    ExpectedTrap = TrapType.None,  // Should succeed with correct space
                    ValidateNoTrap = true,
                    Description = "CALLG reads entry opcode from PROGRAM space where ENTS exists. " +
                                  "Data space has zeros. Tests fix for bug where ReadMemory was used instead of FetchMemory.",
                };

                successScenario.InitialRegisters["pc"] = DefaultPC;
                successScenario.InitialRegisters["st"] = 0;

                // PROGRAM space: valid ENTS opcode at target
                // The second byte (0x18) is the stack demand operand for ENTS
                successScenario.InitialProgramMemory[targetAddr] = ENTS_OPCODE;
                successScenario.InitialProgramMemory[targetAddr + 1] = 0x18;  // ENTS operand

                // DATA space: zeros (invalid opcode) at same virtual address
                successScenario.InitialMemory[targetAddr] = INVALID_OPCODE;
                successScenario.InitialMemory[targetAddr + 1] = INVALID_OPCODE;

                // Expected: CALLG succeeds, PC jumps to target
                successScenario.ExpectedRegisters["pc"] = targetAddr;

                successScenario.Tags.Add("regression");
                successScenario.Tags.Add("program_space");
                successScenario.Tags.Add("data_space");
                successScenario.Tags.Add("mmu");
                successScenario.Tags.Add("critical");
                successScenario.Tags.Add("bug_fix_2025_12_31");

                successScenario.GenerateId();
                scenarios.Add(successScenario);

                // Test 2: ENTM opcode in program space, different invalid in data space
                var entmScenario = new ComprehensiveTestScenario
                {
                    Name = $"CALLG_ProgramSpace_ENTM_At_{targetAddr:X8}",
                    Category = "ProgramDataSpaceValidation",
                    Assembly = $"callg ${targetAddr},$0,$0",
                    DataType = "W",
                    Mnemonic = "callg",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = 0,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                    Description = "CALLG to ENTM entry point, validates program space read.",
                };

                entmScenario.InitialRegisters["pc"] = DefaultPC;
                entmScenario.InitialRegisters["st"] = 0;

                // PROGRAM space: valid ENTM opcode
                entmScenario.InitialProgramMemory[targetAddr] = ENTM_OPCODE;
                entmScenario.InitialProgramMemory[targetAddr + 1] = 0x00;

                // DATA space: zeros
                entmScenario.InitialMemory[targetAddr] = INVALID_OPCODE;

                entmScenario.ExpectedRegisters["pc"] = targetAddr;

                entmScenario.Tags.Add("regression");
                entmScenario.Tags.Add("program_space");
                entmScenario.GenerateId();
                scenarios.Add(entmScenario);
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateCallgScenario(InstructionSpec variant, uint targetAddress)
        {
            // CALLG requires 3 operands: <addr>,<numargs>,<arg>
            // Unlike CALL which has a direct operand, CALLG uses a GENERAL operand
            // for the target address - meaning the VALUE of the operand IS the target.
            // With a constant like $8192, the constant value itself is the target address.
            string assembly = $"callg ${targetAddress},$0,$0";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Callg_{targetAddress:X}",
                Category = "Callg",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "callg",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Set up valid entry point opcode at target address
            // CALL/CALLG validates that target is a valid entry instruction:
            // - ENTS (0xB8), ENTSN (0xBA), ENTT (0xBC), ENTB (0xBD)
            // - ENTD (0x9C), ENTF (0xDD), ENTFN (0xDE), ENTM (0xDF)
            // Use InitialMemory for simple tests (without MMU, program/data map to same location)
            // Use InitialProgramMemory only for separate program-vs-data-space regression tests
            scenario.InitialMemory[targetAddress] = 0xB8;  // ENTS opcode

            // CALLG jumps to the operand value directly (not indirectly)
            scenario.ExpectedRegisters["pc"] = targetAddress;

            scenario.Tags.Add("call");
            scenario.Tags.Add("global");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Entry Instruction Scenarios

        // Stack demand test values (in BYTES - critical for bug detection)
        // Per ND-05.009.4 Section 13.10: stack_demand is in BYTES, NOT words
        // If buggy (multiplied by 4), these would cause different B.SP values
        private static readonly uint[] StackDemandTestValues = new uint[]
        {
            0x20,   // 32 bytes - buggy would be 128
            0x40,   // 64 bytes - buggy would be 256
            0x50,   // 80 bytes - buggy would be 320
            0x92,   // 146 bytes (exact scenario from debug) - buggy would be 584
            0x100,  // 256 bytes - buggy would be 1024
        };

        private List<ComprehensiveTestScenario> GenerateEntryScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Test 1: ISE trap when ENT not preceded by CALL
            scenarios.Add(CreateEntryScenarioExpectingTrap(variant, mnemonic));

            // Test 2-N: Stack demand validation (bytes not words)
            // These tests require PendingCallReturnAddress to be set
            // The test framework needs to handle this special setup
            switch (mnemonic)
            {
                case "ents":
                    scenarios.AddRange(CreateEntsStackDemandScenarios(variant));
                    break;
                case "entsn":
                    scenarios.AddRange(CreateEntsnStackDemandScenarios(variant));
                    break;
                case "entm":
                    scenarios.AddRange(CreateEntmStackDemandScenarios(variant));
                    break;
            }

            return scenarios;
        }

        /// <summary>
        /// ENTS stack_demand validation tests
        /// CRITICAL: Validates stack_demand is in BYTES (not words)
        /// Per ND-05.009.4 Section 13.10
        /// </summary>
        private List<ComprehensiveTestScenario> CreateEntsStackDemandScenarios(InstructionSpec variant)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint newFrameBase = STACK_BASE + 0x200;  // Where new frame will be (B.SP value)
            uint returnAddr = 0x5000;

            foreach (var demand in StackDemandTestValues)
            {
                uint expectedSP = newFrameBase + demand;  // CORRECT: bytes
                uint buggyValue = newFrameBase + (demand * 4);  // WRONG: if treated as words

                var scenario = new ComprehensiveTestScenario
                {
                    Name = $"ENTS_StackDemand_0x{demand:X}_Bytes",
                    Category = "ents_stack_demand",
                    Assembly = $"ents ${demand}",
                    DataType = "W",
                    Mnemonic = "ents",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = 0,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                    Description = $"ENTS ${demand} allocates {demand} BYTES. Expected B.SP=0x{expectedSP:X}, buggy=0x{buggyValue:X}",
                    // Special flag to indicate test needs PendingCallReturnAddress setup
                    RequiresCallContext = true,
                };

                scenario.InitialRegisters["pc"] = DefaultPC;
                scenario.InitialRegisters["st"] = 0;
                scenario.InitialRegisters["b"] = STACK_BASE;
                scenario.InitialRegisters["tos"] = STACK_BASE + 0x10000;

                // Set up initial stack frame
                scenario.InitialMemory[STACK_BASE + 0] = 0;              // PREVB
                scenario.InitialMemory[STACK_BASE + 4] = 0;              // RETA
                scenario.InitialMemory[STACK_BASE + 8] = newFrameBase;   // SP - new frame starts here
                scenario.InitialMemory[STACK_BASE + 12] = 0;             // AUX
                scenario.InitialMemory[STACK_BASE + 16] = 0;             // N

                // Expected final state
                scenario.ExpectedRegisters["b"] = newFrameBase;  // B moves to new frame
                scenario.ExpectedRegisters["l"] = returnAddr;    // L gets return address

                // Expected memory at new frame
                scenario.ExpectedMemory[newFrameBase + 0] = STACK_BASE;  // PREVB links to old
                scenario.ExpectedMemory[newFrameBase + 4] = returnAddr;  // RETA
                scenario.ExpectedMemory[newFrameBase + 8] = expectedSP;  // SP = newB + demand BYTES

                scenario.Tags.Add("call");
                scenario.Tags.Add("entry");
                scenario.Tags.Add("stack_demand");
                scenario.Tags.Add("bytes_not_words");
                scenario.Tags.Add("regression");

                scenario.GenerateId();
                scenarios.Add(scenario);
            }

            // Add specific regression test for the exact bug scenario
            scenarios.Add(CreateEntsRegressionScenario(variant, newFrameBase));

            // Documented: stack overflow (STO). The ENTS section states the rule
            // outright - the condition arises "if B + <stack demand> is greater
            // than or equal to TOS". Every scenario above sets TOS to
            // STACK_BASE + 0x10000, far above any demand tested, so none of them
            // could ever reach it.
            scenarios.Add(CreateEntryStackOverflowScenario(variant, "ents", "ents $0x40", 0x40));

            return scenarios;
        }

        /// <summary>
        /// Build the documented stack-overflow case for an entry instruction.
        /// </summary>
        /// <remarks>
        /// TOS is put BELOW the frame base rather than at some computed boundary.
        /// The manual writes the rule against "B", while the frame the instruction
        /// actually builds starts at B.SP, and those are different addresses - so a
        /// case tuned to sit exactly on the boundary would be betting on which
        /// pointer the rule means. Putting TOS below both makes the condition true
        /// under either reading, which is what we can honestly claim the manual
        /// says. Pinning the exact boundary needs a microcode ruling first.
        ///
        /// Asserts the condition only - no expected registers or memory. Where the
        /// frame is left when the allocation is refused is not documented.
        /// </remarks>
        private ComprehensiveTestScenario CreateEntryStackOverflowScenario(
            InstructionSpec variant, string mnemonic, string assembly, uint demand)
        {
            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_documented_StackOverflow_demand0x{demand:X}",
                Category = "DocumentedTrap",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = TrapType.StackOverflow,
                ExpectedTrapBits = 1UL << 27,   // STO
                ValidateNoTrap = false,
                Description = $"{mnemonic} with TOS below the frame base - documented stack overflow",
                RequiresCallContext = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = STACK_BASE;
            scenario.InitialRegisters["tos"] = STACK_BASE;   // no room at all

            // Same frame header the passing ENTS cases use, so the only thing
            // different about this case is TOS.
            scenario.InitialMemory[STACK_BASE + 0] = 0;                    // PREVB
            scenario.InitialMemory[STACK_BASE + 4] = 0;                    // RETA
            scenario.InitialMemory[STACK_BASE + 8] = STACK_BASE + 0x200;   // SP
            scenario.InitialMemory[STACK_BASE + 12] = 0;                   // AUX
            scenario.InitialMemory[STACK_BASE + 16] = 0;                   // N

            scenario.Tags.Add("call");
            scenario.Tags.Add("entry");
            scenario.Tags.Add("documented-trap");
            scenario.Tags.Add("stack_overflow");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateEntsRegressionScenario(InstructionSpec variant, uint newFrameBase)
        {
            // Exact scenario from the bug: ENTS $0x92 (146 bytes)
            // The 796 byte B register difference was caused by cumulative 4x allocation
            uint demand = 0x92;
            uint expectedSP = newFrameBase + demand;

            var scenario = new ComprehensiveTestScenario
            {
                Name = "ENTS_Regression_0x92_ExactBugScenario",
                Category = "ents_regression",
                Assembly = $"ents ${demand}",
                DataType = "W",
                Mnemonic = "ents",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
                Description = "REGRESSION: Value 0x92 exposed stack_demand*4 bug causing 796 byte B discrepancy",
                RequiresCallContext = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = STACK_BASE;
            scenario.InitialRegisters["tos"] = STACK_BASE + 0x10000;  // Stack limit
            scenario.InitialMemory[STACK_BASE + 8] = newFrameBase;

            scenario.ExpectedRegisters["b"] = newFrameBase;
            scenario.ExpectedMemory[newFrameBase + 8] = expectedSP;

            scenario.Tags.Add("regression");
            scenario.Tags.Add("critical");
            scenario.Tags.Add("bug_fix_validation");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// ENTSN stack_demand validation tests
        /// </summary>
        private List<ComprehensiveTestScenario> CreateEntsnStackDemandScenarios(InstructionSpec variant)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint newFrameBase = STACK_BASE + 0x200;
            uint maxArgs = 3;

            foreach (var demand in StackDemandTestValues)
            {
                uint expectedSP = newFrameBase + demand;

                var scenario = new ComprehensiveTestScenario
                {
                    Name = $"ENTSN_StackDemand_0x{demand:X}_MaxArgs{maxArgs}",
                    Category = "entsn_stack_demand",
                    Assembly = $"entsn ${demand},${maxArgs}",
                    DataType = "W",
                    Mnemonic = "entsn",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = 0,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                    RequiresCallContext = true,
                };

                scenario.InitialRegisters["pc"] = DefaultPC;
                scenario.InitialRegisters["b"] = STACK_BASE;
                scenario.InitialRegisters["tos"] = STACK_BASE + 0x10000;  // Stack limit
                scenario.InitialMemory[STACK_BASE + 8] = newFrameBase;

                scenario.ExpectedRegisters["b"] = newFrameBase;
                scenario.ExpectedMemory[newFrameBase + 8] = expectedSP;

                scenario.Tags.Add("stack_demand");
                scenario.Tags.Add("arg_limiting");

                scenario.GenerateId();
                scenarios.Add(scenario);
            }

            return scenarios;
        }

        /// <summary>
        /// ENTM stack_demand validation tests
        /// </summary>
        private List<ComprehensiveTestScenario> CreateEntmStackDemandScenarios(InstructionSpec variant)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // ENTM uses different operands: bottom, main_demand, total_demand
            var demandCombos = new[]
            {
                (mainDemand: 0x100u, totalDemand: 0x1000u),
                (mainDemand: 0x200u, totalDemand: 0x2000u),
            };

            foreach (var (mainDemand, totalDemand) in demandCombos)
            {
                uint newStackBase = 0x20000;
                uint expectedSP = newStackBase + mainDemand;
                uint expectedTOS = newStackBase + totalDemand;

                var scenario = new ComprehensiveTestScenario
                {
                    Name = $"ENTM_MainDemand_0x{mainDemand:X}_Total_0x{totalDemand:X}",
                    Category = "entm_stack_demand",
                    Assembly = $"entm ${newStackBase},${mainDemand},${totalDemand}",
                    DataType = "W",
                    Mnemonic = "entm",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = 0,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                    RequiresCallContext = true,
                };

                scenario.InitialRegisters["pc"] = DefaultPC;
                scenario.InitialRegisters["b"] = STACK_BASE;
                scenario.InitialMemory[STACK_BASE + 8] = STACK_BASE + 0x200;

                scenario.ExpectedRegisters["b"] = newStackBase;
                scenario.ExpectedRegisters["tos"] = expectedTOS;
                scenario.ExpectedMemory[newStackBase + 8] = expectedSP;

                scenario.Tags.Add("stack_demand");
                scenario.Tags.Add("module_entry");

                scenario.GenerateId();
                // (the documented stack-overflow case for ENTM is appended after
                // this loop - see below)
                scenarios.Add(scenario);
            }

            // Documented: stack overflow (STO).
            //
            // ENTM's own section lists STO but does not spell out when. INIT's does,
            // and the two instructions take the SAME three operands with the same
            // names - <bottom of stack>, <stack demand of main program>, <total
            // system stack demand>: "A value of <stack demand of main program>
            // greater than or equal to <total system stack demand> will cause a
            // stack overflow trap condition."
            //
            // So the input here is main demand == total demand. That is reasoning
            // from the shared operand definitions, NOT a sentence in the ENTM
            // section - if this case ever disagrees with the emulator, adjudicate it
            // against the B30 microcode before "fixing" either side.
            {
                uint stackBase = 0x20000;
                uint demand = 0x1000;
                var sto = new ComprehensiveTestScenario
                {
                    Name = "ENTM_documented_StackOverflow_mainDemandEqualsTotal",
                    Category = "DocumentedTrap",
                    Assembly = $"entm ${stackBase},${demand},${demand}",
                    DataType = "W",
                    Mnemonic = "entm",
                    InstructionClass = "CALL",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedTrap = TrapType.StackOverflow,
                    ExpectedTrapBits = 1UL << 27,   // STO
                    ValidateNoTrap = false,
                    Description = "ENTM where the main program's stack demand equals the total system demand",
                    RequiresCallContext = true,
                };

                sto.InitialRegisters["pc"] = DefaultPC;
                sto.InitialRegisters["st"] = 0;
                sto.InitialRegisters["b"] = STACK_BASE;
                sto.InitialMemory[STACK_BASE + 8] = STACK_BASE + 0x200;

                // Condition only - where B and TOS are left on a refused allocation
                // is not documented.

                sto.Tags.Add("call");
                sto.Tags.Add("entry");
                sto.Tags.Add("documented-trap");
                sto.Tags.Add("stack_overflow");

                sto.GenerateId();
                scenarios.Add(sto);
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateEntryScenarioExpectingTrap(InstructionSpec variant, string mnemonic)
        {
            // Note: Without a preceding CALL instruction, ENT instructions
            // will trap with ISE (Instruction Sequence Error)
            // Different ENT instructions have different operand counts:
            // entm: 3 operands (<stack>,<param1>,<param2>)
            // entd: 0 operands
            // ents: 1 operand (<stack>)
            // entsn: 2 operands (<stack>,<?>)
            // entf: 1 operand (<stack>)
            // entfn: 2 operands (<stack>,<?>)
            // entt: 2 operands (<stack>,<?>)
            // entb: 1 operand (<stack>)
            string assembly;
            switch (mnemonic)
            {
                case "entm":
                    assembly = "entm $32,$0,$0";
                    break;
                case "entd":
                    assembly = "entd";
                    break;
                case "entsn":
                case "entfn":
                case "entt":
                    assembly = $"{mnemonic} $32,$0";
                    break;
                default: // ents, entf, entb
                    assembly = $"{mnemonic} $32";
                    break;
            }

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_NoCallContext_ISE",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.InstructionSequenceError, // ENT without CALL causes ISE
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = STACK_BASE;

            // Set up minimal stack frame at B
            scenario.InitialMemory[STACK_BASE + 8] = STACK_BASE + 0x200; // B.SP - initial stack pointer

            // PC stays at trap location when trap occurs
            scenario.ExpectedRegisters["pc"] = DefaultPC;

            scenario.Tags.Add("call");
            scenario.Tags.Add("entry");
            scenario.Tags.Add("trap");
            scenario.Tags.Add("ise");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Return Instruction Scenarios

        // Stack frame constants
        private const uint STACK_BASE = 0x10000;     // Base address for test stack frame
        private const uint PREV_B_OFFSET = 0;        // PREVB at B+0
        private const uint RETA_OFFSET = 4;          // RETA at B+4

        private List<ComprehensiveTestScenario> GenerateReturnScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            switch (mnemonic)
            {
                case "retd":
                    // RETD uses L register for return, not stack frame
                    scenarios.Add(CreateRetdScenario(variant, 0x2000));
                    break;
                case "rett":
                    // RETT returns from trap handler - requires trap context
                    // Without proper trap context, it will trap with ISE
                    scenarios.Add(CreateRettScenario(variant));
                    break;
                default:
                    // Standard return instructions (ret, retk, retb, retbk) use stack frame
                    scenarios.Add(CreateReturnScenario(variant, mnemonic, 0x2000));
                    break;
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateRetdScenario(InstructionSpec variant, uint returnAddress)
        {
            // RETD is a simple return: P = L
            // Does NOT use stack frame, does NOT modify B
            string assembly = "retd";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"retd_To{returnAddress:X}",
                Category = "retd",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "retd",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["l"] = returnAddress; // L holds return address for RETD
            scenario.InitialRegisters["b"] = STACK_BASE;    // B unchanged by RETD

            // RETD: P = L, B unchanged
            scenario.ExpectedRegisters["pc"] = returnAddress;
            scenario.ExpectedRegisters["b"] = STACK_BASE; // B not modified

            scenario.Tags.Add("call");
            scenario.Tags.Add("return");
            scenario.Tags.Add("direct");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateRettScenario(InstructionSpec variant)
        {
            // RETT loads the register block from B and goes on at arg2. It does not ask whether a handler is active: neither microprogram has such a
            // test (ND-500 011737B to 012024B, ND-5000 014347B to 014516B). This case expected an instruction sequence error until 2027-01-01.
            string assembly = "rett";
            const uint NewB = STACK_BASE + 0x400;
            const uint NewP = 0x2000;

            var scenario = new ComprehensiveTestScenario
            {
                Name = "rett_LoadsTheRegisterBlock",
                Category = "rett",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "rett",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = STACK_BASE;

            // The register block of table 5: arg2 at B + 24, and a word for each of the next. arg1, the trapping P, is not loaded.
            SetWord(scenario.InitialMemory, STACK_BASE + 20, 0x3000);
            SetWord(scenario.InitialMemory, STACK_BASE + 24, NewP);
            SetWord(scenario.InitialMemory, STACK_BASE + 32, NewB);
            string[] names = { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4" };
            for (int i = 0; i < names.Length; i++)
            {
                uint value = 0x11110000u * (uint)(i % 4 + 1) + (uint)i;
                SetWord(scenario.InitialMemory, STACK_BASE + 40 + (uint)i * 4, value);
                scenario.ExpectedRegisters[names[i]] = value;
            }

            // Carry and K come from the frame. Privilege (bit 1) and process switch disabled (bit 4) do not: a handler cannot give them.
            SetWord(scenario.InitialMemory, STACK_BASE + 88, 0x00000152);
            SetWord(scenario.InitialMemory, STACK_BASE + 100, STACK_BASE + 0x800);

            scenario.ExpectedRegisters["pc"] = NewP;
            scenario.ExpectedRegisters["b"] = NewB;
            scenario.ExpectedRegisters["tos"] = STACK_BASE + 0x800;
            scenario.ExpectedRegisters["st"] = 0x00000140;

            scenario.Tags.Add("call");
            scenario.Tags.Add("return");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateReturnScenario(InstructionSpec variant, string mnemonic, uint returnAddress)
        {
            string assembly = mnemonic;
            uint prevB = STACK_BASE + 0x100;  // Previous B register points to outer stack frame
            uint prevSP = STACK_BASE + 0x120; // Previous stack pointer from outer frame
            uint currentTos = STACK_BASE + 0x200;  // Current TOS
            uint prevTos = STACK_BASE + 0x300;     // TOS of outer frame (restored from prevB.SP)

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_To{returnAddress:X}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = STACK_BASE;   // B points to current stack frame
            scenario.InitialRegisters["tos"] = currentTos; // Current stack top

            // Set up current stack frame in memory:
            // B+0 (PREVB): Previous B register value
            // B+4 (RETA): Return address
            // B+8 (SP): Stack pointer (not used by RET)
            scenario.InitialMemory[STACK_BASE + PREV_B_OFFSET] = prevB;
            scenario.InitialMemory[STACK_BASE + RETA_OFFSET] = returnAddress;
            scenario.InitialMemory[STACK_BASE + 8] = prevSP;

            // Set up outer stack frame at prevB
            scenario.InitialMemory[prevB + 0] = 0;        // prevB's PREVB (outer of outer)
            scenario.InitialMemory[prevB + 4] = 0;        // prevB's RETA
            scenario.InitialMemory[prevB + 8] = prevTos;  // prevB's SP - this becomes new TOS

            // RET restores B from PREVB and jumps to RETA
            // TOS is restored from prevB's stack frame
            scenario.ExpectedRegisters["pc"] = returnAddress;
            scenario.ExpectedRegisters["b"] = prevB;

            scenario.Tags.Add("call");
            scenario.Tags.Add("return");
            scenario.Tags.Add("stack");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region IFKRET Scenarios (Conditional Return)

        // IFKRET is a 1-word instruction (no operands)
        private const int SIZE_IFKRET = 1;

        private List<ComprehensiveTestScenario> GenerateIfkretScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // IFKRET - return if K flag is set
            scenarios.Add(CreateIfkretScenario(variant, true, "KeySet"));
            scenarios.Add(CreateIfkretScenario(variant, false, "KeyNotSet"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateIfkretScenario(InstructionSpec variant, bool keySet, string suffix)
        {
            string assembly = "ifkret";
            uint returnAddress = 0x2000;
            uint prevB = STACK_BASE + 0x100;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Ifkret_{suffix}",
                Category = "Ifkret",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "ifkret",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // Set K flag based on test case
            scenario.InitialRegisters["st"] = keySet ? FlagCalculator.ST_K : 0u;
            scenario.InitialRegisters["b"] = STACK_BASE;

            // Set up stack frame for potential return
            scenario.InitialMemory[STACK_BASE + PREV_B_OFFSET] = prevB;
            scenario.InitialMemory[STACK_BASE + RETA_OFFSET] = returnAddress;

            // If K flag set: return (pop stack frame). If not: continue to next instruction.
            if (keySet)
            {
                scenario.ExpectedRegisters["pc"] = returnAddress;
                scenario.ExpectedRegisters["b"] = prevB;
                // REGRESSION GUARD: K REMAINS SET across the return. ND-05.009.4 EN
                // "IF K RET" (line 8158): "a subroutine return is performed WITH THE
                // FLAG BIT REMAINING SET." An implementation that clears K here (the
                // bug we fixed in both emulators) makes this assertion fail.
                scenario.ExpectedRegisters["st"] = FlagCalculator.ST_K;
            }
            else
            {
                // IFKRET is a 1-word instruction; K clear -> fall through, K stays clear.
                scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_IFKRET;
                scenario.ExpectedRegisters["b"] = STACK_BASE; // Unchanged
                scenario.ExpectedRegisters["st"] = 0u;
            }

            scenario.Tags.Add("call");
            scenario.Tags.Add("return");
            scenario.Tags.Add("conditional");
            scenario.Tags.Add("stack");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region CHAIN Scenarios

        private List<ComprehensiveTestScenario> GenerateChainScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Chain to another routine without pushing return address
            scenarios.Add(CreateChainScenario(variant, 0x3000));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateChainScenario(InstructionSpec variant, uint targetAddress)
        {
            // CHAIN loads address into register, NOT a branch/call instruction
            // Format: Wn CHAIN <address>,<offset>,<levels>
            // With levels=0, it's equivalent to LADDR - just loads address into Wn
            // The target register is encoded in the opcode (FD6C=W1, FD6D=W2, etc.)
            // Parse opcode, strip "0x" prefix if present
            string opcodeStr = variant.Opcode.StartsWith("0x") ? variant.Opcode.Substring(2) : variant.Opcode;
            int opcode = Convert.ToInt32(opcodeStr, 16);
            int targetReg = (opcode & 0x03) + 1;  // Extract register 1-4
            string regName = $"W{targetReg}";
            string assembly = $"{regName} chain @0x{targetAddress:X},$0,$0";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Chain_{targetAddress:X}",
                Category = "Chain",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "chain",
                InstructionClass = "CALL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // CHAIN loads address into target register, does NOT modify PC
            // With levels=0, address is loaded directly (like LADDR)
            string regKey = $"i{targetReg}";  // i1, i2, i3, or i4
            scenario.ExpectedRegisters[regKey] = targetAddress;

            scenario.Tags.Add("chain");
            scenario.Tags.Add("load-address");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
