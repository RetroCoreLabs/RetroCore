//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Generates test scenarios for CALL class instructions
    /// Covers: call, callg, ret, ent* (entry points), chain
    ///
    /// IMPORTANT: CALL instructions MUST target an entry point instruction (ENTS, ENTD, etc.)
    /// The emulator validates this and will trap if CALL lands on non-entry instruction.
    ///
    /// Test Setup Requirements:
    /// - B register: Stack pointer (must be initialized)
    /// - Memory at target: Entry instruction (ENTS, ENTD, etc.)
    /// - Memory at PC: CALL instruction
    /// - MaxInstructions > 1 for CALL→ENTS sequences
    ///
    /// Entry Instructions:
    /// - ENTS $n: Entry simple - allocates n words on stack
    /// - ENTD $n: Entry with display - includes display pointer
    /// - ENTF $n: Entry for functions
    /// - ENTM $n: Entry main
    /// - ENTT $n: Entry trap handler
    /// - ENTB $n: Entry block
    /// </summary>
    public class CallGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "CALL";

        // Stack grows downward, B points to top of stack
        private const uint StackBase = 0x2000;

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "call":
                    scenarios.AddRange(GenerateCallScenarios(spec));
                    break;
                case "callg":
                    scenarios.AddRange(GenerateCallgScenarios(spec));
                    break;
                case "ents":
                    scenarios.AddRange(GenerateEntsScenarios(spec));
                    break;
                case "entd":
                    scenarios.AddRange(GenerateEntdScenarios(spec));
                    break;
                case "entm":
                    scenarios.AddRange(GenerateEntmScenarios(spec));
                    break;
                case "ret":
                    scenarios.AddRange(GenerateRetScenarios(spec));
                    break;
                case "retd":
                    scenarios.AddRange(GenerateRetdScenarios(spec));
                    break;
                case "chain":
                    scenarios.AddRange(GenerateChainScenarios(spec));
                    break;
                // Other entry/return variants can be added as needed
                case "entf":
                case "entfn":
                case "entt":
                case "entb":
                case "entsn":
                case "retk":
                case "retb":
                case "rett":
                case "retbk":
                    // Placeholder - these need more complex setup
                    break;
            }

            return scenarios;
        }

        #region CALL Scenarios

        private List<InstructionTestScenario> GenerateCallScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // CALL instruction: call $target
            // - Saves return address (PC after CALL) on stack
            // - Jumps to target address
            // - Target MUST be an entry instruction (ENTS, ENTD, etc.)
            //
            // For a complete test, we need:
            // 1. CALL at PC (e.g., 0x1000)
            // 2. ENTS at target (e.g., 0x1100)
            // 3. After CALL+ENTS, PC should be after ENTS
            // 4. Return address saved on stack
            //
            // Note: Tests marked with assembly that includes target setup

            // Simple CALL to nearby address with ENTS
            // PC=0x1000, target=0x1100, ENTS $4 at target
            scenarios.Add(CreateScenario(
                "CALL_ToEnts_Basic",
                "Call to ENTS entry point",
                "W", "CONSTANT",
                "call $4352",  // Target address 0x1100 = 4352 decimal
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateCallFinalState(
                    pc: 0x1100,  // PC at ENTS (before execution)
                    stackPtr: StackBase,
                    returnAddr: 0x1004)));  // Return address after CALL (4 bytes)

            return scenarios;
        }

        #endregion

        #region CALLG Scenarios

        private List<InstructionTestScenario> GenerateCallgScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // CALLG - Call Global
            // Similar to CALL but for global/external subroutines
            scenarios.Add(CreateScenario(
                "CALLG_Basic",
                "Call global subroutine",
                "W", "CONSTANT",
                "callg $4352",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateCallFinalState(pc: 0x1100, stackPtr: StackBase, returnAddr: 0x1004)));

            return scenarios;
        }

        #endregion

        #region ENTS Scenarios

        private List<InstructionTestScenario> GenerateEntsScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // ENTS $n - Entry Simple
            // - Allocates n words on stack (B := B - n*4)
            // - Sets up minimal stack frame
            // Encoding: 2 bytes for small n

            // ENTS with 0 locals (no stack allocation)
            scenarios.Add(CreateScenario(
                "ENTS_NoLocals",
                "Entry simple with no local variables",
                "W", "CONSTANT",
                "ents $0",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateEntsFinalState(pc: 0x1002, stackPtr: StackBase, locals: 0)));

            // ENTS with 4 local words
            scenarios.Add(CreateScenario(
                "ENTS_FourLocals",
                "Entry simple with 4 local words",
                "W", "CONSTANT",
                "ents $4",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateEntsFinalState(pc: 0x1002, stackPtr: StackBase - 16, locals: 4)));

            // ENTS with 16 local words
            scenarios.Add(CreateScenario(
                "ENTS_SixteenLocals",
                "Entry simple with 16 local words",
                "W", "CONSTANT",
                "ents $16",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateEntsFinalState(pc: 0x1002, stackPtr: StackBase - 64, locals: 16)));

            return scenarios;
        }

        #endregion

        #region ENTD Scenarios

        private List<InstructionTestScenario> GenerateEntdScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // ENTD $n - Entry with Display
            // - Allocates n words on stack
            // - Sets up display pointer for nested scopes
            // Encoding: 2 bytes

            scenarios.Add(CreateScenario(
                "ENTD_FourLocals",
                "Entry with display and 4 locals",
                "W", "CONSTANT",
                "entd $4",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateEntsFinalState(pc: 0x1002, stackPtr: StackBase - 16, locals: 4)));

            return scenarios;
        }

        #endregion

        #region ENTM Scenarios

        private List<InstructionTestScenario> GenerateEntmScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // ENTM $n - Entry Main
            // - Used for main program entry
            // Encoding: 2 bytes

            scenarios.Add(CreateScenario(
                "ENTM_Basic",
                "Entry main",
                "W", "CONSTANT",
                "entm $0",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateEntsFinalState(pc: 0x1002, stackPtr: StackBase, locals: 0)));

            return scenarios;
        }

        #endregion

        #region RET Scenarios

        private List<InstructionTestScenario> GenerateRetScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // RET - Return from subroutine
            // - Pops return address from stack
            // - Jumps to return address
            // - Deallocates stack frame
            // Encoding: 1 byte (0x87)

            // RET with return address on stack
            // Stack setup: return address at [B] = 0x1050
            scenarios.Add(CreateScenario(
                "RET_Basic",
                "Return from subroutine",
                "W", "REGISTER",
                "ret",
                CreateRetInitialState(pc: 0x1000, stackPtr: StackBase, returnAddr: 0x1050),
                CreateRetFinalState(pc: 0x1050, stackPtr: StackBase)));

            return scenarios;
        }

        #endregion

        #region RETD Scenarios

        private List<InstructionTestScenario> GenerateRetdScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // RETD - Return with Display restore
            // - Restores display pointer
            // - Pops return address
            // - Jumps to return address

            scenarios.Add(CreateScenario(
                "RETD_Basic",
                "Return with display restore",
                "W", "REGISTER",
                "retd",
                CreateRetInitialState(pc: 0x1000, stackPtr: StackBase, returnAddr: 0x1050),
                CreateRetFinalState(pc: 0x1050, stackPtr: StackBase)));

            return scenarios;
        }

        #endregion

        #region CHAIN Scenarios

        private List<InstructionTestScenario> GenerateChainScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // CHAIN - Chain to another subroutine
            // - Like CALL but doesn't save return address
            // - Used for tail-call optimization
            // Encoding: chain @target

            scenarios.Add(CreateScenario(
                "CHAIN_Basic",
                "Chain to subroutine (tail call)",
                "W", "CONSTANT",
                "chain @0x1100",
                CreateCallInitialState(pc: 0x1000, stackPtr: StackBase),
                CreateChainFinalState(pc: 0x1100, stackPtr: StackBase)));

            return scenarios;
        }

        #endregion

        #region Helper Methods

        private ND500State CreateCallInitialState(uint pc, uint stackPtr)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                Ram = new int[0][]
            };
            return state;
        }

        private ND500State CreateCallFinalState(uint pc, uint stackPtr, uint returnAddr)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                Ram = new int[0][]
            };
            // Note: Return address validation requires memory check
            // The test framework needs to verify stack contents
            return state;
        }

        private ND500State CreateEntsFinalState(uint pc, uint stackPtr, int locals)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                Ram = new int[0][]
            };
            return state;
        }

        private ND500State CreateRetInitialState(uint pc, uint stackPtr, uint returnAddr)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                // Set up return address on stack
                Ram = new int[][]
                {
                    new int[] { (int)stackPtr, (int)returnAddr }
                }
            };
            return state;
        }

        private ND500State CreateRetFinalState(uint pc, uint stackPtr)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                Ram = new int[0][]
            };
            return state;
        }

        private ND500State CreateChainFinalState(uint pc, uint stackPtr)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState
                {
                    PC = pc,
                    B = stackPtr
                },
                Ram = new int[0][]
            };
            return state;
        }

        #endregion
    }
}
